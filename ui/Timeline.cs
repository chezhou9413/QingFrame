using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace QingFrame
{
    //中间点击定位，两端的短把手负责选择导出片段。
    sealed class Timeline : FrameworkElement
    {
        static readonly Brush Selected=Ui.ColorOf("#92CEB9");
        readonly Pen grip=new Pen(Brushes.White,1),head=new Pen(Ui.Accent,2);
        public int Total,First,Last,Position;
        public Action<int,bool> Change;
        int handle;

        //手柄留在轨道两端，避免遮挡中间的播放位置。
        public Timeline()
        {
            Height=27;
            Cursor=Cursors.Hand;
            ToolTip="点击定位，拖动左右把手截取片段，双击恢复完整时长";
            Focusable=false;
        }

        //媒体就绪后设置原始时长。
        public void Init(int length)
        {
            Total=Last=length;
            First=Position=0;
            InvalidateVisual();
        }

        //播放位置映射到轨道。
        double X(int time)=>10+(ActualWidth-20)*time/Math.Max(1d,Total);

        //播放头与片段范围共用一条时间线。
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            if(Total==0)return;
            double a=X(First),b=X(Last),c=X(Math.Max(First,Math.Min(Last,Position)));
            dc.DrawRoundedRectangle(Ui.Line,null,new Rect(8,11,Math.Max(0,ActualWidth-16),5),2,2);
            dc.DrawRoundedRectangle(Selected,null,new Rect(a,11,b-a,5),2,2);
            dc.DrawRoundedRectangle(Ui.Accent,null,new Rect(a,11,c-a,5),2,2);
            foreach(double x in new[]{a-4,b+4})
            {
                dc.DrawRoundedRectangle(Ui.Accent,null,new Rect(x-4,4,8,19),3,3);
                dc.DrawLine(grip,new Point(x,10),new Point(x,17));
            }
            dc.DrawEllipse(Brushes.White,head,new Point(c,13.5),4,4);
        }

        //按下时确定拖动目标。
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if(Total==0)return;
            if(e.ClickCount==2){Init(Total);Change(0,true);return;}
            double x=e.GetPosition(this).X;
            handle=Math.Abs(x-X(First)+4)<5?1:Math.Abs(x-X(Last)-4)<5?2:0;
            CaptureMouse();
            if(handle==0)Seek(x);
        }

        //范围始终限制在原片的时长内。
        void Seek(double x)
        {
            int ms=(int)Math.Round((x-10)*Total/(ActualWidth-20));
            int min=Math.Min(200,Total);
            if(handle==1)First=Math.Max(0,Math.Min(ms,Last-min));
            if(handle==2)Last=Math.Min(Total,Math.Max(ms,First+min));
            Position=handle==1?First:handle==2?Math.Max(First,Last-35):Math.Max(First,Math.Min(Last,ms));
            Change(Position,handle!=0);
            InvalidateVisual();
        }

        //拖动时同步预览。
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(IsMouseCaptured)Seek(e.GetPosition(this).X);
        }

        //释放时间线鼠标捕获。
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if(IsMouseCaptured)ReleaseMouseCapture();
        }
    }
}
