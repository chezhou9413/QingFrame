using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QingFrame
{
    //只保留当前合成帧，使用 GIF 自带的帧间隔循环预览。
    sealed class GifLoop : IDisposable
    {
        readonly Image source;
        readonly Bitmap frame;
        readonly Graphics graphics;
        readonly int[] ends;
        readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Render);
        readonly Stopwatch clock=new Stopwatch();
        public readonly WriteableBitmap View;
        int index=-1;

        //读取每帧延迟，单帧图片无需计时器。
        public GifLoop(string path)
        {
            source=Image.FromFile(path);
            int n=source.GetFrameCount(FrameDimension.Time);
            int w=source.Width,h=source.Height;
            View=new WriteableBitmap(w,h,96,96,PixelFormats.Pbgra32,null);
            frame=new Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            graphics=Graphics.FromImage(frame);
            ends=new int[n];
            if(n>1)
            {
                var delays=source.GetPropertyItem(0x5100).Value;
                for(int i=0;i<n;i++) ends[i]=(i==0?0:ends[i-1])+Math.Max(10,BitConverter.ToInt32(delays,4*i)*10);
            }
            timer.Tick+=Tick;
            Start();
        }

        //展开预览时恢复循环。
        public void Start()
        {
            clock.Start();
            Tick(this,EventArgs.Empty);
        }

        //收起后停止帧刷新。
        public void Stop()
        {
            timer.Stop();
            clock.Stop();
        }

        //按当前播放时钟取帧，图像合成后直接更新缓冲区。
        void Tick(object sender,EventArgs e)
        {
            int i=0;
            if(ends.Length>1)
            {
                int ms=(int)(clock.ElapsedMilliseconds%ends[ends.Length-1]);
                i=Array.BinarySearch(ends,ms);
                i=i>=0?i+1:~i;
                timer.Interval=TimeSpan.FromMilliseconds(Math.Max(8,ends[i]-ms));
                timer.Start();
            }
            if(i==index)return;
            index=i;
            source.SelectActiveFrame(FrameDimension.Time,i);
            graphics.DrawImage(source,0,0,frame.Width,frame.Height);
            var data=frame.LockBits(new Rectangle(0,0,frame.Width,frame.Height),ImageLockMode.ReadOnly,frame.PixelFormat);
            View.WritePixels(new Int32Rect(0,0,frame.Width,frame.Height),data.Scan0,data.Stride*frame.Height,data.Stride);
            frame.UnlockBits(data);
        }

        //及时释放对临时 GIF 的文件引用。
        public void Dispose()
        {
            Stop();
            timer.Tick-=Tick;
            graphics.Dispose();
            frame.Dispose();
            source.Dispose();
        }
    }
}
