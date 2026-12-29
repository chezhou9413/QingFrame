using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QingFrame
{
    //点击选择窗口或在触发快捷键的显示器上拖出新区域。
    sealed partial class Picker : Window
    {
        readonly bool shot;
        readonly int[] options;
        readonly Native.Area area;
        readonly BitmapSource image;
        readonly List<Tuple<IntPtr,Rect>> windows;
        readonly Surface canvas=new Surface();
        readonly Canvas overlay=new Canvas();
        readonly RegionBox box;
        readonly Border badge,tip;
        readonly TextBlock info=Ui.Label("",12,Brushes.White);
        readonly Size pixels;
        readonly StackPanel tools=new StackPanel();
        Point anchor;
        IntPtr target;
        bool dragging,locked,creating;
        double Scale=>canvas.ActualWidth/pixels.Width;

        //冻结屏幕后才显示控件。
        public Picker(IntPtr monitor,int[] config,bool screenshot)
        {
            shot=screenshot;
            options=config;
            Title=shot?"清帧 · 区域截图":"清帧 · 选区录屏";
            area=Native.Monitor(monitor);
            pixels=new Size(area.Width,area.Height);
            image=Native.Snapshot(area);
            windows=Native.Windows(area);
            box=new RegionBox(area.Width,area.Height,shot?2:64,!shot);
            Topmost=true;
            ShowInTaskbar=false;
            ResizeMode=ResizeMode.NoResize;
            WindowStyle=WindowStyle.None;
            WindowStartupLocation=WindowStartupLocation.Manual;
            Left=0; Top=0; Width=area.Width; Height=area.Height;
            FontFamily=Ui.Font;
            Background=Brushes.Black;
            UseLayoutRounding=true;
            var grid=new Grid();
            Content=grid;
            grid.Children.Add(canvas);
            grid.Children.Add(overlay);
            RenderOptions.SetBitmapScalingMode(canvas,BitmapScalingMode.NearestNeighbor);
            canvas.Paint=Draw;
            canvas.MouseLeftButtonDown+=Down;
            canvas.MouseLeftButtonUp+=Up;
            canvas.MouseMove+=Move;
            MouseRightButtonDown+=(s,e)=>Cancel();
            PreviewKeyDown+=Keys;
            badge=Ui.Box(info,6,6);
            var text=shot?"拖动截图   ·   点击选择窗口   ·   Esc 取消":"拖动框选   ·   单击选择窗口   ·   Esc 取消";
            tip=Ui.Box(Ui.Label(text,13,Brushes.White),10,10);
            foreach(var item in new[]{badge,tip})
            {
                item.Background=Ui.Ink;
                item.IsHitTestVisible=false;
                item.BorderThickness=new Thickness(0);
                overlay.Children.Add(item);
            }
            overlay.Children.Add(tools);
            if(shot)ShotTools();else VideoTools();
            tools.Visibility=Visibility.Collapsed;
            Loaded+=(s,e)=>{
                Native.Cover(this,area);
                Activate();
                Focus();
                UpdateLayout();
                Canvas.SetTop(tip,18);
                Canvas.SetLeft(tip,(ActualWidth-tip.ActualWidth)/2);
                Hover(Position());
            };
        }

        //将逻辑坐标换算成物理像素。
        Point Position()
        {
            Point p=Mouse.GetPosition(canvas);
            return new Point(Math.Max(0,Math.Min(pixels.Width,p.X/Scale)),
                Math.Max(0,Math.Min(pixels.Height,p.Y*pixels.Height/canvas.ActualHeight)));
        }

        //遮罩与标注都基于同一张冻结帧。
        void Draw(DrawingContext dc)
        {
            if(Scale<=0)return;
            dc.PushTransform(new ScaleTransform(Scale,canvas.ActualHeight/pixels.Height));
            dc.DrawImage(image,new Rect(pixels));
            if(locked)DrawMarks(dc);
            box.Draw(dc,1/Scale,locked&&tool==null);
            dc.Pop();
        }

        //悬停时高亮最上层窗口。
        void Hover(Point p)
        {
            var hit=windows.FirstOrDefault(w=>w.Item2.Contains(p));
            target=hit?.Item1??IntPtr.Zero;
            box.Rect=hit?.Item2??new Rect(pixels);
            box.Align();
            ArrangeTools();
        }

        //有绘图工具时先处理标注手势。
        void Down(object sender,MouseButtonEventArgs e)
        {
            if(shot)
            {
                CancelReading();
                previousSelection=locked?box.Rect:Rect.Empty;
            }
            anchor=Position();
            CommitText();
            if(e.ClickCount>=2&&locked&&tool==null&&box.Rect.Contains(anchor)){Accept();return;}
            if(locked&&tool!=null&&box.Rect.Contains(anchor))
            {
                if(tool=="text"){EditText(anchor);return;}
                current=new Mark{Kind=tool,A=anchor,B=anchor,Size=thickness/Scale,Color=color};
            }
            else
            {
                creating=!locked;
                if(creating)Hover(anchor);else box.Begin(anchor,6/Scale);
            }
            dragging=true;
            canvas.CaptureMouse();
            e.Handled=true;
        }

        //拖拽超过四个界面像素时切换为自由框选。
        void Move(object sender,MouseEventArgs e)
        {
            if(Scale<=0)return;
            var p=Position();
            if(!dragging)
            {
                if(!locked)Hover(p);
                canvas.Cursor=locked&&tool==null?box.Pointer(p,6/Scale):Cursors.Cross;
                return;
            }
            if(e.LeftButton!=MouseButtonState.Pressed){dragging=false;canvas.ReleaseMouseCapture();return;}
            if(current!=null)
            {
                current.B=p;
                if(tool=="pen")current.Points.Add(p);
                canvas.InvalidateVisual();
                return;
            }
            if(creating)
            {
                if((p-anchor).Length<4/Scale)return;
                creating=false;
                box.Rect=Rect.Empty;
                box.Begin(anchor,0);
            }
            target=IntPtr.Zero;
            box.Drag(p);
            tools.Visibility=Visibility.Collapsed;
            ArrangeTools();
        }

        //结束笔画或锁定选区。
        void Up(object sender,MouseButtonEventArgs e)
        {
            if(!dragging)return;
            dragging=false;
            canvas.ReleaseMouseCapture();
            if(current!=null){AddMark(current);current=null;return;}
            if(!creating)box.Finish();
            locked=!box.Rect.IsEmpty&&(shot||(box.Rect.Width>=64&&box.Rect.Height>=64));
            if(!locked){Hover(Position());return;}
            tip.Visibility=Visibility.Collapsed;
            tools.Visibility=Visibility.Visible;
            ArrangeTools();
            Ui.Fade(tools);
            if(shot&&previousSelection!=box.Rect)SelectionChanged();
        }

        //靠近边缘的选区自动调换工具栏位置。
        void ArrangeTools()
        {
            canvas.InvalidateVisual();
            var r=box.Rect;
            if(r.IsEmpty)return;
            info.Text=(target!=IntPtr.Zero?"窗口  ":"")+$"{r.Width:0} × {r.Height:0}";
            if(shot&&locked&&reading==null&&TranslationNotice!=null)
                info.Text+="  ·  "+TranslationNotice+"  ·  Ctrl+Shift+T 重译";
            var available=new Size(double.PositiveInfinity,double.PositiveInfinity);
            badge.Measure(available);
            double x=r.Left*Scale,y=r.Top*Scale;
            Canvas.SetLeft(badge,Math.Max(3,Math.Min(x,ActualWidth-badge.DesiredSize.Width-5)));
            Canvas.SetTop(badge,y>36?y-32:y+5);
            if(tools.Visibility!=Visibility.Visible)return;
            tools.Measure(available);
            var size=tools.DesiredSize;
            double left=Math.Min(ActualWidth-size.Width-8,r.Right*Scale-size.Width);
            double top=r.Bottom*Scale+10;
            if(top+size.Height>ActualHeight-8)top=y-size.Height-10;
            if(top<8)top=ActualHeight-size.Height-12;
            Canvas.SetLeft(tools,Math.Max(8,left));
            Canvas.SetTop(tools,Math.Max(8,top));
        }

        //录屏只交回句柄、四边裁剪量和本次录制选项。
        void Accept()
        {
            if(!locked)return;
            if(shot){Output(false);return;}
            var r=box.Rect;
            Program.Reply($"{target.ToInt64()} {r.Left:0} {r.Top:0} {area.Width-r.Right:0} {area.Height-r.Bottom:0} {options[0]} {options[1]} {options[2]}");
            Close();
        }

        //编辑文字时先取消输入。
        void Cancel()
        {
            if(CancelReading())return;
            if(editor!=null){overlay.Children.Remove(editor);editor=null;return;}
            Close();
        }

        //选区快捷操作。
        void Keys(object sender,KeyEventArgs e)
        {
            if(e.Key==Key.Escape){Cancel();e.Handled=true;return;}
            if(editor!=null){if(e.Key==Key.Enter){CommitText();e.Handled=true;}return;}
            if(!locked)return;
            if(e.Key==Key.Enter){Accept();e.Handled=true;return;}
            if(shot&&Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&(e.Key==Key.C||e.Key==Key.T))
            {
                if(!e.IsRepeat)ReadSelection(e.Key==Key.C,retranslate:e.Key==Key.T);
                e.Handled=true;
                return;
            }
            if(!shot||Keyboard.Modifiers!=ModifierKeys.Control)return;
            switch(e.Key)
            {
                case Key.C: Output(false);break;
                case Key.T: if(!e.IsRepeat)ReadSelection(false);break;
                case Key.S: Output(true);break;
                case Key.Z: Undo();break;
                case Key.Y: Redo();break;
                default:return;
            }
            e.Handled=true;
        }

        //本次录制可以临时更改默认画质或声音。
        void VideoTools()
        {
            var row=Ui.Row();
            for(int i=0;i<3;i++)
            {
                int n=i;
                Button button=null;
                Action paint=()=>{
                    bool on=options[n]!=0;
                    button.Content=Ui.Label(n==0?(on?"专业 · 60 FPS":"日常 · 30 FPS"):
                        (n==1?"内录":"麦克风")+(on?" 开":" 关"),12,on||n==0?Ui.Accent:Ui.Sub,true);
                    button.Background=on||n==0?Ui.Mint:Ui.Fill;
                };
                button=Ui.Button("",()=>{options[n]^=1;paint();ArrangeTools();});
                button.Padding=new Thickness(10,0,10,0);
                button.Margin=new Thickness(0,0,5,0);
                paint();
                row.Children.Add(button);
            }
            row.Children.Add(Ui.Button("录制",Accept,"video",true,"Enter 开始录制"));
            row.Children.Add(Ui.Button("",Close,"close",false,"取消"));
            tools.Children.Add(Ui.Box(row,6));
        }
    }
}
