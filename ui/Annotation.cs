using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace QingFrame
{
    //选区上的标注和无损图片导出。
    sealed partial class Picker
    {
        readonly List<Mark> marks=new List<Mark>();
        readonly Stack<Mark> undone=new Stack<Mark>();
        readonly Dictionary<string,Button> buttons=new Dictionary<string,Button>();
        Border palette;
        string tool;
        double thickness=3;
        Brush color=Ui.ColorOf("#F04446");
        TextBox editor;
        Mark current;
        Point textAt;
        BitmapSource pixelated;
        Button undo,redo,screenshotSave,screenshotCopy;

        //组合常用标注按钮和快捷操作。
        void ShotTools()
        {
            var row=Ui.Row();
            var codes=new[]{"rect","oval","arrow","pen","text","blur"};
            var labels=new[]{"矩形","椭圆","箭头","画笔","文字","马赛克"};
            for(int i=0;i<codes.Length;i++)
            {
                string code=codes[i];
                var b=Ui.Button("",()=>Choose(code),code,false,labels[i]);
                b.Background=Brushes.Transparent;
                row.Children.Add(b);
                buttons.Add(code,b);
            }
            undo=Ui.Button("",Undo,"undo",false,"撤销  Ctrl+Z");
            redo=Ui.Button("",Redo,"redo",false,"重做  Ctrl+Y");
            undo.IsEnabled=redo.IsEnabled=false;
            row.Children.Add(undo);
            row.Children.Add(redo);
            AddTextActions(row);
            screenshotSave=Ui.Button("",()=>Output(true),"save",false,"另存 PNG  Ctrl+S");
            row.Children.Add(screenshotSave);
            row.Children.Add(Ui.Button("",Close,"close",false,"取消  Esc"));
            screenshotCopy=Ui.Button("复制",Accept,"copy",true,"复制图片  Ctrl+C");
            screenshotCopy.Margin=new Thickness(5,0,0,0);
            row.Children.Add(screenshotCopy);
            UpdateTextActions();
            tools.Children.Add(Ui.Box(row,6));
            palette=Ui.Box(Ui.Row(),5);
            palette.HorizontalAlignment=HorizontalAlignment.Left;
            palette.Margin=new Thickness(0,5,0,0);
            palette.Visibility=Visibility.Collapsed;
            tools.Children.Add(palette);
            Palette();
        }

        //标注选项只在选中对应工具时出现。
        void Palette()
        {
            var row=Ui.Row();
            foreach(string hex in new[]{"#F04446","#F29E1B","#0EAF81","#297AE5","#885AE4","#202B36","#FFFFFF"})
            {
                var ink=Ui.ColorOf(hex);
                Button swatch=Ui.Button("",()=>{color=ink;Palette();});
                swatch.Height=29;swatch.MinWidth=29;
                swatch.Content=new Ellipse{Fill=ink,Width=15,Height=15,Stroke=Ui.Line,StrokeThickness=.7};
                swatch.BorderBrush=color.ToString()==hex.Insert(1,"FF")?Ui.Accent:Brushes.Transparent;
                swatch.Background=Brushes.Transparent;
                row.Children.Add(swatch);
            }
            foreach(int size in new[]{2,3,5,8})
            {
                Button b=Ui.Button("",()=>{thickness=size;Palette();},null,false,"粗细 "+size);
                b.Height=29;b.MinWidth=29;
                b.Content=new Ellipse{Fill=Ui.Ink,Width=size+1,Height=size+1};
                b.Background=thickness==size?Ui.Mint:Brushes.Transparent;
                row.Children.Add(b);
            }
            palette.Child=row;
        }

        //再次点击当前工具可恢复选区调整。
        void Choose(string code)
        {
            CancelReading();
            CommitText();
            tool=tool==code?null:code;
            foreach(var pair in buttons)
                pair.Value.Background=pair.Key==tool?Ui.Mint:Brushes.Transparent;
            if(tool=="blur"&&pixelated==null)
            {
                var reduced=new TransformedBitmap(image,new ScaleTransform(1d/14,1d/14));
                reduced.Freeze();
                pixelated=reduced;
            }
            palette.Visibility=tool==null||tool=="blur"?Visibility.Collapsed:Visibility.Visible;
            ArrangeTools();
            if(palette.IsVisible)Ui.Fade(palette);
        }

        //在选取位置输入文字，不把输入框边缘合成到图片。
        void EditText(Point p)
        {
            textAt=p;
            editor=new TextBox{Foreground=color,FontSize=thickness*6+5,FontWeight=FontWeights.SemiBold,
                Background=Ui.ColorOf("#B0FFFFFF"),BorderBrush=Ui.Accent,MinWidth=90,
                MaxWidth=Math.Max(90,(box.Rect.Right-p.X)*Scale),Padding=new Thickness(1)};
            overlay.Children.Add(editor);
            Canvas.SetLeft(editor,Math.Min(p.X*Scale,ActualWidth-92));
            Canvas.SetTop(editor,Math.Min(p.Y*Scale,ActualHeight-editor.FontSize-12));
            editor.Focus();
        }

        //输入完成后把文字纳入统一的撤销栈。
        void CommitText()
        {
            if(editor==null)return;
            string text=editor.Text;
            overlay.Children.Remove(editor);
            editor=null;
            if(!string.IsNullOrWhiteSpace(text))
                AddMark(new Mark{Kind="text",Text=text,A=textAt,Size=(thickness*6+5)/Scale,Color=color});
        }

        //刷新历史按钮状态。
        void History()
        {
            undo.IsEnabled=marks.Count>0;
            redo.IsEnabled=undone.Count>0;
            UpdateTextActions();
            canvas.InvalidateVisual();
        }

        //提交一笔后废弃分叉的历史记录。
        void AddMark(Mark mark)
        {
            if(mark.Translation==null)recognized=null;
            marks.Add(mark);
            undone.Clear();
            History();
        }

        //移除最后一笔。
        void Undo()
        {
            CancelReading();
            CommitText();
            if(marks.Count==0)return;
            if(marks[marks.Count-1].Translation==null)recognized=null;
            undone.Push(marks[marks.Count-1]);
            marks.RemoveAt(marks.Count-1);
            History();
        }

        //恢复上次撤销的标注。
        void Redo()
        {
            CancelReading();
            if(undone.Count==0)return;
            if(undone.Peek().Translation==null)recognized=null;
            marks.Add(undone.Pop());
            History();
        }

        //只允许标注出现在选区内。
        void DrawMarks(DrawingContext dc,bool exporting=false,bool original=false)
        {
            dc.PushClip(new RectangleGeometry(box.Rect));
            foreach(var mark in marks)
                if(!original||mark.Translation==null)mark.Draw(dc,pixelated,pixels,exporting);
            if(!exporting&&waiting!=null)dc.DrawDrawing(waiting);
            current?.Draw(dc,pixelated,pixels);
            dc.Pop();
        }

        //没有标注时直接取原始位图区域。
        BitmapSource RenderSelection(bool original=false)
        {
            var r=box.Rect;
            int w=(int)r.Width,h=(int)r.Height;
            if(marks.TrueForAll(m=>m.Translation!=null&&(original||!m.Translation.Visible)))
                return new CroppedBitmap(image,new Int32Rect((int)r.X,(int)r.Y,w,h));
            var visual=new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.NearestNeighbor);
            using(var dc=visual.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(-r.X,-r.Y));
                dc.DrawImage(image,new Rect(pixels));
                DrawMarks(dc,true,original);
                dc.Pop();
            }
            var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            return bitmap;
        }

        //只有显式保存才将 PNG 写入用户选定的文件。
        void Output(bool save)
        {
            if(reading!=null)return;
            CommitText();
            try
            {
                var frame=RenderSelection();
                if(save)
                {
                    var dialog=new SaveFileDialog{FileName=$"清帧截图_{DateTime.Now:yyyyMMdd_HHmmss}",Filter="PNG 图片|*.png",DefaultExt=".png"};
                    if(dialog.ShowDialog(this)!=true)return;
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(frame));
                    using(var file=File.Create(dialog.FileName))png.Save(file);
                }
                else Clipboard.SetImage(frame);
                Close();
            }
            catch(Exception error)
            {
                MessageBox.Show(this,error.Message,save?"无法保存截图":"无法复制截图",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }
    }
}
