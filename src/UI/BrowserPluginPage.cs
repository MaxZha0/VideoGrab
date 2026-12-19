using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using VideoGrab.Core;

namespace VideoGrab.UI
{
    /// <summary>浏览器插件页：Chrome 扩展安装说明与本地通信组件一键注册。</summary>
    public sealed class BrowserPluginPage : Control
    {
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private readonly RoundedPanel _card;
        private readonly Label _lblTitle, _lblDesc, _lblSteps, _lblSupport, _lblStatus, _lblHint;
        private readonly GhostButton _btnOpenChrome, _btnOpenDir, _btnInstall;
        private readonly Timer _statusTimer;

        public BrowserPluginPage()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.PageBg;

            _card = new RoundedPanel { BackColor = Color.White, Radius = Theme.S(10) };
            Controls.Add(_card);

            _lblTitle = MakeLabel("Chrome / Edge 扩展（Manifest V3）", Theme.F(12f, true), Theme.TextPrimary);
            _lblDesc = MakeLabel("在支持的视频页面右下角显示蓝色下载按钮，点击后由本地 VideoGrab 自动提取并下载最佳画质的视频。", Theme.F(9.5f), Theme.TextSecondary);
            _lblSteps = MakeLabel(
                "安装步骤：\r\n" +
                "1. 点击「打开 Chrome 扩展页」，扩展目录路径会自动复制到剪贴板。\r\n" +
                "2. 在扩展页右上角开启「开发者模式」。\r\n" +
                "3. 点击「加载已解压的扩展程序」，在弹出的窗口中粘贴路径并回车，选择该文件夹。\r\n" +
                "4. 点击「安装本地通信组件」，完成后刷新视频页面，右下角会出现下载按钮。",
                Theme.F(9.5f), Color.FromArgb(55, 65, 81));
            _lblSupport = MakeLabel("已适配：B站、小红书、抖音、微博、央视网、新华网、虎牙、今日头条、Twitter（X）、Pornhub；其他页面检测到常规视频时也会显示按钮。",
                Theme.F(8.8f), Color.FromArgb(140, 148, 160));
            _lblStatus = MakeLabel("", Theme.F(9.5f), Theme.TextSecondary);
            _lblHint = MakeLabel("扩展通过 Chrome Native Messaging 调用本程序，不需要常驻后台服务。", Theme.F(8.8f), Color.FromArgb(140, 148, 160));

            _btnOpenChrome = new GhostButton { Text = "打开 Chrome 扩展页", Accent = true, Bold = true };
            _btnOpenChrome.Clicked += delegate { OpenChromeExtensions(); };
            _btnOpenDir = new GhostButton { Text = "打开扩展目录" };
            _btnOpenDir.Clicked += delegate { OpenExtensionDir(); };
            _btnInstall = new GhostButton { Text = "安装本地通信组件" };
            _btnInstall.Clicked += delegate { InstallHost(); };

            _card.Controls.AddRange(new Control[]
            {
                _lblTitle, _lblDesc, _lblSteps, _lblSupport,
                _btnOpenChrome, _btnOpenDir, _btnInstall, _lblStatus, _lblHint
            });

            _statusTimer = new Timer { Interval = 4200 };
            _statusTimer.Tick += delegate { _statusTimer.Stop(); RefreshStatus(); };

            RefreshStatus();
        }

        private static Label MakeLabel(string text, Font font, Color color)
        {
            return new Label
            {
                Text = text,
                AutoSize = false,
                Font = font,
                ForeColor = color,
                BackColor = Color.White,
                UseMnemonic = false
            };
        }

        public void RefreshStatus()
        {
            bool installed = BrowserPluginInstaller.IsInstalled();
            _lblStatus.Text = installed ? "本地通信组件状态：已安装 ✓" : "本地通信组件状态：未安装";
            _lblStatus.ForeColor = installed ? Theme.Success : Color.FromArgb(180, 83, 9);
            LayoutControls();
        }

        private void InstallHost()
        {
            string msg;
            bool ok = BrowserPluginInstaller.Install(out msg);
            _statusTimer.Stop();
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = ok ? Theme.Success : Theme.Danger;
            _statusTimer.Start();
        }

        private void OpenChromeExtensions()
        {
            string dir = BrowserPluginInstaller.ExtensionDir();
            try
            {
                string browser = FindChromeExe();
                if (string.IsNullOrEmpty(browser))
                {
                    try { Clipboard.SetText(dir); } catch { }
                    _statusTimer.Stop();
                    _lblStatus.Text = "未找到 Chrome，请手动打开 chrome://extensions（路径已复制）";
                    _lblStatus.ForeColor = Color.FromArgb(180, 83, 9);
                    _statusTimer.Start();
                    return;
                }
                bool isEdge = browser.IndexOf("msedge.exe", StringComparison.OrdinalIgnoreCase) >= 0;
                string page = isEdge ? "edge://extensions/" : "chrome://extensions/";

                // Chrome 已运行时从命令行传入 chrome:// 链接只会打开空白页，这里改为唤起浏览器后用地址栏跳转
                bool ok = NavigateBrowserTo(browser, page);
                try { Clipboard.SetText(dir); } catch { }
                _statusTimer.Stop();
                if (ok)
                {
                    _lblStatus.Text = isEdge
                        ? "已打开 Edge 扩展页，扩展路径已复制；开启开发者模式后加载已解压的扩展程序"
                        : "已打开 Chrome 扩展页，扩展路径已复制；开启开发者模式后加载已解压的扩展程序";
                    _lblStatus.ForeColor = Theme.Success;
                }
                else
                {
                    _lblStatus.Text = "未能自动打开扩展页，请手动在地址栏输入 " + page + "（扩展路径已复制）";
                    _lblStatus.ForeColor = Color.FromArgb(180, 83, 9);
                }
                _statusTimer.Start();
            }
            catch (Exception ex)
            {
                try { Clipboard.SetText(dir); } catch { }
                _statusTimer.Stop();
                _lblStatus.Text = "无法打开浏览器扩展页：" + ex.Message + "（扩展路径已复制）";
                _lblStatus.ForeColor = Theme.Danger;
                _statusTimer.Start();
            }
        }

