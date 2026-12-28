using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QingFrame
{
    //预览和设置共用的圆角桌面窗口。
    class PanelWindow : Window
    {
        protected readonly StackPanel Body = new StackPanel();
        protected readonly Border Panel;

        //只在尺寸变化时更新窗口轮廓。
        protected PanelWindow(string title, double width=double.NaN)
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
            if(!double.IsNaN(width))
            {
                SizeToContent=SizeToContent.Height;
                WindowStartupLocation=WindowStartupLocation.CenterScreen;
            }
            Panel=Ui.Box(Body,10,14);
            Content=Panel;
            SizeChanged += (s,e)=>Native.Round(this,14);
            Loaded += (s,e)=>{ Native.Round(this,14); Ui.Fade(Body); };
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

        //预览可以最小化，切换到其他应用时保留未保存的录屏。
        protected void Header(string title, string icon, TextBlock state, bool minimize=false)
        {
            var mark=Ui.Icon(icon,Ui.Accent,19);
            mark.Margin=new Thickness(4,0,8,0);
            var left=Ui.Row(mark,Ui.Label(title,14,Ui.Ink,true));
            var close=Ui.Button("",Close,"close",false,"关闭");
            close.Background=Brushes.Transparent;
            state.Margin=new Thickness(4,0,6,0);
            var right=Ui.Row(state);
            if(minimize)
            {
                var hide=Ui.Button("",()=>WindowState=WindowState.Minimized,"minimize",false,"最小化");
                hide.Background=Brushes.Transparent;
                right.Children.Add(hide);
            }
            right.Children.Add(close);
            var row=Ui.Ends(left,right,36);
            row.Margin=new Thickness(0,0,0,7);
            DragArea(row);
            Body.Children.Add(row);
        }
    }
}
