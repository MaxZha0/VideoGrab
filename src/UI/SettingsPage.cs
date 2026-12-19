using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoGrab.Core;

namespace VideoGrab.UI
{
    /// <summary>设置页：yt-dlp / ffmpeg 路径、浏览器 Cookie、代理、并发数与自动下载。</summary>
    public sealed class SettingsPage : Control
    {
        private static readonly string[] CookieNames = { "不使用", "Chrome", "Edge", "Firefox", "Brave", "Chromium" };
        private static readonly string[] CookieValues = { "", "chrome", "edge", "firefox", "brave", "chromium" };

        private readonly AppSettings _settings;
        private readonly RoundedPanel _card;
        private readonly Label _lblYt, _lblFf, _lblHintFf, _lblCookie, _lblHintCookie, _lblProxy, _lblHintProxy, _lblConcurrent, _lblStatus;
        private readonly TextBox _txtYtDlp, _txtFfmpeg, _txtProxy;
        private readonly ComboBox _cmbCookies;
        private readonly NumericUpDown _numConcurrent;
        private readonly CheckBox _chkAuto;
        private readonly GhostButton _btnBrowseYt, _btnBrowseFf, _btnSave, _btnOpenCfg;
        private readonly Timer _statusTimer;
        private int _infoGen;
        private int _pendingInfoGen = -1;
        private string _pendingYt;
        private string _pendingFf;
        private string _infoKey;
        private bool _infoLoaded;
        private string _autoYtDlp;
        private string _autoFfmpeg;

        public event Action Saved;

        public SettingsPage(AppSettings settings)
        {
            _settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.PageBg;

            Color labelColor = Color.FromArgb(55, 65, 81);
            Color hintColor = Color.FromArgb(140, 148, 160);
            Font lf = Theme.F(9.5f);

            _card = new RoundedPanel { BackColor = Color.White, Radius = Theme.S(10) };
            Controls.Add(_card);

            _lblYt = MakeLabel("yt-dlp 路径", lf, labelColor);
            _txtYtDlp = MakeTextBox();
            _btnBrowseYt = new GhostButton { Text = "浏览…" };
            _btnBrowseYt.Clicked += delegate { Browse(_txtYtDlp, "yt-dlp.exe", "yt-dlp 可执行文件|yt-dlp.exe|可执行文件|*.exe"); };

            _lblFf = MakeLabel("ffmpeg 路径", lf, labelColor);
            _txtFfmpeg = MakeTextBox();
            _btnBrowseFf = new GhostButton { Text = "浏览…" };
            _btnBrowseFf.Clicked += delegate { Browse(_txtFfmpeg, "ffmpeg.exe", "ffmpeg 可执行文件|ffmpeg.exe|可执行文件|*.exe"); };

            _lblHintFf = MakeLabel("留空时自动使用程序目录 tools\\ 下的文件或系统 PATH 中的 ffmpeg。没有 ffmpeg 时仅能下载单文件清晰度，且音频不转 MP3。", Theme.F(8.5f), hintColor);

            _lblCookie = MakeLabel("浏览器 Cookie", lf, labelColor);
            _cmbCookies = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = Theme.F(9.5f),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Theme.TextPrimary
            };
            _cmbCookies.Items.AddRange(CookieNames);
            _lblHintCookie = MakeLabel("部分平台（如抖音、需要登录的内容）需要读取已登录浏览器的 Cookie 才能解析，读取前请先关闭对应浏览器。", Theme.F(8.5f), hintColor);

            _lblProxy = MakeLabel("代理地址", lf, labelColor);
            _txtProxy = MakeTextBox();
            _lblHintProxy = MakeLabel("例如 http://127.0.0.1:7890 或 socks5://127.0.0.1:1080；留空自动读取系统代理，填 direct 表示强制直连。", Theme.F(8.5f), hintColor);

            _lblConcurrent = MakeLabel("同时下载数", lf, labelColor);
            _numConcurrent = new NumericUpDown
            {
                Minimum = 1, Maximum = 8, Value = 3,
                Font = Theme.F(9.5f),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White
            };

            _chkAuto = new CheckBox
            {
                Text = "提取完成后自动开始下载（自动下载）",
                AutoSize = true,
                Font = Theme.F(9.5f),
                ForeColor = Color.FromArgb(55, 65, 81),
                BackColor = Color.White
            };

            _btnSave = new GhostButton { Text = "保存设置", Accent = true, Bold = true };
            _btnSave.Clicked += delegate { SaveSettings(); };

