using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace QingFrame
{
    //保留每个文字块的原图坐标与背景色，识别后立即释放像素缓冲区。
    sealed class ScreenText
    {
        //只去掉相邻汉字间的识别空格，保留英文和中英文之间的空格。
        static readonly Regex HanSpace=new Regex(@"(?<=\p{IsCJKUnifiedIdeographs}) +(?=\p{IsCJKUnifiedIdeographs})");
        static readonly Regex Shortcut=new Regex(@"^(?:(?:Ctrl|Alt|Shift|Win|Cmd|Option)\+)+\S+$",RegexOptions.IgnoreCase);
        public readonly string Text;
        public readonly Rect Bounds;
        public readonly Color Background;
        public readonly double ExtraWidth;
        public bool CanTranslate=>Text.Any(char.IsLetter)&&!Shortcut.IsMatch(Text);

        //行坐标相对于截图选区，便于预览和导出复用。
        public ScreenText(string text,Rect bounds,Color background,double extraWidth=0)
        {
            Text=HanSpace.Replace(text,""); Bounds=bounds; Background=background;
            ExtraWidth=extraWidth;
        }

        //简体中文和英语共用双语模型，其余识别语言保留用户选定的系统语言包。
        public static bool Bilingual(string tag)=>tag==""||tag.StartsWith("zh-Hans")||tag=="zh-CN"||
            tag=="en"||tag.StartsWith("en-");

        //同一行的菜单名与快捷键按列复制。
        public static string CopyText(List<ScreenText> lines)
        {
            var result=new StringBuilder();
            Rect row=Rect.Empty;
            foreach(var line in lines)
            {
                if(!row.IsEmpty&&SameRow(row,line.Bounds))result.Append('\t');
                else
                {
                    if(result.Length>0)result.AppendLine();
                    row=line.Bounds;
                }
                result.Append(line.Text);
            }
            return result.ToString();
        }

        //字体大小不同时，按垂直重叠范围判断是否同行。
        public static bool SameRow(Rect a,Rect b)=>
            Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top)>=Math.Min(a.Height,b.Height)*.55;

        //两条本地识别路径为复制和翻译提供相同的文字和原图坐标。
        public static async Task<List<ScreenText>> Recognize(BitmapSource source,string language,CancellationToken cancel)
        {
            var lines=Bilingual(language)?await PaddleOcr.Read(source,cancel).ConfigureAwait(false):
                await ReadWindows(source,language,cancel).ConfigureAwait(false);
            if(lines.Count==0)throw new InvalidOperationException("未识别到文字，请放大选区中的文字或切换识别语言。");
            return lines;
        }

        //按指定的系统语言包处理其他语种。
        static async Task<List<ScreenText>> ReadWindows(BitmapSource source,string language,CancellationToken cancel)
        {
            var choice=OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(x=>x.LanguageTag==language);
            if(choice==null)throw new InvalidOperationException("请在 Windows 语言设置中安装文字识别包，或在清帧里选择已安装的识别语言。");
            var engine=OcrEngine.TryCreateFromLanguage(choice);
            if(engine==null)throw new InvalidOperationException("无法启动 Windows 文字识别，请检查识别语言。");
            int side=Math.Max(source.PixelWidth,source.PixelHeight);
            double zoom=Math.Min(OcrEngine.MaxImageDimension/(double)side,Math.Max(1,Math.Min(2,1850d/side)));
            BitmapSource frame=source;
            if(zoom!=1)frame=new TransformedBitmap(source,new ScaleTransform(zoom,zoom));
            int w=frame.PixelWidth,h=frame.PixelHeight;
            double sx=source.PixelWidth/(double)w,sy=source.PixelHeight/(double)h;
            byte[] pixels=new byte[checked(w*h*4)];
            frame.CopyPixels(pixels,w*4,0);
            cancel.ThrowIfCancellationRequested();
            OcrResult read;
            using(var bmp=SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(),BitmapPixelFormat.Bgra8,w,h,BitmapAlphaMode.Ignore))
                read=await engine.RecognizeAsync(bmp).AsTask(cancel).ConfigureAwait(false);

            var results=new List<ScreenText>();
            foreach(var line in read.Lines)
            {
                cancel.ThrowIfCancellationRequested();
                var words=line.Words;
                int start=0;
                //同一行里相距很远的菜单或表格单元格单独排版。
                while(start<words.Count)
                {
                    var first=words[start].BoundingRect;
                    var bounds=new Rect(first.X,first.Y,first.Width,first.Height);
                    int end=start+1;
                    while(end<words.Count)
                    {
                        var next=words[end].BoundingRect;
                        if(next.Left-bounds.Right>Math.Max(bounds.Height,next.Height)*1.65)break;
                        bounds.Union(new Rect(next.X,next.Y,next.Width,next.Height));
                        end++;
                    }
                    string text=start==0&&end==words.Count?line.Text:
                        string.Join(" ",words.Skip(start).Take(end-start).Select(x=>x.Text));
                    start=end;
                    if(string.IsNullOrWhiteSpace(text)||bounds.Width<1||bounds.Height<1)continue;
                    var bg=BackgroundColor(pixels,w,h,bounds);
                    bounds.Scale(sx,sy);
                    results.Add(new ScreenText(text.Trim(),bounds,bg));
                }
            }
            return results;
        }

        //在文字上下边缘和字间采样，选取常见色，兼顾深色界面和浅色文档。
        public static Color BackgroundColor(byte[] pixels,int width,int height,Rect r)
        {
            int left=Math.Max(0,(int)r.Left-1),right=Math.Min(width-1,(int)r.Right+1);
            int top=Math.Max(0,(int)r.Top-1),bottom=Math.Min(height-1,(int)r.Bottom+1);
            int step=Math.Max(1,(right-left)/48);
            var histogram=new Dictionary<int,int>();
            int best=0,offset=0;
            foreach(int y in new[]{top,top+1,(top+bottom)/2,bottom-1,bottom})
                for(int x=left;x<=right;x+=step)
                {
                    int p=(Math.Min(height-1,Math.Max(y,0))*width+x)*4;
                    int bin=(pixels[p]>>4)|(pixels[p+1]&240)|((pixels[p+2]&240)<<4);
                    histogram.TryGetValue(bin,out int count);
                    histogram[bin]=++count;
                    if(count>best){best=count;offset=p;}
                }
            return Color.FromRgb(pixels[offset+2],pixels[offset+1],pixels[offset]);
        }
    }
}
