using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QingFrame
{
    //一笔标注由原始像素坐标描述，导出时复用同一套绘制逻辑。
    sealed class Mark
    {
        public string Kind, Text;
        public Point A,B;
        public double Size;
        public Brush Color;
        public TranslationLayer Translation;
        public readonly List<Point> Points=new List<Point>();

        //使用矢量路径绘制图形，文字按实际像素输出。
        public void Draw(DrawingContext dc,BitmapSource pixelated,Size full,bool exporting=false)
        {
            if(Translation!=null){Translation.Draw(dc,exporting);return;}
            var pen=new Pen(Color,Size){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
            var box=new Rect(A,B);
            switch(Kind)
            {
                case "rect":dc.DrawRectangle(null,pen,box);break;
                case "oval":
                    dc.DrawEllipse(null,pen,new Point(box.X+box.Width/2,box.Y+box.Height/2),box.Width/2,box.Height/2);
                    break;
                case "pen":
                    if(Points.Count==0){dc.DrawEllipse(Color,null,A,Size/2,Size/2);break;}
                    var path=new StreamGeometry();
                    using(var ctx=path.Open())
                    {
                        ctx.BeginFigure(A,false,false);
                        ctx.PolyLineTo(Points,true,false);
                    }
                    dc.DrawGeometry(null,pen,path);
                    break;
                case "arrow":
                    var v=A-B;
                    if(v.Length<1) return;
                    double length=Math.Min(v.Length*.75,Size*5);
                    v.Normalize();
                    var back=B+v*length;
                    var half=new Vector(-v.Y,v.X)*(length*.44);
                    var head=new StreamGeometry();
                    using(var ctx=head.Open())
                    {
                        ctx.BeginFigure(B,true,true);
                        ctx.LineTo(back+half,true,false);
                        ctx.LineTo(back-half,true,false);
                    }
                    dc.DrawLine(pen,A,back);
                    dc.DrawGeometry(Color,null,head);
                    break;
                case "text":
                    var font=new Typeface(Ui.Font,FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
                    dc.DrawText(new FormattedText(Text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,Size,Color,1),A);
                    break;
                case "blur":
                    dc.PushClip(new RectangleGeometry(box));
                    dc.DrawImage(pixelated,new Rect(full));
                    dc.Pop();
                    break;
            }
        }
    }
}
