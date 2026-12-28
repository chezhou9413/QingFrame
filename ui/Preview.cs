using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace QingFrame
{
    //停录后打开原片，所有修改先在播放器内预览。
    sealed partial class Preview : PanelWindow
    {
        readonly int fps;
        readonly string original=Path.GetFullPath("original.mp4");
        readonly VideoView screen=new VideoView{Height=205};
        readonly Timeline line=new Timeline();
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(75)};
        readonly TextBlock state=Ui.Label("打开中…",12,Ui.Sub);
        readonly TextBlock time=Ui.Label("",12,Ui.Sub);
        readonly TextBlock hint=Ui.Label("临时视频",11.5,Ui.Sub);
        readonly StackPanel playerTools=new StackPanel();
        readonly StackPanel actions=new StackPanel();
        readonly Button play,crop,speed,zoom,reset,makeGif,save,copy;
        readonly Grid playback;
        readonly Grid bottom;
        readonly int[] rates={50,75,100,125,150,200,300,400};
        int percent=100;
        bool playing,busy,compact,saved;
        GifLoop gif;
        MediaPlayer Player=>screen.Player;

        //首屏将常用操作压缩为两行，时间轴两端可截取片段。
        public Preview(int frames) : base("录屏预览",388)
        {
            fps=frames;
            Topmost=true;
            Header("录屏预览","video",state);
            Body.Children.Add(screen);
            Body.Children.Add(playerTools);
            playerTools.Children.Add(line);
            play=Ui.Button("",Toggle,"play",false,"空格 播放 / 暂停");
            play.Background=Brushes.Transparent;
            crop=Ui.Button("",Crop,"crop",false,"拖动边角裁剪画面");
            speed=Ui.Button("1×",Speeds,null,false,"播放和导出倍速");
            speed.Width=60;
            zoom=Ui.Button("1:1",Zoom,null,false,"按屏幕实际像素查看，可拖动画面");
            reset=Ui.Button("",Reset,"reset",false,"恢复原始画幅、片段与倍速");
            var edits=Ui.Row(zoom,crop,speed,reset);
            foreach(Button b in edits.Children)b.Margin=new Thickness(4,0,0,0);
            playback=Ui.Ends(Ui.Row(play,time),edits,37);
            playerTools.Children.Add(playback);
            Body.Children.Add(actions);
            actions.Margin=new Thickness(0,7,0,0);
            makeGif=Ui.Button("GIF",()=>GifAction(),null,false,"按当前选区和倍速生成动图");
            save=Ui.Button("保存",()=>Deliver(true),"save");
            copy=Ui.Button("复制视频",()=>Deliver(false),"copy",true,"Ctrl+C");
            save.Margin=new Thickness(5,0,5,0);
            hint.Margin=new Thickness(4,0,5,0);
            bottom=Ui.Ends(hint,Ui.Row(makeGif,save,copy),37);
            actions.Children.Add(bottom);
            playerTools.IsEnabled=actions.IsEnabled=screen.IsEnabled=false;
            screen.Toggle=Toggle;
            line.Change=(pos,modified)=>{
                Pause();
                Player.Position=TimeSpan.FromMilliseconds(pos);
                if(modified)Changed();
                ShowTime();
            };
            Player.MediaOpened+=Opened;
            Player.MediaFailed+=(s,e)=>{
                MessageBox.Show(this,"系统播放器无法读取录屏。\n"+e.ErrorException.Message,"清帧");
                state.Text="预览不可用";
                hint.Text="可保留原片";
                actions.IsEnabled=true;
                makeGif.IsEnabled=false;
            };
            Player.MediaEnded+=(s,e)=>Rewind();
            timer.Tick+=(s,e)=>Tick();
            PreviewKeyDown+=KeyPressed;
            Loaded+=(s,e)=>{Native.Dock(this);Player.Open(new Uri(original));};
            Closing+=(s,e)=>{if(busy)e.Cancel=true;};
            Closed+=(s,e)=>{timer.Stop();gif?.Dispose();Player.Close();};
        }

        //按视频比例安排播放器高度，限制在紧凑窗口内。
        void Opened(object sender,EventArgs e)
        {
            if(!Player.NaturalDuration.HasTimeSpan||Player.NaturalVideoWidth==0)
                throw new InvalidDataException("录屏没有可用视频帧。");
            int w=Player.NaturalVideoWidth,h=Player.NaturalVideoHeight;
            screen.Init(w,h);
            screen.Height=Math.Max(126,Math.Min(246,366d*h/w));
            line.Init((int)Math.Round(Player.NaturalDuration.TimeSpan.TotalMilliseconds));
            playerTools.IsEnabled=actions.IsEnabled=screen.IsEnabled=true;
            Changed();
            UpdateLayout();
            Native.Dock(this);
            Toggle();
        }

        //时长较长时才显示小时。
        static string Clock(int ms)
        {
            var t=TimeSpan.FromMilliseconds(ms);
            return ms>=3600000?t.ToString(@"h\:mm\:ss"):t.ToString(@"mm\:ss\.f");
        }

        //拖动时可直接查看截取区间。
        void ShowTime()
        {
            time.Text=Clock(line.Position)+" / "+Clock(line.Last);
            line.InvalidateVisual();
        }

        //播放器暂停时停止轮询。
        void Pause()
        {
            if(playing)Player.Pause();
            timer.Stop();
            playing=false;
            play.Content=Ui.Icon("play");
        }

        //只播放用户选中的片段。
        void Toggle()
        {
            if(line.Total==0||busy||gif!=null||compact)return;
            if(playing){Pause();return;}
            if(line.Position<line.First||line.Position>=line.Last-15)
                Player.Position=TimeSpan.FromMilliseconds(line.First);
            Player.SpeedRatio=percent/100d;
            Player.Play();
            timer.Start();
            playing=true;
            play.Content=Ui.Icon("pause");
        }

        //片段播放结束后回到选中起点。
        void Rewind()
        {
            Pause();
            line.Position=line.First;
            Player.Position=TimeSpan.FromMilliseconds(line.First);
            ShowTime();
        }

        //更新进度与选区终点。
        void Tick()
        {
            line.Position=(int)Player.Position.TotalMilliseconds;
            if(line.Position>=line.Last){Rewind();return;}
            ShowTime();
        }

        //可视化裁剪框只对导出结果生效。
        void Crop()
        {
            Pause();
            screen.Edit(!screen.Editing);
            crop.Background=screen.Editing?Ui.Mint:Ui.Fill;
            crop.Content=Ui.Icon(screen.Editing?"check":"crop");
            zoom.IsEnabled=!screen.Editing;
            zoom.Background=Ui.Fill;
            Changed();
        }

        //在实际像素与小窗适应模式间切换。
        void Zoom()
        {
            screen.Zoom();
            zoom.Background=screen.NativeSize?Ui.Mint:Ui.Fill;
        }

        //从常用倍速中选择预览及导出速度。
        void Speeds()
        {
            var menu=new ContextMenu{PlacementTarget=speed,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
            foreach(int rate in rates)
            {
                var entry=new MenuItem{Header=(rate/100d).ToString("0.##")+"×",IsChecked=percent==rate};
                entry.Click+=(s,e)=>{percent=rate;Player.SpeedRatio=percent/100d;Changed();};
                menu.Items.Add(entry);
            }
            menu.IsOpen=true;
        }

        //还原所有非破坏性编辑。
        void Reset()
        {
            if(screen.Editing)Crop();
            screen.ClearCrop();
            percent=100;
            Player.SpeedRatio=1;
            zoom.Background=Ui.Fill;
            line.Init(line.Total);
            Rewind();
            Changed();
        }

        //刷新尺寸和导出预估时长。
        void Changed()
        {
            var r=screen.Crop;
            speed.Content=Ui.Label((percent/100d).ToString("0.##")+"×",12,Ui.Ink,true);
            state.Text=$"{r.Width:0} × {r.Height:0}   ·   {fps} FPS";
            hint.Text=screen.Editing?"拖动四角裁剪":IsOriginal?"临时视频":$"导出 {Clock((int)((line.Last-line.First)*100d/percent))}";
            ShowTime();
        }

        //预览快捷键。
        void KeyPressed(object sender,KeyEventArgs e)
        {
            if(busy)return;
            if(e.Key==Key.Escape){Close();e.Handled=true;return;}
            if(compact){if(e.Key==Key.Enter)Collapse(false);return;}
            if(line.Total==0)return;
            if(e.Key==Key.Space){Toggle();e.Handled=true;}
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.C)Deliver(false);
            if(e.Key==Key.S)Deliver(true);
        }
    }
}
