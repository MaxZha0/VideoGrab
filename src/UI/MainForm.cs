using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using VideoGrab.Core;

namespace VideoGrab.UI
{
    /// <summary>主窗体：左侧导航 + 右侧页面容器。</summary>
    public sealed class MainForm : Form
    {
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);

        /// <summary>带双缓冲的页面容器，切换页面时减少闪烁。</summary>
        private sealed class BufferedHost : Panel
        {
            public BufferedHost()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                DoubleBuffered = true;
            }
        }

        private readonly AppSettings _settings;
        private readonly Sidebar _sidebar;
        private readonly BufferedHost _host;
        private readonly LinkDownloadPage _linkPage;
        private SettingsPage _settingsPage;
        private UpdatePage _updatePage;
        private HistoryPage _historyPage;
        private BrowserPluginPage _pluginPage;
        private MattingPage _mattingPage;

        /// <summary>命令行 --download 传入的链接，窗口显示后自动提取并下载视频。</summary>
        public string PendingDownloadUrl { get; set; }

        public MainForm()
        {
            _settings = ConfigStore.Load();
            Text = "VideoGrab";
            BackColor = Color.White;
            Font = Theme.F(9f);
            ClientSize = new Size(Theme.S(1560), Theme.S(800));
            MinimumSize = new Size(Theme.S(1180), Theme.S(700));
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            // 窗口/任务栏图标直接取自 exe 内嵌的应用程序图标（VideoGrab.ico）
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _sidebar = new Sidebar { Dock = DockStyle.Left };
            _sidebar.NavClicked += OnNav;

            _host = new BufferedHost { Dock = DockStyle.Fill, BackColor = Theme.PageBg };

            Controls.Add(_host);
            Controls.Add(_sidebar);

            _linkPage = new LinkDownloadPage(_settings) { Dock = DockStyle.Fill };
            _host.Controls.Add(_linkPage);

            FormClosing += delegate
            {
                _linkPage.Shutdown();
                if (_mattingPage != null) _mattingPage.Shutdown();
            };
            Shown += delegate
            {
                if (!string.IsNullOrWhiteSpace(PendingDownloadUrl))
                {
                    string u = PendingDownloadUrl;
                    PendingDownloadUrl = null;
                    HandleExternalRequest(u);
                }
            };
        }

        /// <summary>接收来自浏览器插件（Native Host / 单实例管道）的下载请求。</summary>
        public void HandleExternalRequest(string url)
        {
            if (IsDisposed) return;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Show();
            // 通过短暂置顶把窗口拉到最前，规避 Windows 对后台进程 SetForegroundWindow 的限制
            TopMost = true;
            TopMost = false;
            IntPtr hwnd = Handle;
            ShowWindow(hwnd, 9);
            BringWindowToTop(hwnd);
            Activate();
            SetForegroundWindow(hwnd);
            ShowPage("link");
            if (!string.IsNullOrWhiteSpace(url))
                _linkPage.LoadAndExtract(url, false, true);
        }

        private void OnNav(string key)
        {
            if (key == "link")
            {
                ShowPage("link");
                return;
            }
            if (key == "plugin")
            {
                if (_pluginPage == null)
                {
                    _pluginPage = new BrowserPluginPage { Dock = DockStyle.Fill, Visible = false };
                    _host.Controls.Add(_pluginPage);
                }
                ShowPage("plugin");
                _pluginPage.RefreshStatus();
                return;
            }
            if (key == "matting")
            {
                if (_mattingPage == null)
                {
                    _mattingPage = new MattingPage(_settings) { Dock = DockStyle.Fill, Visible = false };
                    _host.Controls.Add(_mattingPage);
                }
                ShowPage("matting");
                return;
            }
            if (key == "history")
            {
                if (_historyPage == null)
                {
                    _historyPage = new HistoryPage { Dock = DockStyle.Fill, Visible = false };
                    _historyPage.ExtractRequested += delegate(string url)
                    {
                        ShowPage("link");
                        _linkPage.LoadAndExtract(url);
                    };
                    _host.Controls.Add(_historyPage);
                }
                ShowPage("history");
                _historyPage.RefreshHistory();
                return;
            }
            if (key == "update")
            {
                if (_updatePage == null)
                {
                    _updatePage = new UpdatePage(_settings) { Dock = DockStyle.Fill, Visible = false };
                    _host.Controls.Add(_updatePage);
                    ShowPage("update");
                    return;
                }
                ShowPage("update");
                _updatePage.RefreshInfo();
                return;
            }
            if (key == "settings")
            {
                if (_settingsPage == null)
                {
                    _settingsPage = new SettingsPage(_settings) { Dock = DockStyle.Fill, Visible = false };
                    _settingsPage.Saved += delegate { _linkPage.ReloadFromSettings(); };
                    _host.Controls.Add(_settingsPage);
                    ShowPage("settings");
                    return;
                }
                ShowPage("settings");
                _settingsPage.RefreshFromSettings();
                return;
            }
            ShowPage("link");
        }

        private void ShowPage(string key)
        {
            // 批量切换可见性，减少中间的反复布局与重绘，避免点击导航后右侧卡顿/闪烁
            SuspendLayout();
            _host.SuspendLayout();
            try
            {
                _linkPage.Visible = key == "link";
                if (_settingsPage != null) _settingsPage.Visible = key == "settings";
                if (_updatePage != null) _updatePage.Visible = key == "update";
                if (_historyPage != null) _historyPage.Visible = key == "history";
                if (_pluginPage != null) _pluginPage.Visible = key == "plugin";
                if (_mattingPage != null) _mattingPage.Visible = key == "matting";
            }
            finally
            {
                _host.ResumeLayout(true);
                ResumeLayout(true);
            }
            _sidebar.SelectedKey = key;
            _host.Invalidate();
        }
    }
}