        private static bool NavigateBrowserTo(string browser, string page)
        {
            try
            {
                string procName = Path.GetFileNameWithoutExtension(browser);
                Process proc = FindBrowserWindow(procName);
                if (proc == null)
                {
                    Process.Start(new ProcessStartInfo(browser, "--new-window about:blank") { UseShellExecute = true });
                    for (int i = 0; i < 50 && proc == null; i++)
                    {
                        System.Threading.Thread.Sleep(150);
                        proc = FindBrowserWindow(procName);
                    }
                }
                if (proc == null) return false;

                IntPtr hwnd = proc.MainWindowHandle;
                ShowWindow(hwnd, 9);
                SetForegroundWindow(hwnd);
                System.Threading.Thread.Sleep(350);

                bool pasted = false;
                try
                {
                    Clipboard.SetText(page);
                    SendKeys.SendWait("^l");
                    System.Threading.Thread.Sleep(180);
                    SendKeys.SendWait("^v");
                    System.Threading.Thread.Sleep(180);
                    SendKeys.SendWait("{ENTER}");
                    pasted = true;
                }
                catch
                {
                    try
                    {
                        SendKeys.SendWait("^l");
                        System.Threading.Thread.Sleep(180);
                        SendKeys.SendWait(page + "{ENTER}");
                        pasted = true;
                    }
                    catch { }
                }
                System.Threading.Thread.Sleep(1200);
                return pasted;
            }
            catch
            {
                return false;
            }
        }

        private static Process FindBrowserWindow(string procName)
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName(procName))
                {
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero) return p;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        private static string FindChromeExe()
        {
            string[] regKeys =
            {
                @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe"
            };
            foreach (string key in regKeys)
            {
                try
                {
                    object v = Microsoft.Win32.Registry.GetValue(key, "", null);
                    string p = v as string;
                    if (!string.IsNullOrEmpty(p)) p = p.Trim().Trim('"');
                    if (!string.IsNullOrEmpty(p) && System.IO.File.Exists(p)) return p;
                }
                catch { }
            }
            string[] cands =
            {
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe"),
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe"),
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Google\Chrome\Application\chrome.exe"),
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Edge\Application\msedge.exe"),
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe")
            };
            foreach (string c in cands)
            {
                try { if (System.IO.File.Exists(c)) return c; } catch { }
            }
            return null;
        }

        private void OpenExtensionDir()
        {
            try
            {
                string dir = BrowserPluginInstaller.ExtensionDir();
                if (!System.IO.Directory.Exists(dir))
                {
                    _lblStatus.Text = "未找到扩展目录：" + dir;
                    _lblStatus.ForeColor = Theme.Danger;
                    return;
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
                try { Clipboard.SetText(dir); } catch { }
                _statusTimer.Stop();
                _lblStatus.Text = "已打开扩展目录（路径已复制到剪贴板）";
                _lblStatus.ForeColor = Theme.Success;
                _statusTimer.Start();
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "无法打开目录：" + ex.Message;
                _lblStatus.ForeColor = Theme.Danger;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutControls();
        }

        private void LayoutControls()
        {
            int W = Width, H = Height;
            if (W <= 0 || H <= 0) return;
            int top = Theme.S(84);
            _card.SetBounds(Theme.S(20), top, Math.Max(Theme.S(400), W - Theme.S(40)), Math.Max(Theme.S(320), H - top - Theme.S(20)));
            int cw = _card.Width;
            int x = Theme.S(28);
            int w = Math.Max(Theme.S(200), cw - Theme.S(56));
            int y = Theme.S(24);

            _lblTitle.SetBounds(x, y, w, Theme.S(26));
            y += Theme.S(34);
            _lblDesc.SetBounds(x, y, w, Theme.S(24));
            y += Theme.S(40);
            _lblSteps.SetBounds(x, y, w, Theme.S(128));
            y += Theme.S(140);
            _lblSupport.SetBounds(x, y, w, Theme.S(24));
            y += Theme.S(44);

            _btnOpenChrome.SetBounds(x, y, Theme.S(168), Theme.S(38));
            _btnOpenDir.SetBounds(x + Theme.S(180), y, Theme.S(132), Theme.S(38));
            _btnInstall.SetBounds(x + Theme.S(324), y, Theme.S(168), Theme.S(38));
            y += Theme.S(54);
            _lblStatus.SetBounds(x, y, w, Theme.S(24));
            y += Theme.S(30);
            _lblHint.SetBounds(x, y, w, Theme.S(22));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.PageBg);
            int W = Width;
            using (var b = new SolidBrush(Color.White))
                g.FillRectangle(b, 0, 0, W, Theme.S(64));
            using (var pen = new Pen(Color.FromArgb(237, 239, 243)))
                g.DrawLine(pen, 0, Theme.S(64), W, Theme.S(64));
            Theme.Text(g, "浏览器插件", Theme.F(14f, true), new Rectangle(Theme.S(20), 0, W - Theme.S(40), Theme.S(64)),
                Color.FromArgb(17, 24, 39), Color.White, Theme.LeftVC);
        }
    }
}