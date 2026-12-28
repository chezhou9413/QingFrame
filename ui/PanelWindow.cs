using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QingFrame
{
    //编辑器和设置共用的紧凑桌面窗口。
    class PanelWindow : Window
    {
        protected readonly StackPanel Body = new StackPanel();
        protected readonly Border Panel;

        //只在尺寸变化时更新窗口轮廓。
        protected PanelWindow(string title, int width)
        {
            Title = title + " · 清帧";
            Width=width;
            FontFamily=Ui.Font;
            FontSize=13;
            UseLayoutRounding=true;
            SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            Background=Ui.Paper;
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            SizeToContent=SizeToContent.Height;
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            Panel=Ui.Box(Body,10,14);
            Content=Panel;
            SizeChanged += (s,e)=>Native.Round(this,14);
            Loaded += (s,e)=>{ Native.Round(this,14); Ui.Fade(Body); Activate(); };
        }

        //标题区域支持拖动，按钮由自身处理按下事件。
        protected void DragArea(FrameworkElement area)
        {
            area.Cursor=Cursors.SizeAll;
            area.MouseLeftButtonDown+=(s,e)=>{
                if (e.LeftButton==MouseButtonState.Pressed) DragMove();
            };
            if (area is System.Windows.Controls.Panel p) p.Background=Brushes.Transparent;
        }

        //轻量标题栏提供拖动与关闭。
        protected void Header(string title, string icon, TextBlock state)
        {
            var mark=Ui.Icon(icon,Ui.Accent,19);
            mark.Margin=new Thickness(4,0,8,0);
            var left=Ui.Row(mark,Ui.Label(title,14,Ui.Ink,true));
            var close=Ui.Button("",Close,"close",false,"关闭");
            close.Background=Brushes.Transparent;
            state.Margin=new Thickness(4,0,6,0);
            var row=Ui.Ends(left,Ui.Row(state,close),36);
            row.Margin=new Thickness(0,0,0,7);
            DragArea(row);
            Body.Children.Add(row);
        }
    }
}
