using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoGrab.Core;

namespace VideoGrab.UI
{
    /// <summary>视频抠像页：选择/拖入视频，自动抠出主体并导出带 Alpha 的 ProRes 4444 MOV。</summary>
    public sealed class MattingPage : Control
    {
        private sealed class DropZone : Control
        {
            private bool _hover;
            private string _fileName = "";
            private string _subText = "支持 MP4 / MOV / MKV / AVI / FLV / WebM 等常见格式，可点击下方按钮选择";

            public DropZone()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = Color.White;
            }

            public bool Hover
            {
                get { return _hover; }
                set { if (_hover != value) { _hover = value; Invalidate(); } }
            }

            public bool HasFile { get { return _fileName.Length > 0; } }

            public void SetFile(string name)
            {
                _fileName = name ?? "";
                _subText = string.IsNullOrEmpty(_fileName)
                    ? "支持 MP4 / MOV / MKV / AVI / FLV / WebM 等常见格式，可点击下方按钮选择"
                    : "已选择视频，点击「开始抠像」导出透明背景 MOV";
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color bg = _hover ? Color.FromArgb(244, 248, 255) : Color.FromArgb(250, 251, 253);
                using (var b = new SolidBrush(bg)) g.FillRectangle(b, ClientRectangle);

                RectangleF border = new RectangleF(1.5f, 1.5f, Width - 3f, Height - 3f);
                using (var path = Theme.Round(border, Theme.SF(10)))
                using (var pen = new Pen(_hover ? Theme.Primary : Color.FromArgb(203, 213, 225), Theme.SF(1.5f)))
                {
                    pen.DashStyle = DashStyle.Dash;
                    pen.DashPattern = new[] { 6f, 5f };
                    g.DrawPath(pen, path);
                }

                int cx = Width / 2;
                int cy = Height / 2;
                int iconBox = Theme.S(52);
                RectangleF iconRect = new RectangleF(cx - iconBox / 2f, cy - Theme.S(62), iconBox, iconBox);
                Theme.FillRound(g, iconRect, Theme.SF(14), Theme.PrimarySoft);
                Icons.Draw(g, IconKind.Video,
                    new RectangleF(iconRect.X + Theme.SF(15), iconRect.Y + Theme.SF(15), iconBox - Theme.SF(30), iconBox - Theme.SF(30)),
                    Theme.Primary, Theme.SF(1.8f));

                int textW = Math.Max(Theme.S(200), Width - Theme.S(40));
                if (HasFile)
                {
                    Theme.Text(g, _fileName, Theme.F(11.5f, true),
                        new Rectangle(cx - textW / 2, cy - Theme.S(2), textW, Theme.S(26)),
                        Theme.TextPrimary, bg, Theme.CenterVC);
                    Theme.Text(g, _subText, Theme.F(9.2f),
                        new Rectangle(cx - textW / 2, cy + Theme.S(24), textW, Theme.S(22)),
                        Theme.TextSecondary, bg, Theme.CenterVC);
                }
                else
                {
                    Theme.Text(g, "拖入视频文件到这里", Theme.F(11.5f, true),
                        new Rectangle(cx - textW / 2, cy - Theme.S(2), textW, Theme.S(26)),
                        Theme.TextPrimary, bg, Theme.CenterVC);
                    Theme.Text(g, _subText, Theme.F(9.2f),
                        new Rectangle(cx - textW / 2, cy + Theme.S(24), textW, Theme.S(22)),
                        Theme.TextMuted, bg, Theme.CenterVC);
                }
            }
        }

        private sealed class ProgressBar : Control
        {
            private int _percent;
            public int Percent
            {
                get { return _percent; }
                set
                {
                    int p = Math.Max(0, Math.Min(100, value));
                    if (_percent != p) { _percent = p; Invalidate(); }
                }
            }

