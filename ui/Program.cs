using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace QingFrame
{
    //按操作打开一个窗口，退出时归还图形和媒体资源。
    static class Program
    {
        //界面只在主程序请求时启动。
        [STAThread]
        static int Main(string[] args)
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += Failure;
            try
            {
                Window window;
                if (args[0] == "preview")
                    window = new Preview(int.Parse(args[1]));
                else
                {
                    var options = args.Skip(2).Select(int.Parse).ToArray();
                    var screen = new IntPtr(long.Parse(args[1]));
                    switch (args[0])
                    {
                        case "select": window = new Picker(screen, options, false); break;
                        case "shot": window = new Picker(screen, options, true); break;
                        case "settings": window = new Settings(options); break;
                        default: throw new ArgumentException("请从清帧托盘打开此窗口。");
                    }
                }
                return app.Run(window);
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "清帧", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 0;
            }
        }

        //界面异常必须明确反馈给用户。
        static void Failure(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            MessageBox.Show(e.Exception.Message, "清帧", MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
        }

        //通过父进程重定向的管道返回选区或设置。
        public static void Reply(string value)
        {
            var bytes = Encoding.ASCII.GetBytes(value);
            var stream = Console.OpenStandardOutput();
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }
    }
}
