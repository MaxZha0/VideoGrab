using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using VideoGrab.Core;
using VideoGrab.UI;

namespace VideoGrab
{
    internal static class Program
    {
        private const string MutexName = "Local\\VideoGrab_SingleInstance";
        private const string PipeName = "VideoGrab_IPC";
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int dwProcessId);

        [STAThread]
        private static void Main(string[] args)
        {
            // Chrome / Edge 启动 Native Messaging 宿主时会把扩展来源作为第一个参数传入
            if (args != null && args.Length > 0 &&
                args[0].StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase))
            {
                NativeHost.Run();
                return;
            }

            string downloadUrl = null;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--download", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        downloadUrl = args[i + 1];
                        break;
                    }
                }
            }

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    SendToExisting(downloadUrl);
                    return;
                }

                Theme.InitScale();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    MessageBox.Show("发生未处理的错误：\r\n" + e.Exception.Message, "VideoGrab", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                var form = new MainForm();
                if (!string.IsNullOrWhiteSpace(downloadUrl)) form.PendingDownloadUrl = downloadUrl;
                StartPipeServer(form);
                Application.Run(form);
            }
        }

        private static void SendToExisting(string url)
        {
            try { AllowSetForegroundWindow(-1); } catch { }
            string msg = string.IsNullOrWhiteSpace(url)
                ? "show"
                : "download|" + url.Replace("\r", "").Replace("\n", "");
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                    {
                        client.Connect(600);
                        using (var sw = new StreamWriter(client, new UTF8Encoding(false)))
                        {
                            sw.WriteLine(msg);
                            sw.Flush();
                        }
                        return;
                    }
                }
                catch
                {
                    Thread.Sleep(150);
                }
            }
        }

        private static void StartPipeServer(MainForm form)
        {
            var t = new Thread(delegate()
            {
                while (!form.IsDisposed)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1))
                        {
                            server.WaitForConnection();
                            string line;
                            using (var sr = new StreamReader(server, Encoding.UTF8)) line = sr.ReadLine();
                            if (string.IsNullOrEmpty(line)) continue;
                            string url = line.StartsWith("download|", StringComparison.Ordinal)
                                ? line.Substring("download|".Length)
                                : "";
                            if (!form.IsDisposed)
                            {
                                try { form.BeginInvoke(new Action<string>(form.HandleExternalRequest), url); } catch { }
                            }
                        }
                    }
                    catch
                    {
                        Thread.Sleep(150);
                    }
                }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}