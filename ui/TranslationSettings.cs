using System;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Windows.Media.Ocr;

namespace QingFrame
{
    //配置识别语言和兼容 Chat Completions 的服务。
    sealed class TranslationSettings : PanelWindow
    {
        readonly TextBox address=Field(),model=Field();
        readonly PasswordBox secret=new PasswordBox{Height=33,Padding=new Thickness(8,5,8,4),BorderBrush=Ui.Line};
        readonly ComboBox source=new ComboBox{Height=33,DisplayMemberPath="DisplayName",SelectedValuePath="LanguageTag"};
        readonly ComboBox target=new ComboBox{Height=33,IsEditable=true,MaxDropDownHeight=180};
        readonly CheckBox automatic=new CheckBox{Content="选区完成后自动翻译",Foreground=Ui.Ink};
        readonly TextBlock note=Ui.Label("",12,Ui.Sub);
        public TranslationConfig Config {get;private set;}

        //只在用户打开此页面时枚举已安装的 OCR 语言。
        public TranslationSettings(Window owner):base("文字识别与翻译",414)
        {
            Owner=owner;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Panel.Padding=new Thickness(16,10,16,16);
            Header("文字识别与翻译","translate",Ui.Label("截图",12,Ui.Sub));
            source.ItemsSource=new[]{new {DisplayName="中英文 · 本地模型",LanguageTag=""}}
                .Concat(OcrEngine.AvailableRecognizerLanguages.Where(x=>!ScreenText.Bilingual(x.LanguageTag))
                    .Select(x=>new {x.DisplayName,x.LanguageTag})).ToArray();
            string current=TranslationConfig.Language;
            source.SelectedValue=ScreenText.Bilingual(current)?"":current;
            target.ItemsSource=new[]{"简体中文","繁體中文","English","日本語","한국어","Français","Deutsch","Español"};
            var pair=new Grid();
            pair.ColumnDefinitions.Add(new ColumnDefinition());
            pair.ColumnDefinitions.Add(new ColumnDefinition());
            var left=Group("本机识别语言",source);
            var right=Group("译成",target);
            left.Margin=new Thickness(0,0,5,0);
            right.Margin=new Thickness(5,0,0,0);
            Grid.SetColumn(right,1);
            pair.Children.Add(left);
            pair.Children.Add(right);
            Body.Children.Add(pair);
            Body.Children.Add(Group("API 地址  ·  Chat Completions",address));
            Body.Children.Add(Group("模型名称",model));
            Body.Children.Add(Group("API 密钥  ·  当前 Windows 用户加密保存",secret));
            automatic.Margin=new Thickness(0,16,0,6);
            Body.Children.Add(automatic);
            var privacy=Ui.Label("提取文字只在本机处理。翻译会把选区文字发给上方服务，可能产生费用。自动翻译默认关闭。",12,Ui.Sub);
            privacy.TextWrapping=TextWrapping.Wrap;
            privacy.TextTrimming=TextTrimming.None;
            privacy.LineHeight=19;
            Body.Children.Add(privacy);
            note.TextWrapping=TextWrapping.Wrap;
            note.Margin=new Thickness(0,8,0,10);
            Body.Children.Add(note);
            var clear=Ui.Button("仅本地识别",LocalOnly,null,false,"删除翻译配置，保留本机识别语言");
            var save=Ui.Button("保存配置",Save,"check",true);
            Body.Children.Add(Ui.Ends(clear,save,36));
            var data=new TranslationConfig();
            try{data=TranslationConfig.Load()??data;}
            catch(CryptographicException){Warn("无法解密旧配置，请重新填写密钥。");}
            address.Text=data.Address;
            model.Text=data.Model;
            target.Text=data.Target;
            secret.Password=data.Key;
            automatic.IsChecked=TranslationConfig.AutoEnabled;
            address.TextChanged+=(s,e)=>{
                if(secret.SecurePassword.Length==0)return;
                secret.Clear();
                Warn("地址已更改，请重新填写对应的密钥。");
            };
            if(source.SelectedIndex<0)Warn("所选语言包已不可用，请重新选择识别语言。");
            PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
        }

        //接口输入框保持单行。
        static TextBox Field()=>new TextBox{Height=33,Padding=new Thickness(8,0,8,0),
            VerticalContentAlignment=VerticalAlignment.Center,BorderBrush=Ui.Line};

        //将小标题与输入框组合成一组。
        static StackPanel Group(string label,Control field)
        {
            var group=new StackPanel{Margin=new Thickness(0,8,0,0)};
            var text=Ui.Label(label,12,Ui.Sub,true);
            text.Margin=new Thickness(0,0,0,5);
            group.Children.Add(text);
            group.Children.Add(field);
            return group;
        }

        //校验错误保留当前输入。
        void Warn(string message){note.Foreground=Ui.Red;note.Text=message;}

        //保存前检查接口，页面本身不发起网络请求。
        void Save()
        {
            if(source.SelectedIndex<0){Warn("请安装并选择识别语言。");return;}
            var data=new TranslationConfig{Address=address.Text.Trim(),Model=model.Text.Trim(),
                Key=secret.Password.Trim(),Target=target.Text.Trim()};
            try
            {
                data.Save((string)source.SelectedValue,automatic.IsChecked==true);
                Config=data;
                DialogResult=true;
            }
            catch(Exception e){Warn(e.Message);}
        }

        //用户确认后清除翻译凭据，之后只使用离线识别。
        void LocalOnly()
        {
            if(MessageBox.Show(this,"移除翻译接口和密钥，只保留本机文字识别？","清帧",
                MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            TranslationConfig.Clear((string)source.SelectedValue??"");
            DialogResult=true;
        }
    }
}