            _btnOpenCfg = new GhostButton { Text = "打开配置目录" };
            _btnOpenCfg.Clicked += delegate
            {
                try
                {
                    Directory.CreateDirectory(ConfigStore.ConfigDir);
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + ConfigStore.ConfigDir + "\"") { UseShellExecute = true });
                }
                catch { }
            };

            _lblStatus = MakeLabel("", Theme.F(9.5f), Theme.Success);

            _card.Controls.AddRange(new Control[]
            {
                _lblYt, _txtYtDlp, _btnBrowseYt,
                _lblFf, _txtFfmpeg, _btnBrowseFf, _lblHintFf,
                _lblCookie, _cmbCookies, _lblHintCookie,
                _lblProxy, _txtProxy, _lblHintProxy,
                _lblConcurrent, _numConcurrent,
                _chkAuto,
                _btnSave, _btnOpenCfg, _lblStatus
            });

            _statusTimer = new Timer { Interval = 2600 };
            _statusTimer.Tick += delegate { _statusTimer.Stop(); _lblStatus.Text = ""; };

            RefreshFromSettings();
        }

        private static Label MakeLabel(string text, Font font, Color color)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = font,
                ForeColor = color,
                BackColor = Color.White
            };
        }

        private static TextBox MakeTextBox()
        {
            return new TextBox
            {
                Font = Theme.F(9.5f),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                ForeColor = Theme.TextPrimary
            };
        }

        public void RefreshFromSettings()
        {
            _autoYtDlp = null;
            _autoFfmpeg = null;
            _txtYtDlp.Text = _settings.YtDlpPath ?? "";
            _txtFfmpeg.Text = _settings.FfmpegPath ?? "";
            _txtProxy.Text = _settings.Proxy ?? "";
            int ci = Array.IndexOf(CookieValues, _settings.CookiesBrowser ?? "");
            _cmbCookies.SelectedIndex = ci >= 0 ? ci : 0;
            _numConcurrent.Value = Math.Max(1, Math.Min(8, _settings.MaxConcurrent));
            _chkAuto.Checked = _settings.AutoDownload;
            RefreshInfo();
            LayoutControls();
        }

        private void RefreshInfo()
        {
            // 查找 PATH 中的 yt-dlp / ffmpeg 可能较慢，放到后台线程，避免打开设置页或保存设置时界面卡顿
            AppSettings st = _settings;
            string key = (st.YtDlpPath ?? "") + "|" + (st.FfmpegPath ?? "") + "|" + AppDomain.CurrentDomain.BaseDirectory;
            if (_infoLoaded && key == _infoKey) return;
            _infoKey = key;
            _infoLoaded = false;
            int gen = ++_infoGen;
            Task.Run(() =>
            {
                string yt = YtDlp.FindYtDlp(st);
                string ff = YtDlp.FindFfmpeg(st);
                return new[] { yt, ff };
            }).ContinueWith(t => ApplyInfo(gen, t.Result));
        }

        private void ApplyInfo(int gen, string[] found)
        {
            if (IsDisposed) return;
            if (!IsHandleCreated)
            {
                _pendingInfoGen = gen;
                _pendingYt = found != null && found.Length > 0 ? found[0] : null;
                _pendingFf = found != null && found.Length > 1 ? found[1] : null;
                return;
            }
            try { BeginInvoke(new Action<int, string, string>(ApplyInfoOnUi), gen, found != null && found.Length > 0 ? found[0] : null, found != null && found.Length > 1 ? found[1] : null); } catch { }
        }

        private void ApplyInfoOnUi(int gen, string yt, string ff)
        {
            if (IsDisposed || gen != _infoGen) return;
            _infoLoaded = true;
            // 输入框为空时把自动探测到的实际路径填进去作为默认显示；保存时再识别这些是自动值，不写死进配置
            if (string.IsNullOrEmpty(_txtYtDlp.Text) && !string.IsNullOrEmpty(yt))
            {
                _autoYtDlp = yt;
                _txtYtDlp.Text = yt;
            }
            if (string.IsNullOrEmpty(_txtFfmpeg.Text) && !string.IsNullOrEmpty(ff))
            {
                _autoFfmpeg = ff;
                _txtFfmpeg.Text = ff;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_pendingInfoGen >= 0)
            {
                int g = _pendingInfoGen;
                string yt = _pendingYt;
                string ff = _pendingFf;
                _pendingInfoGen = -1;
                _pendingYt = null;
                _pendingFf = null;
                ApplyInfoOnUi(g, yt, ff);
            }
        }

        private void Browse(TextBox target, string fileName, string filter)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 " + fileName;
                dlg.Filter = filter + "|所有文件|*.*";
                try
                {
                    string cur = (target.Text ?? "").Trim().Trim('"');
                    if (File.Exists(cur)) dlg.InitialDirectory = Path.GetDirectoryName(cur);
                }
                catch { }
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    target.Text = dlg.FileName;
                }
            }
        }

        private void SaveSettings()
        {
            string ytText = (_txtYtDlp.Text ?? "").Trim().Trim('"');
            string ffText = (_txtFfmpeg.Text ?? "").Trim().Trim('"');
            // 如果输入框里只是自动探测填入的默认路径，不把它固化进配置，保持下次仍可自动识别
            _settings.YtDlpPath = string.Equals(ytText, _autoYtDlp, StringComparison.OrdinalIgnoreCase) ? "" : ytText;
            _settings.FfmpegPath = string.Equals(ffText, _autoFfmpeg, StringComparison.OrdinalIgnoreCase) ? "" : ffText;
            _settings.Proxy = (_txtProxy.Text ?? "").Trim();
            int ci = _cmbCookies.SelectedIndex;
            _settings.CookiesBrowser = ci >= 0 && ci < CookieValues.Length ? CookieValues[ci] : "";
            _settings.MaxConcurrent = (int)_numConcurrent.Value;
            _settings.AutoDownload = _chkAuto.Checked;
            ConfigStore.Save(_settings);
            RefreshInfo();
            _lblStatus.Text = "已保存 ✓";
            _statusTimer.Stop();
            _statusTimer.Start();
            var h = Saved;
            if (h != null) h();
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
            _card.SetBounds(Theme.S(20), top, W - Theme.S(40), Math.Max(Theme.S(200), H - top - Theme.S(20)));

            int cw = _card.Width;
            int leftX = Theme.S(28);
            int fieldX = Theme.S(180);
            int btnW = Theme.S(84), btnH = Theme.S(30);
            int fieldW = cw - fieldX - Theme.S(28) - btnW - Theme.S(8);
            int fullW = cw - fieldX - Theme.S(28);
            int rowH = Theme.S(72);
            int y = Theme.S(24);

            PlaceLabel(_lblYt, leftX, y, 30);
            _txtYtDlp.SetBounds(fieldX, y + Theme.S(1), fieldW, _txtYtDlp.PreferredHeight);
            _btnBrowseYt.SetBounds(fieldX + fieldW + Theme.S(8), y - Theme.S(1), btnW, btnH);
            y += rowH;

            PlaceLabel(_lblFf, leftX, y, 30);
            _txtFfmpeg.SetBounds(fieldX, y + Theme.S(1), fieldW, _txtFfmpeg.PreferredHeight);
            _btnBrowseFf.SetBounds(fieldX + fieldW + Theme.S(8), y - Theme.S(1), btnW, btnH);
            _lblHintFf.Location = new Point(fieldX, y + Theme.S(32));
            y += rowH + Theme.S(16);

            PlaceLabel(_lblCookie, leftX, y, 30);
            _cmbCookies.SetBounds(fieldX, y, Theme.S(180), Theme.S(28));
            _lblHintCookie.Location = new Point(fieldX, y + Theme.S(34));
            y += rowH + Theme.S(18);

            PlaceLabel(_lblProxy, leftX, y, 30);
            _txtProxy.SetBounds(fieldX, y + Theme.S(1), fullW, _txtProxy.PreferredHeight);
            _lblHintProxy.Location = new Point(fieldX, y + Theme.S(32));
            y += rowH + Theme.S(16);

            PlaceLabel(_lblConcurrent, leftX, y, 30);
            _numConcurrent.SetBounds(fieldX, y, Theme.S(80), Theme.S(28));
            y += rowH - Theme.S(6);

            _chkAuto.Location = new Point(fieldX, y);
            y += Theme.S(52);

            _btnSave.SetBounds(fieldX, y, Theme.S(118), Theme.S(38));
            _btnOpenCfg.SetBounds(fieldX + Theme.S(130), y, Theme.S(130), Theme.S(38));
            _lblStatus.Location = new Point(fieldX + Theme.S(274), y + Theme.S(9));
        }

        private static void PlaceLabel(Label lbl, int x, int rowY, int rowH)
        {
            lbl.Location = new Point(x, rowY + Math.Max(0, (rowH - lbl.PreferredHeight) / 2));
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
            Theme.Text(g, "设置", Theme.F(14f, true), new Rectangle(Theme.S(20), 0, W - Theme.S(40), Theme.S(64)),
                Color.FromArgb(17, 24, 39), Color.White, Theme.LeftVC);
        }
    }
}