            public ProgressBar()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = Color.White;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.White);
                RectangleF track = new RectangleF(0, Height / 2f - Theme.SF(4), Width, Theme.SF(8));
                Theme.FillRound(g, track, Theme.SF(4), Color.FromArgb(232, 236, 242));
                if (_percent > 0)
                {
                    float pw = Math.Max(Theme.SF(8), Width * _percent / 100f);
                    Theme.FillRound(g, new RectangleF(0, track.Y, pw, track.Height), Theme.SF(4), Theme.Primary);
                }
            }
        }

        private readonly AppSettings _settings;
        private readonly RoundedPanel _card;
        private readonly Label _lblTitle, _lblDesc, _lblStatus, _lblOutput;
        private readonly DropZone _drop;
        private readonly ProgressBar _bar;
        private readonly GhostButton _btnChoose, _btnStart, _btnCancel, _btnOpenDir, _btnOpenFile;

        private string _inputPath;
        private string _lastOutput;
        private CancellationTokenSource _cts;
        private bool _running;

        public MattingPage(AppSettings settings)
        {
            _settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.PageBg;
            AllowDrop = true;

            _card = new RoundedPanel { BackColor = Color.White, Radius = Theme.S(10) };
            Controls.Add(_card);

            _lblTitle = MakeLabel("视频主体抠像", Theme.F(12f, true), Theme.TextPrimary);
            _lblDesc = MakeLabel("选择或拖入一个视频，自动抠出主体并导出带透明背景的 ProRes 4444 MOV（含 Alpha 通道），可直接拖入 Premiere 放在原画面上一层使用。",
                Theme.F(9.5f), Theme.TextSecondary);

            _drop = new DropZone { AllowDrop = true };
            _drop.DragEnter += OnDragEnter;
            _drop.DragLeave += delegate { _drop.Hover = false; };
            _drop.DragDrop += OnDragDrop;
            _drop.Click += delegate { if (!_running) ChooseVideo(); };

            _bar = new ProgressBar();
            _lblStatus = MakeLabel("请选择或拖入要抠像的视频文件。", Theme.F(9.5f), Theme.TextSecondary);
            _lblOutput = MakeLabel("", Theme.F(9f), Theme.TextSecondary);

            _btnChoose = new GhostButton { Text = "选择视频", Icon = IconKind.Video };
            _btnChoose.Clicked += delegate { ChooseVideo(); };
            _btnStart = new GhostButton { Text = "开始抠像", Accent = true, Bold = true };
            _btnStart.Clicked += async delegate { await StartMattingAsync(); };
            _btnCancel = new GhostButton { Text = "取消" };
            _btnCancel.Clicked += delegate { CancelMatting(); };
            _btnOpenDir = new GhostButton { Text = "打开输出目录" };
            _btnOpenDir.Clicked += delegate { OpenOutputDir(); };
            _btnOpenFile = new GhostButton { Text = "打开输出视频" };
            _btnOpenFile.Clicked += delegate { OpenOutputFile(); };

            _btnStart.Enabled = false;
            _btnCancel.Enabled = false;
            _btnOpenDir.Enabled = false;
            _btnOpenFile.Enabled = false;

            _card.Controls.AddRange(new Control[]
            {
                _lblTitle, _lblDesc, _drop, _bar, _lblStatus, _lblOutput,
                _btnChoose, _btnStart, _btnCancel, _btnOpenDir, _btnOpenFile
            });

            DragEnter += OnDragEnter;
            DragLeave += delegate { _drop.Hover = false; };
            DragDrop += OnDragDrop;
            LayoutControls();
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

        private static bool IsVideoFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            switch (ext)
            {
                case ".mp4": case ".mov": case ".mkv": case ".avi": case ".flv": case ".webm":
                case ".wmv": case ".m4v": case ".ts": case ".mts": case ".m2ts": case ".3gp": case ".mpg": case ".mpeg":
                    return true;
                default:
                    return false;
            }
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            if (_running) { e.Effect = DragDropEffects.None; return; }
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && IsVideoFile(files[0]))
                {
                    e.Effect = DragDropEffects.Copy;
                    _drop.Hover = true;
                    return;
                }
            }
            e.Effect = DragDropEffects.None;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            _drop.Hover = false;
            if (_running || e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            if (!IsVideoFile(files[0]))
            {
                _lblStatus.Text = "不支持的文件类型，请选择视频文件。";
                _lblStatus.ForeColor = Theme.Danger;
                return;
            }
            SetInput(files[0]);
        }

        private void ChooseVideo()
        {
            if (_running) return;
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择要抠像的视频";
                dlg.Filter = "视频文件|*.mp4;*.mov;*.mkv;*.avi;*.flv;*.webm;*.wmv;*.m4v;*.ts;*.mts;*.3gp|所有文件|*.*";
                if (!string.IsNullOrEmpty(_inputPath) && File.Exists(_inputPath))
                    dlg.InitialDirectory = Path.GetDirectoryName(_inputPath);
                if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
                    SetInput(dlg.FileName);
            }
        }

        private void SetInput(string path)
        {
            _inputPath = path;
            _lastOutput = null;
            _drop.SetFile(Path.GetFileName(path));
            _lblOutput.Text = "";
            _bar.Percent = 0;
            _lblStatus.Text = "已选择：" + path;
            _lblStatus.ForeColor = Theme.TextSecondary;
            _btnStart.Enabled = true;
            _btnOpenDir.Enabled = false;
            _btnOpenFile.Enabled = false;
            LayoutControls();
        }

        private async Task StartMattingAsync()
        {
            if (_running || string.IsNullOrEmpty(_inputPath)) return;
            if (!File.Exists(_inputPath))
            {
                MessageBox.Show(FindForm(), "所选视频文件不存在。", "VideoGrab", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _running = true;
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;
            _btnChoose.Enabled = false;
            _btnStart.Enabled = false;
            _btnCancel.Enabled = true;
            _btnOpenDir.Enabled = false;
            _btnOpenFile.Enabled = false;
            _bar.Percent = 0;
            _lblOutput.Text = "";
            _lblStatus.ForeColor = Theme.TextSecondary;
            _lblStatus.Text = "正在准备抠像…";
            _drop.SetFile(Path.GetFileName(_inputPath));

            var prog = new Progress<MattingProgress>(p =>
            {
                if (p == null) return;
                _bar.Percent = p.Percent;
                if (!string.IsNullOrEmpty(p.Status)) _lblStatus.Text = p.Status;
            });

            try
            {
                string output = await VideoMatting.ProcessAsync(_inputPath, _settings, prog, ct);
                _lastOutput = output;
                _bar.Percent = 100;
                _lblStatus.Text = "抠像完成：已导出透明背景 ProRes 4444 MOV";
                _lblStatus.ForeColor = Theme.Success;
                _lblOutput.Text = output;
                _btnOpenDir.Enabled = true;
                _btnOpenFile.Enabled = true;
            }
            catch (OperationCanceledException)
            {
                _bar.Percent = 0;
                _lblStatus.Text = "已取消抠像";
                _lblStatus.ForeColor = Color.FromArgb(180, 83, 9);
            }
            catch (Exception ex)
            {
                Exception root = ex;
                while (root is AggregateException && root.InnerException != null) root = root.InnerException;
                if (root is OperationCanceledException)
                {
                    _bar.Percent = 0;
                    _lblStatus.Text = "已取消抠像";
                    _lblStatus.ForeColor = Color.FromArgb(180, 83, 9);
                }
                else
                {
                    _bar.Percent = 0;
                    _lblStatus.Text = "抠像失败：" + root.Message;
                    _lblStatus.ForeColor = Theme.Danger;
                    MessageBox.Show(FindForm(), "抠像失败：" + root.Message, "VideoGrab", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            finally
            {
                _running = false;
                if (_cts != null) { try { _cts.Dispose(); } catch { } _cts = null; }
                _btnChoose.Enabled = true;
                _btnStart.Enabled = File.Exists(_inputPath);
                _btnCancel.Enabled = false;
                LayoutControls();
            }
        }

        private void CancelMatting()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
                _btnCancel.Enabled = false;
                _lblStatus.Text = "正在取消抠像…";
                _lblStatus.ForeColor = Color.FromArgb(180, 83, 9);
            }
        }

        private void OpenOutputDir()
        {
            try
            {
                if (!string.IsNullOrEmpty(_lastOutput) && File.Exists(_lastOutput))
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + _lastOutput + "\"") { UseShellExecute = true });
                else if (!string.IsNullOrEmpty(_inputPath))
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + (Path.GetDirectoryName(_inputPath) ?? "") + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(FindForm(), "无法打开目录：" + ex.Message, "VideoGrab", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OpenOutputFile()
        {
            try
            {
                if (!string.IsNullOrEmpty(_lastOutput) && File.Exists(_lastOutput))
                    Process.Start(new ProcessStartInfo(_lastOutput) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(FindForm(), "无法打开输出视频：" + ex.Message, "VideoGrab", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>主窗口关闭时取消正在进行的抠像任务，避免后台 ffmpeg 进程残留。</summary>
        public void Shutdown()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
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
            _card.SetBounds(Theme.S(20), top, Math.Max(Theme.S(400), W - Theme.S(40)), Math.Max(Theme.S(420), H - top - Theme.S(20)));
            int cw = _card.Width, ch = _card.Height;
            int x = Theme.S(28);
            int w = Math.Max(Theme.S(220), cw - Theme.S(56));
            int y = Theme.S(24);

            _lblTitle.SetBounds(x, y, w, Theme.S(26));
            y += Theme.S(32);
            _lblDesc.SetBounds(x, y, w, Theme.S(42));
            y += Theme.S(56);

            int dropH = Math.Max(Theme.S(190), Math.Min(Theme.S(240), ch - Theme.S(330)));
            _drop.SetBounds(x, y, w, dropH);
            y += dropH + Theme.S(20);

            _bar.SetBounds(x, y, w, Theme.S(18));
            y += Theme.S(26);
            _lblStatus.SetBounds(x, y, w, Theme.S(24));
            y += Theme.S(28);
            _lblOutput.SetBounds(x, y, w, Theme.S(22));
            y += Theme.S(38);

            int bx = x;
            _btnChoose.SetBounds(bx, y, Theme.S(118), Theme.S(38));
            bx += Theme.S(130);
            _btnStart.SetBounds(bx, y, Theme.S(126), Theme.S(38));
            bx += Theme.S(138);
            _btnCancel.SetBounds(bx, y, Theme.S(84), Theme.S(38));
            bx += Theme.S(96);
            _btnOpenDir.SetBounds(bx, y, Theme.S(126), Theme.S(38));
            bx += Theme.S(138);
            _btnOpenFile.SetBounds(bx, y, Theme.S(126), Theme.S(38));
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
            Theme.Text(g, "视频抠像", Theme.F(14f, true), new Rectangle(Theme.S(20), 0, W - Theme.S(40), Theme.S(64)),
                Color.FromArgb(17, 24, 39), Color.White, Theme.LeftVC);
        }
    }
}