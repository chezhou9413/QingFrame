using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QingFrame
{
    //托盘设置集中管理录制、截图与全局快捷键。
    sealed class Settings : PanelWindow
    {
        readonly int[] values;
        readonly Button[] keys=new Button[3];
        readonly Button[] quality=new Button[2];
        readonly TextBlock note=Ui.Label("点击快捷键后按下新的组合键",12,Ui.Sub);
        int waiting=-1;

        //读取当前偏好，确认前不写入注册表。
        public Settings(int[] options) : base("设置",388)
        {
            values=options;
            Panel.Padding=new Thickness(16,10,16,16);
            Header("清帧","video",Ui.Label("设置",12,Ui.Sub));
            Section("录制画质");
            var profiles=new Grid();
            profiles.ColumnDefinitions.Add(new ColumnDefinition());
            profiles.ColumnDefinitions.Add(new ColumnDefinition());
            for(int i=0;i<2;i++)
            {
                int n=i;
                var b=Ui.Button(i==0?"日常分享   30 FPS":"专业录制   60 FPS",()=>{values[0]=n; Profiles();});
                b.Height=40;
                b.Margin=i==0?new Thickness(0,0,4,0):new Thickness(4,0,0,0);
                quality[i]=b;
                Grid.SetColumn(b,i);
                profiles.Children.Add(b);
            }
            Profiles();
            Body.Children.Add(profiles);
            Section("声音与启动");
            Toggle(1,"录制系统声音","sound");
            Toggle(2,"混入麦克风","mic");
            Toggle(3,"登录 Windows 时自动启动","gear");
            var translate=Ui.Button("配置",()=>{waiting=-1;UpdateKeys();new TranslationSettings(this).ShowDialog();},"translate");
            Body.Children.Add(Ui.Ends(Ui.Label("截图识别与翻译"),translate,42));
            Section("全局快捷键");
            for(int i=0;i<3;i++)
            {
                int index=i;
                keys[i]=Ui.Button("",()=>{waiting=index; UpdateKeys();});
                keys[i].Width=148;
                Body.Children.Add(Ui.Ends(Ui.Label(new[]{"选区录屏","全屏录屏","区域截图"}[i]),keys[i],41));
            }
            UpdateKeys();
            note.Margin=new Thickness(0,6,0,15);
            Body.Children.Add(note);
            var reset=Ui.Button("恢复默认键位",Defaults,"reset");
            var confirm=Ui.Button("保存设置",Save,"check",true);
            Body.Children.Add(Ui.Ends(reset,confirm,36));
            PreviewKeyDown+=ReadKeys;
        }

        //分组标题。
        void Section(string title)
        {
            var text=Ui.Label(title,12,Ui.Sub,true);
            text.Margin=new Thickness(0,12,0,7);
            Body.Children.Add(text);
        }

        //突出已选择的录制档位。
        void Profiles()
        {
            for(int i=0;i<2;i++)
            {
                quality[i].Background=values[0]==i?Ui.Mint:Ui.Fill;
                quality[i].BorderBrush=values[0]==i?Ui.Accent:Brushes.Transparent;
            }
        }

        //开关状态写入当前窗口的暂存设置。
        void Toggle(int i,string label,string glyph)
        {
            var icon=Ui.Icon(glyph,Ui.Sub);
            icon.Margin=new Thickness(0,0,8,0);
            Button b=null;
            Action refresh=()=>{
                bool on=values[i]==1;
                b.Background=on?Ui.Mint:Ui.Fill;
                b.Content=Ui.Label(on?"已开启":"已关闭",12,on?Ui.Accent:Ui.Sub,true);
            };
            b=Ui.Button("",()=>{values[i]^=1;refresh();});
            b.Width=75;
            b.Height=29;
            refresh();
            Body.Children.Add(Ui.Ends(Ui.Row(icon,Ui.Label(label)),b,37));
        }

        //显示当前键位或等待输入状态。
        void UpdateKeys()
        {
            for(int i=0;i<3;i++)
            {
                int code=values[i+4], k=code&255;
                string key=k>=112 ? "F"+(k-111) : ((char)k).ToString();
                string name=((code&512)!=0?"Ctrl+":"")+((code&256)!=0?"Alt+":"")+((code&1024)!=0?"Shift+":"")+key;
                keys[i].Content=Ui.Label(i==waiting?"请按组合键…":name,12,Ui.Accent,true);
                keys[i].Background=i==waiting?Ui.Mint:Ui.Fill;
            }
        }

        //组合键必须包含修饰键且不能在本程序内重复。
        void ReadKeys(object sender,KeyEventArgs e)
        {
            if(e.Key==Key.Escape)
            {
                if(waiting<0) Close(); else { waiting=-1; UpdateKeys(); }
                e.Handled=true;
                return;
            }
            if(waiting<0) return;
            e.Handled=true;
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            int k=KeyInterop.VirtualKeyFromKey(key),mods=(int)Keyboard.Modifiers;
            if(k>=160&&k<=165) return;
            if(mods==0||mods>7||k==123||!(k>=48&&k<=57||k>=65&&k<=90||k>=112&&k<=135))
            { note.Text="请使用 Ctrl、Alt 或 Shift 加字母、数字或功能键，避开 F12";return; }
            int code=(mods<<8)|k;
            for(int i=0;i<3;i++) if(waiting!=i&&values[i+4]==code)
            {note.Text="该组合键已用于其他操作";return;}
            values[waiting+4]=code;
            waiting=-1;
            note.Text="保存后生效，录制中再次按相同组合键即可停止";
            UpdateKeys();
        }

        //恢复默认组合键。
        void Defaults()
        {
            values[4]=0x352;values[5]=0x346;values[6]=0x353;
            waiting=-1;
            UpdateKeys();
        }

        //让常驻进程统一保存设置并重新注册快捷键。
        void Save()
        {
            Program.Reply(string.Join(" ",values.Select(i=>i.ToString())));
            Close();
        }
    }
}
