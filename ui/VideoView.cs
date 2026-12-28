using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QingFrame
{
    //将原片交给媒体播放器连续解码，只有裁剪、缩放和移动才改变视频布局。
    sealed class VideoView : FrameworkElement
    {
        static readonly Brush Backdrop=Ui.ColorOf("#12201F");
        public readonly MediaPlayer Player=new MediaPlayer{ScrubbingEnabled=true,Volume=1,IsMuted=false};
        public Action Toggle;
        public Rect Crop=>box.Rect;
        public bool Editing,NativeSize;
        public BitmapSource Animation;
        RegionBox box;
        Rect full;
        double scale;
        Point origin,held;
        Vector pan;
        bool moved;

        //绑定原始像素尺寸。
        public void Init(int w,int h)
        {
            full=new Rect(0,0,w,h);
            box=new RegionBox(w,h,64,true){Rect=full};
            InvalidateVisual();
        }

        //裁剪期间显示整个原片，完成后按新范围预览。
        public void Edit(bool value)
        {
            Editing=value;
            NativeSize=false;
            pan=new Vector();
            Cursor=Editing?Cursors.Cross:Cursors.Hand;
            InvalidateVisual();
        }

        //恢复原始画幅和预览比例。
        public void ClearCrop()
        {
            box.Rect=full;
            Edit(false);
        }

        //像素模式下允许拖动画面逐处检查小字。
        public void Zoom()
        {
            NativeSize=!NativeSize;
            pan=new Vector();
            Cursor=NativeSize?Cursors.SizeAll:Cursors.Hand;
            InvalidateVisual();
        }

        //适应窗口时保持比例，原始大小时每个采集像素对应一个屏幕像素。
        protected override void OnRender(DrawingContext dc)
        {
            var frame=new Rect(RenderSize);
            dc.PushClip(new RectangleGeometry(frame,9,9));
            dc.DrawRectangle(Backdrop,null,frame);
            if(Animation!=null)
            {
                double z=Math.Min(ActualWidth/Animation.PixelWidth,ActualHeight/Animation.PixelHeight);
                double w=Animation.PixelWidth*z,h=Animation.PixelHeight*z;
                dc.DrawImage(Animation,new Rect((ActualWidth-w)/2,(ActualHeight-h)/2,w,h));
            }
            else if(box!=null && ActualWidth>0 && ActualHeight>0)
            {
                var src=Editing?full:Crop;
                double dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
                scale=NativeSize?1/dpi:Math.Min(ActualWidth/src.Width,ActualHeight/src.Height);
                double dx=(ActualWidth-src.Width*scale)/2,dy=(ActualHeight-src.Height*scale)/2;
                double x=dx<0?Math.Min(0,Math.Max(dx*2,dx+pan.X)):dx;
                double y=dy<0?Math.Min(0,Math.Max(dy*2,dy+pan.Y)):dy;
                if(NativeSize){x=Math.Round(x*dpi)/dpi;y=Math.Round(y*dpi)/dpi;}
                origin=new Point(x-src.Left*scale,y-src.Top*scale);
                dc.PushClip(new RectangleGeometry(new Rect(x,y,src.Width*scale,src.Height*scale)));
                dc.PushTransform(new MatrixTransform(scale,0,0,scale,origin.X,origin.Y));
                dc.DrawVideo(Player,full);
                if(Editing)box.Draw(dc,1/scale,true);
                dc.Pop();
                dc.Pop();
            }
            dc.Pop();
        }

        //限制裁剪光标在图像边界内。
        Point Pixel(Point p)
        {
            return new Point(Math.Max(0,Math.Min(full.Width,(p.X-origin.X)/scale)),
                Math.Max(0,Math.Min(full.Height,(p.Y-origin.Y)/scale)));
        }

        //从框外拖动可重画裁剪框。
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if(box==null||Animation!=null||scale<=0)return;
            moved=false;
            held=e.GetPosition(this);
            CaptureMouse();
            if(Editing)box.Begin(Pixel(held),8/scale);
        }

        //实时改变显示区域，不转码原片。
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(box==null||Animation!=null||scale<=0)return;
            var p=e.GetPosition(this);
            if(!IsMouseCaptured)
            {
                if(Editing)Cursor=box.Pointer(Pixel(p),8/scale);
                return;
            }
            if((p-held).Length>2)moved=true;
            if(Editing)box.Drag(Pixel(p));
            else if(NativeSize){pan+=p-held;held=p;}
            InvalidateVisual();
        }

        //静止点击切换播放，拖动结束后锁定裁剪框。
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if(!IsMouseCaptured)return;
            ReleaseMouseCapture();
            if(Editing)box.Finish();
            else if(!moved)Toggle();
            InvalidateVisual();
        }
    }
}
