using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gdi = System.Drawing;

namespace QingFrame
{
    //按物理坐标获取显示器、可捕获窗口和选区底图。
    static class Native
    {
        //Win32 矩形使用屏幕坐标。
        [StructLayout(LayoutKind.Sequential)]
        public struct Area
        {
            public int Left, Top, Right, Bottom;
            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }

        //显示器边界及其工作区。
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorData
        {
            public int Size;
            public Area Bounds, Work;
            public uint Flags;
        }

        delegate bool EnumWindow(IntPtr handle, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool GetMonitorInfo(IntPtr display, ref MonitorData data);
        [DllImport("user32.dll")]
        static extern bool EnumWindows(EnumWindow callback, IntPtr data);
        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")]
        static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern bool GetCursorPos(out Gdi.Point cursor);
        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(Gdi.Point cursor, uint flags);
        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        static extern int GetFrame(IntPtr handle, int type, out Area rect, int bytes);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        static extern int GetCloak(IntPtr handle, int type, out int value, int bytes);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetWindowPos(IntPtr window, IntPtr previous, int x, int y, int width, int height, uint flags);
        [DllImport("gdi32.dll")]
        static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("user32.dll")]
        static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr window);

        //取得触发快捷键时的屏幕边界。
        public static Area Monitor(IntPtr display, bool work = false)
        {
            var data = new MonitorData { Size = Marshal.SizeOf(typeof(MonitorData)) };
            if (!GetMonitorInfo(display, ref data)) throw new Win32Exception();
            return work ? data.Work : data.Bounds;
        }

        //首次跟随指针所在屏幕，收起和展开时跟随用户移动后的窗口。
        public static void PlacePreview(Window window, bool compact, bool opening=false)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var display = opening && GetCursorPos(out var cursor)
                ? MonitorFromPoint(cursor, 2) : MonitorFromWindow(handle, 2);
            var area = Monitor(display, true);
            var scale = VisualTreeHelper.GetDpi(window);
            int width = (int)Math.Round(compact ? 286*scale.DpiScaleX : Math.Max(560*scale.DpiScaleX,area.Width*.6));
            int height = (int)Math.Round(compact ? 60*scale.DpiScaleY : Math.Max(340*scale.DpiScaleY,area.Height*.6));
            width = Math.Min(width,area.Width);
            height = Math.Min(height,area.Height);
            int x = compact ? area.Right-width-(int)(18*scale.DpiScaleX) : area.Left+(area.Width-width)/2;
            int y = compact ? area.Bottom-height-(int)(18*scale.DpiScaleY) : area.Top+(area.Height-height)/2;
            const uint keepFocusAndOrder = 0x0010 | 0x0004;
            if (!SetWindowPos(handle,IntPtr.Zero,Math.Max(x,area.Left),Math.Max(y,area.Top),
                width,height,keepFocusAndOrder)) throw new Win32Exception();
        }

        //全屏遮罩对齐原始像素，不依赖主显示器的缩放值。
        public static void Cover(Window window, Area area)
        {
            var h = new WindowInteropHelper(window).Handle;
            if (!SetWindowPos(h, new IntPtr(-1), area.Left, area.Top, area.Width, area.Height, 0x40))
                throw new Win32Exception();
            if (GetForegroundWindow() != h) SetForegroundWindow(h);
        }

        //限制小窗的外轮廓，不使用需要持续合成的透明大窗口。
        public static void Round(Window window, int radius)
        {
            var h = new WindowInteropHelper(window).Handle;
            if (h == IntPtr.Zero || window.ActualWidth < 1 || window.ActualHeight < 1) return;
            var dpi = VisualTreeHelper.GetDpi(window).DpiScaleX;
            int d = (int)(2 * radius * dpi);
            var region = CreateRoundRectRgn(0, 0, (int)Math.Round(window.ActualWidth*dpi)+1,
                (int)Math.Round(window.ActualHeight*dpi)+1, d, d);
            if (SetWindowRgn(h, region, true) == 0) DeleteObject(region);
        }

        //冻结一帧后再创建遮罩，避免标注栏或遮罩进入截图。
        public static BitmapSource Snapshot(Area area)
        {
            using (var image = new Gdi.Bitmap(area.Width, area.Height, Gdi.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var dc = Gdi.Graphics.FromImage(image))
                    dc.CopyFromScreen(area.Left, area.Top, 0, 0, image.Size, Gdi.CopyPixelOperation.SourceCopy);
                var rect = new Gdi.Rectangle(0, 0, image.Width, image.Height);
                var data = image.LockBits(rect, Gdi.Imaging.ImageLockMode.ReadOnly, image.PixelFormat);
                var source = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgr32, null,
                    data.Scan0, data.Stride * image.Height, data.Stride);
                image.UnlockBits(data);
                source.Freeze();
                return source;
            }
        }

        //按窗口层级排列，点击时选取指针下方最上层的可见窗口。
        public static List<Tuple<IntPtr, Rect>> Windows(Area area)
        {
            var result = new List<Tuple<IntPtr, Rect>>();
            var desktop = GetShellWindow();
            EnumWindows((h, _) =>
            {
                if (h == desktop || !IsWindowVisible(h) || IsIconic(h)) return true;
                if (GetCloak(h, 14, out int hidden, 4) == 0 && hidden != 0) return true;
                if (GetFrame(h, 9, out var r, 16) != 0 || r.Width < 24 || r.Height < 24) return true;
                var box = new Rect(r.Left - area.Left, r.Top - area.Top, r.Width, r.Height);
                box.Intersect(new Rect(0, 0, area.Width, area.Height));
                if (!box.IsEmpty) result.Add(Tuple.Create(h, box));
                return true;
            }, IntPtr.Zero);
            return result;
        }
    }
}
