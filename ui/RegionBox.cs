using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace QingFrame
{
    //在原始像素坐标中拖动和缩放选区，供截图与视频裁剪共用。
    sealed class RegionBox
    {
        readonly Rect bounds;
        readonly int minimum;
        readonly bool even;
        public Rect Rect = Rect.Empty;
        Point anchor;
        Rect initial;
        int mode;

        //视频编码需要偶数尺寸。
        public RegionBox(int width,int height,int min,bool align)
        {
            bounds=new Rect(0,0,width,height);
            minimum=Math.Min(Math.Min(width,height),min);
            even=align;
        }

        //命中四边或四角时同时设置对应的位。
        int Hit(Point p,double r)
        {
            if(Rect.IsEmpty) return 0;
            var big=Rect;
            big.Inflate(r,r);
            if(!big.Contains(p)) return 0;
            int x=Math.Abs(p.X-Rect.Left)<=r?1:Math.Abs(p.X-Rect.Right)<=r?4:0;
            int y=Math.Abs(p.Y-Rect.Top)<=r?2:Math.Abs(p.Y-Rect.Bottom)<=r?8:0;
            return x+y!=0?x+y:16;
        }

        //对不同的拖动方向使用对应指针。
        public Cursor Pointer(Point p,double r)
        {
            switch(Hit(p,r))
            {
                case 1:case 4:return Cursors.SizeWE;
                case 2:case 8:return Cursors.SizeNS;
                case 3:case 12:return Cursors.SizeNWSE;
                case 6:case 9:return Cursors.SizeNESW;
                case 16:return Cursors.SizeAll;
                default:return Cursors.Cross;
            }
        }

        //开始一次移动、缩放或者新建选择。
        public void Begin(Point p,double radius)
        {
            mode=Hit(p,radius);
            initial=Rect;
            anchor=p;
        }

        //限制到原图范围。
        static double Limit(double n,double max)=>Math.Max(0,Math.Min(max,Math.Round(n)));

        //保持所选坐标为整数像素。
        public void Drag(Point p)
        {
            double x=Limit(p.X,bounds.Width),y=Limit(p.Y,bounds.Height);
            if(mode==16)
            {
                Rect=new Rect(Limit(initial.X+x-anchor.X,bounds.Width-initial.Width),
                    Limit(initial.Y+y-anchor.Y,bounds.Height-initial.Height),initial.Width,initial.Height);
                return;
            }
            if(mode==0)
                Rect=new Rect(new Point(Math.Round(anchor.X),Math.Round(anchor.Y)),new Point(x,y));
            else
            {
                double left=(mode&1)!=0?Math.Min(x,initial.Right-minimum):initial.Left;
                double right=(mode&4)!=0?Math.Max(x,initial.Left+minimum):initial.Right;
                double top=(mode&2)!=0?Math.Min(y,initial.Bottom-minimum):initial.Top;
                double bottom=(mode&8)!=0?Math.Max(y,initial.Top+minimum):initial.Bottom;
                Rect=new Rect(left,top,right-left,bottom-top);
            }
            Align();
        }

        //对齐尺寸时最多去掉末端的一个像素。
        public void Align()
        {
            if(!even||Rect.IsEmpty) return;
            Rect=new Rect(Rect.X,Rect.Y,Math.Floor(Rect.Width/2)*2,Math.Floor(Rect.Height/2)*2);
        }

        //过小的框恢复上一次选区。
        public void Finish()
        {
            if(Rect.Width<minimum||Rect.Height<minimum) Rect=initial;
        }

        //暗化框外区域，控制点按屏幕比例绘制。
        public void Draw(DrawingContext dc,double unit,bool grips)
        {
            var shade=new SolidColorBrush(Color.FromArgb(114,10,19,23));
            if(Rect.IsEmpty){dc.DrawRectangle(shade,null,bounds);return;}
            var r=Rect;
            dc.DrawRectangle(shade,null,new Rect(0,0,bounds.Width,r.Top));
            dc.DrawRectangle(shade,null,new Rect(0,r.Bottom,bounds.Width,Math.Max(0,bounds.Height-r.Bottom)));
            dc.DrawRectangle(shade,null,new Rect(0,r.Top,r.Left,r.Height));
            dc.DrawRectangle(shade,null,new Rect(r.Right,r.Top,Math.Max(0,bounds.Width-r.Right),r.Height));
            var accent=Ui.ColorOf("#34D9B0");
            dc.DrawRectangle(null,new Pen(accent,1.6*unit),r);
            if(!grips) return;
            foreach(double x in new[]{r.Left,r.Left+r.Width/2,r.Right})
                foreach(double y in new[]{r.Top,r.Top+r.Height/2,r.Bottom})
                    if(x==r.Left||x==r.Right||y==r.Top||y==r.Bottom)
                        dc.DrawEllipse(Brushes.White,new Pen(Ui.Accent,unit),new Point(x,y),3.6*unit,3.6*unit);
        }
    }

    //将直接绘制的静态画布交给 WPF 合成。
    sealed class Surface : FrameworkElement
    {
        public Action<DrawingContext> Paint;
        //只重画有变化的画面。
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            Paint?.Invoke(dc);
        }
    }
}
