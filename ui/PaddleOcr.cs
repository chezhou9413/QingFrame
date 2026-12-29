using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QingFrame
{
    //在选区内检测独立文本行，再从原始像素读取中英文小字。
    static class PaddleOcr
    {
        //定位文字时并行准备识别模型，两者用完即释放。
        public static async Task<List<ScreenText>> Read(BitmapSource source,CancellationToken cancel)
        {
            int width=source.PixelWidth,height=source.PixelHeight;
            var detection=Task.Run(()=>Detect(source,cancel),cancel);
            var lines=new List<ScreenText>();
            using(var reader=new OcrModel("rec"))
            {
                var boxes=await detection.ConfigureAwait(false);
                if(boxes.Count==0)return lines;
                var pixels=new byte[width*height*4];
                source.CopyPixels(pixels,width*4,0);
                foreach(var box in boxes)
                {
                    cancel.ThrowIfCancellationRequested();
                    var r=new Rect(box.X,box.Y,box.Width,box.Height);
                    var bg=ScreenText.BackgroundColor(pixels,width,height,r);
                    var glyphs=InkBounds(pixels,width,box,bg);
                    var crop=new CroppedBitmap(source,glyphs);
                    int length=Math.Min(3200,32*(int)Math.Ceiling(1.5*glyphs.Width/glyphs.Height));
                    var scores=reader.Run(crop,length,48);
                    string text=Decode(scores,reader.Alphabet);
                    if(text.Length==0)continue;
                    var bounds=new Rect(glyphs.X,glyphs.Y,glyphs.Width,glyphs.Height);
                    int gap=RightSpace(pixels,width,glyphs,bg);
                    lines.Add(new ScreenText(text,bounds,bg,gap));
                }
            }
            //检测峰值受字符高度影响，同行按横坐标排列。
            lines.Sort((a,b)=>a.Bounds.Top.CompareTo(b.Bounds.Top));
            for(int i=0;i<lines.Count;)
            {
                int end=i+1;
                while(end<lines.Count&&ScreenText.SameRow(lines[i].Bounds,lines[end].Bounds))end++;
                if(end-i>1)lines.Sort(i,end-i,Comparer<ScreenText>.Create((a,b)=>a.Bounds.Left.CompareTo(b.Bounds.Left)));
                i=end;
            }
            return lines;
        }

        //检测尺寸以 32 对齐，小选区放大，大选区限制工作量。
        static List<Int32Rect> Detect(BitmapSource source,CancellationToken cancel)
        {
            int width=source.PixelWidth,height=source.PixelHeight;
            double zoom=Math.Min(2,Math.Min(2048d/Math.Max(width,height),1280/Math.Sqrt((double)width*height)));
            int w=32*(int)Math.Ceiling(width*zoom/32),h=32*(int)Math.Ceiling(height*zoom/32);
            using(var detector=new OcrModel("det"))
            {
                cancel.ThrowIfCancellationRequested();
                var scores=detector.Run(source,w,h);
                cancel.ThrowIfCancellationRequested();
                return Locate(scores,w,h,width,height,cancel);
            }
        }

        //允许抗锯齿和轻微的底色变化。
        static bool IsBackground(byte[] pixels,int i,Color bg)=>Math.Abs(pixels[i]-bg.B)<32&&
            Math.Abs(pixels[i+1]-bg.G)<32&&Math.Abs(pixels[i+2]-bg.R)<32;

        //只在连续的同色空白区域内拓宽译文，避开下一列、图标与分隔线。
        static int RightSpace(byte[] pixels,int width,Int32Rect box,Color bg)
        {
            int start=box.X+box.Width,end=Math.Min(width,start+2*box.Height);
            for(int x=start;x<end;x++)
                for(int y=box.Y;y<box.Y+box.Height;y++)
                    if(!IsBackground(pixels,(y*width+x)*4,bg))return Math.Max(0,x-start-1);
            return end-start;
        }
        //去掉纯色边距，保留一圈抗锯齿像素，避免小字在识别图中占比过低。
        static Int32Rect InkBounds(byte[] pixels,int width,Int32Rect box,Color bg)
        {
            int endX=box.X+box.Width,endY=box.Y+box.Height;
            int left=endX,right=box.X,top=endY,bottom=box.Y;
            for(int y=box.Y;y<endY;y++)
                for(int x=box.X;x<endX;x++)
                {
                    int i=(y*width+x)*4;
                    if(IsBackground(pixels,i,bg))continue;
                    left=Math.Min(left,x-1); right=Math.Max(right,x+2);
                    top=Math.Min(top,y-1); bottom=Math.Max(bottom,y+2);
                }
            if(left>=right)return box;
            left=Math.Max(box.X,left); top=Math.Max(box.Y,top);
            return new Int32Rect(left,top,Math.Min(endX,right)-left,Math.Min(endY,bottom)-top);
        }

        //按连通域取文本行中心区域，再扩至完整笔画并映射回原始选区。
        static List<Int32Rect> Locate(float[] scores,int w,int h,int width,int height,CancellationToken cancel)
        {
            var boxes=new List<Int32Rect>();
            var queue=new int[w*h];
            for(int i=0;i<scores.Length;i++)
            {
                if(scores[i]<.3f)continue;
                cancel.ThrowIfCancellationRequested();
                int top=i/w,left=i%w,bottom=top,right=left;
                int size=1;
                queue[0]=i;
                double total=scores[i];
                scores[i]=0;
                for(int p=0;p<size;p++)
                {
                    int x=queue[p]%w,y=queue[p]/w;
                    left=Math.Min(x,left); right=Math.Max(x,right);
                    top=Math.Min(y,top); bottom=Math.Max(y,bottom);
                    for(int v=Math.Max(y-1,0);v<=Math.Min(y+1,h-1);v++)
                        for(int k=v*w+Math.Max(0,x-1);k<=v*w+Math.Min(w-1,x+1);k++)
                        {
                            if(scores[k]<.3f)continue;
                            total+=scores[k];
                            scores[k]=0;
                            queue[size++]=k;
                        }
                }
                int dx=right-left+1,dy=bottom-top+1;
                if(dx<3||dy<3||total/size<.5)continue;
                double pad=.8*dx*dy/(dx+dy);
                int x0=Math.Max(0,(int)((left-pad)*width/w)),x1=Math.Min(width,(int)Math.Ceiling((right+1+pad)*width/w));
                int y0=Math.Max(0,(int)((top-pad)*height/h)),y1=Math.Min(height,(int)Math.Ceiling((bottom+1+pad)*height/h));
                boxes.Add(new Int32Rect(x0,y0,x1-x0,y1-y0));
            }
            return boxes;
        }

        //合并相邻的重复预测，用空白标记区分原文中的重复字符。
        static string Decode(float[] scores,string[] alphabet)
        {
            var text=new StringBuilder();
            int previous=0,count=0;
            float confidence=0;
            for(int i=0;i<scores.Length;i+=alphabet.Length)
            {
                int best=0;
                for(int j=1;j<alphabet.Length;j++)
                    if(scores[i+j]>scores[i+best])best=j;
                if(best!=0&&best!=previous)
                {
                    text.Append(alphabet[best]);
                    confidence+=scores[i+best];
                    count++;
                }
                previous=best;
            }
            return confidence>=count*.5f?text.ToString().Trim():"";
        }
    }
}
