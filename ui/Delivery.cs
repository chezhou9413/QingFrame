using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace QingFrame
{
    //仅在导出时生成成片，重复复制同一组编辑时复用临时文件。
    sealed partial class Preview
    {
        readonly Dictionary<string,string> files=new Dictionary<string,string>();
        string gifPath;
        int serial;
        double openHeight;
        bool moving;

        bool IsOriginal=>line.Total==0 || percent==100 && line.First==0 && line.Last==line.Total &&
            screen.Crop.Width==Player.NaturalVideoWidth && screen.Crop.Height==Player.NaturalVideoHeight;

        //使用确定的会话目录，参数全部是数字和内部格式名。
        async Task<string> Render(bool animated)
        {
            if(!animated&&IsOriginal)return original;
            var r=screen.Crop;
            var kind=animated?"gif":"video";
            string args=$"{line.First} {line.Last} {(int)r.X} {(int)r.Y} {(int)r.Width} {(int)r.Height} {percent} {fps}";
            string key=kind+args;
            if(files.TryGetValue(key,out string path))return path;
            int id=++serial;
            string app=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","QingFrame.exe"));
            var start=new ProcessStartInfo(app,$"--export {kind} {id} {args}"){
                WorkingDirectory=Path.GetDirectoryName(original), UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8
            };
            await Task.Run(()=>{
                using(var task=Process.Start(start))
                {
                    var error=task.StandardError.ReadToEnd();
                    task.WaitForExit();
                    if(task.ExitCode!=0)throw new IOException("媒体导出失败。\n"+error);
                }
            });
            path=Path.Combine(start.WorkingDirectory,"clip"+id+(animated?".gif":".mp4"));
            if(!File.Exists(path)||new FileInfo(path).Length==0)throw new IOException("没有生成有效的成片，请检查所选片段。");
            files.Add(key,path);
            return path;
        }

        //导出时锁定编辑内容，避免后台工作与界面选区不同步。
        void Working(bool active,string label="")
        {
            busy=active;
            playerTools.IsEnabled=screen.IsEnabled=!busy&&line.Total>0;
            actions.IsEnabled=!busy;
            if(busy){Pause();hint.Text=label;return;}
            if(gif!=null)hint.Text="循环预览";
            else if(line.Total!=0)Changed();
            else hint.Text="原始文件";
        }

        //动图直接预览最终文件，返回视频后保留原编辑状态。
        async void GifAction()
        {
            if(busy)return;
            if(gif!=null)
            {
                gif.Dispose();
                gif=null;
                screen.Animation=null;
                screen.InvalidateVisual();
                playerTools.Visibility=Visibility.Visible;
                makeGif.Content=Ui.Label("GIF",12);
                copy.Content=Ui.Label("复制视频",12.5,Brushes.White,true);
                Changed();
                return;
            }
            if(screen.Editing)Crop();
            Working(true,"生成动图中…");
            try
            {
                gifPath=await Render(true);
                gif=new GifLoop(gifPath);
                screen.Animation=gif.View;
                screen.InvalidateVisual();
                var bytes=new FileInfo(gifPath).Length;
                state.Text=$"{gif.View.PixelWidth} × {gif.View.PixelHeight}   ·   {bytes/1048576d:0.##} MB";
                playerTools.Visibility=Visibility.Collapsed;
                makeGif.Content=Ui.Label("返回视频",12);
                copy.Content=Ui.Label("复制 GIF",12.5,Brushes.White,true);
                Ui.Fade(screen);
            }
            catch(Exception error){Problem(error);}
            finally{Working(false);}
        }

        //文件副本只有在用户确认路径后才会落到永久目录。
        async void Deliver(bool persist)
        {
            if(busy||moving)return;
            if(screen.Editing)Crop();
            Pause();
            string destination=null;
            if(persist)
            {
                string suffix=gif==null?"mp4":"gif";
                var dialog=new SaveFileDialog{
                    FileName=$"清帧_{DateTime.Now:yyyyMMdd_HHmmss}.{suffix}", DefaultExt="."+suffix,
                    Filter=gif==null?"MP4 视频|*.mp4":"GIF 动图|*.gif",RestoreDirectory=true,
                    InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
                };
                if(dialog.ShowDialog(this)!=true)return;
                destination=Path.GetFullPath(dialog.FileName);
                if(destination.StartsWith(Path.GetDirectoryName(original)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){
                    MessageBox.Show(this,"请将副本保存在本次录屏临时目录之外。","清帧");return;
                }
            }
            bool ok=false;
            Working(true,persist?"保存中…":"准备文件…");
            try
            {
                string path=gif==null?await Render(false):gifPath;
                if(persist)
                {
                    await Task.Run(()=>File.Copy(path,destination,true));
                    saved=true;
                }
                else
                {
                    var list=new StringCollection{path};
                    Clipboard.SetFileDropList(list);
                }
                ok=true;
            }
            catch(Exception error){Problem(error);}
            finally{Working(false);}
            if(!ok)return;
            if(persist){hint.Text="已保存副本";Ui.Fade(hint);}
            else Collapse(true);
        }

        //报错时保留原片，方便修改范围或重新选择保存位置。
        void Problem(Exception error)
        {
            MessageBox.Show(this,error.Message,"清帧",MessageBoxButton.OK,MessageBoxImage.Warning);
        }

        //浮条仍持有本次临时目录，用户可以拖动、恢复或关闭。
        Border Mini()
        {
            var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,0,0)};
            text.Children.Add(Ui.Label(gif==null?"视频已复制":"GIF 已复制",13,Ui.Ink,true));
            text.Children.Add(Ui.Label(saved?"已保存副本":"发完后关闭清理",11,Ui.Sub));
            var mark=Ui.Box(Ui.Icon("check",Ui.Accent,17),6,16);
            mark.Background=Ui.Mint;
            mark.BorderThickness=new Thickness(0);
            var close=Ui.Button("",Close,"close",false,"关闭并清理临时文件");
            close.Background=Brushes.Transparent;
            var expand=Ui.Button("展开",()=>Collapse(false),"expand");
            var row=Ui.Ends(Ui.Row(mark,text),Ui.Row(expand,close),40);
            DragArea(row);
            return Ui.Box(row,9,14);
        }

        //以窗口右下角为锚点展开或收起，动效完成后停止刷新。
        void Collapse(bool small)
        {
            if(moving)return;
            moving=true;
            compact=small;
            if(small){openHeight=ActualHeight;gif?.Stop();}
            else gif?.Start();
            double w=ActualWidth,h=ActualHeight;
            double nw=small?286:388,nh=small?60:openHeight;
            double x=Left,y=Top;
            var desktop=SystemParameters.WorkArea;
            double left=x+w-nw,top=y+h-nh;
            if(desktop.Contains(new Point(x,y))){left=Math.Max(desktop.Left,left);top=Math.Max(desktop.Top,top);}
            SizeToContent=SizeToContent.Manual;
            Width=nw;Height=nh;
            Left=left;Top=top;
            Content=small?Mini():Panel;
            Action finish=()=>{
                if(!small)SizeToContent=SizeToContent.Height;
                moving=false;
            };
            if(!SystemParameters.ClientAreaAnimation){finish();return;}
            var span=TimeSpan.FromMilliseconds(185);
            Func<double,DoubleAnimation> animate=from=>new DoubleAnimation{From=from,Duration=span,
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
            var height=animate(h);
            height.Completed+=(s,e)=>finish();
            BeginAnimation(LeftProperty,animate(x));
            BeginAnimation(TopProperty,animate(y));
            BeginAnimation(WidthProperty,animate(w));
            BeginAnimation(HeightProperty,height);
            Ui.Fade((UIElement)Content);
        }
    }
}
