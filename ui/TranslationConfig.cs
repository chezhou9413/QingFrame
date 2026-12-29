using Microsoft.Win32;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace QingFrame
{
    //接口信息与密钥只在手动配置或使用翻译时解密。
    sealed class TranslationConfig
    {
        const string Path=@"Software\QingFrame";
        public string Address="https://api.deepseek.com",Model="deepseek-flash",Key="",Target="简体中文";

        //普通截图只读取开关，不加载识别引擎或访问网络。
        public static bool AutoEnabled =>
            Registry.GetValue(@"HKEY_CURRENT_USER\"+Path,"AutoTranslate",0) is int value && value==1;

        //本机提取文字无需密钥，独立读取识别语言。
        public static string Language =>
            Registry.GetValue(@"HKEY_CURRENT_USER\"+Path,"OcrLanguage","") as string ?? "";

        //按当前用户读取配置。
        public static TranslationConfig Load()
        {
            using(var key=Registry.CurrentUser.OpenSubKey(Path))
            {
                var encrypted=key?.GetValue("Translation") as byte[];
                if(encrypted==null)return null;
                var bytes=ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser);
                try{return new JavaScriptSerializer().Deserialize<TranslationConfig>(Encoding.UTF8.GetString(bytes));}
                finally{Array.Clear(bytes,0,bytes.Length);}
            }
        }

        //地址和密钥作为同一份数据受 Windows 当前用户保护。
        public void Save(string language,bool auto)
        {
            Endpoint();
            var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
            try
            {
                var encrypted=ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);
                using(var key=Registry.CurrentUser.CreateSubKey(Path))
                {
                    key.SetValue("Translation",encrypted,RegistryValueKind.Binary);
                    key.SetValue("OcrLanguage",language);
                    key.SetValue("AutoTranslate",auto?1:0,RegistryValueKind.DWord);
                }
            }
            finally{Array.Clear(bytes,0,bytes.Length);}
        }

        //清除接口设置后仍能离线提取文字。
        public static void Clear(string language)
        {
            using(var key=Registry.CurrentUser.CreateSubKey(Path))
            {
                key.DeleteValue("AutoTranslate",false);
                key.DeleteValue("Translation",false);
                key.SetValue("OcrLanguage",language);
            }
        }

        //允许填写基础路径或完整对话地址。明文 HTTP 只用于本机。
        public Uri Endpoint()
        {
            if(!Uri.TryCreate(Address,UriKind.Absolute,out var uri)||
                !(uri.Scheme==Uri.UriSchemeHttps || uri.Scheme==Uri.UriSchemeHttp && uri.IsLoopback)||
                uri.UserInfo.Length!=0||uri.Query.Length!=0||uri.Fragment.Length!=0)
                throw new ArgumentException("请填写 HTTPS 接口地址，密钥另填。本机接口可以使用 HTTP。");
            if(string.IsNullOrWhiteSpace(Key)&&!uri.IsLoopback)
                throw new ArgumentException("请填写 API 密钥。");
            if(Key.Any(c=>c<33||c>126))throw new ArgumentException("请仅粘贴密钥本身，不要带空格。");
            if(string.IsNullOrWhiteSpace(Model))throw new ArgumentException("请填写模型名称。");
            if(string.IsNullOrWhiteSpace(Target))throw new ArgumentException("请填写翻译目标语言。");
            var path=uri.AbsoluteUri.TrimEnd('/');
            if(!path.EndsWith("/chat/completions",StringComparison.OrdinalIgnoreCase))
                path+="/chat/completions";
            return new Uri(path);
        }
    }
}
