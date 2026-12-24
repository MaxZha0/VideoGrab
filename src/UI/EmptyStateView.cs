using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoGrab.UI
{
    /// <summary>空状态：标题、副标题与已实测平台的胶囊网格。</summary>
    public sealed class EmptyStateView : Control
    {
        // 仅列出经真实下载验证过的平台；新增验证后再往这里加，并同步更新标题里的数量
        public static readonly string[] Platforms =
        {
            "B站（哔哩哔哩）", "小红书", "抖音", "微博",
            "央视网", "新华网", "虎牙", "今日头条",
            "Twitter（X）", "Pornhub", "耳聆网"
        };

        private const int Cols = 4;
        private const int Rows = 3;

        public EmptyStateView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.PageBg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.PageBg);
            int W = Width;

            Font fBold = Theme.F(15f, true);
            string a = "多链接";
            string b = " 批量提取，已实测支持 " + Platforms.Length + " 个平台";
            Size sa = Theme.Measure(a, fBold);
            Size sb = Theme.Measure(b, fBold);
            int total = sa.Width + sb.Width - Theme.S(2);
            int x0 = (W - total) / 2;
            int y = Theme.S(38);
            Theme.Text(g, a, fBold, new Rectangle(x0, y, sa.Width + Theme.S(2), sa.Height), Theme.Primary, Theme.PageBg,
                TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            Theme.Text(g, b, fBold, new Rectangle(x0 + sa.Width - Theme.S(1), y, sb.Width + Theme.S(4), sb.Height), Color.FromArgb(20, 24, 31), Theme.PageBg,
                TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

            int subY = y + sa.Height + Theme.S(8);
            Theme.Text(g, "粘贴分享链接，批量提取视频、音频与封面", Theme.F(9.5f),
                new Rectangle(0, subY, W, Theme.S(24)), Color.FromArgb(75, 85, 99), Theme.PageBg, Theme.CenterVC);

            int gridW = Math.Min(W - Theme.S(40), Theme.S(720));
            int gapX = Theme.S(12);
            int gapY = Theme.S(14);
            int pillH = Theme.S(34);
            int pillW = (gridW - gapX * (Cols - 1)) / Cols;
            int gx = (W - (pillW * Cols + gapX * (Cols - 1))) / 2;
            int gy = subY + Theme.S(24) + Theme.S(24);
            Font pf = Theme.F(9f);
            for (int i = 0; i < Platforms.Length && i < Cols * Rows; i++)
            {
                int r = i / Cols;
                int c = i % Cols;
                Rectangle rect = new Rectangle(gx + c * (pillW + gapX), gy + r * (pillH + gapY), pillW, pillH);
                if (rect.Bottom > Height - Theme.S(4)) return;
                Theme.FillRound(g, rect, Theme.SF(6), Color.White);
                Theme.DrawRound(g, rect, Theme.SF(6), Color.FromArgb(240, 242, 245), 1f);
                Theme.Text(g, Platforms[i], pf, rect, Color.FromArgb(55, 65, 81), Color.White, Theme.CenterVC);
            }
            int footY = gy + Rows * (pillH + gapY) + Theme.S(4);
            if (footY + Theme.S(20) < Height)
                Theme.Text(g, "其他站点交由 yt-dlp 解析，未逐一实测", Theme.F(8.5f), new Rectangle(0, footY, W, Theme.S(20)), Theme.TextMuted, Theme.PageBg, Theme.CenterVC);
        }
    }

    /// <summary>底部居中的轻提示条。</summary>
    public sealed class Toast : Control
    {
        private readonly Timer _timer;
        private string _msg = "";
        private bool _error;

        public Toast()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint, true);
            BackColor = Theme.PageBg;
            Visible = false;
            _timer = new Timer { Interval = 2800 };
            _timer.Tick += delegate { _timer.Stop(); Visible = false; };
        }

        public void ShowToast(string msg, bool error = false)
        {
            _msg = msg ?? "";
            _error = error;
            Font f = Theme.F(9.5f);
            int maxW = Parent != null ? Math.Max(Theme.S(260), Parent.Width - Theme.S(120)) : Theme.S(700);
            int w, h;
            using (var probe = new Bitmap(1, 1))
            using (Graphics pg = Graphics.FromImage(probe))
            {
                SizeF sf = pg.MeasureString(_msg, f);
                if (sf.Width > maxW) sf = pg.MeasureString(_msg, f, maxW);
                w = (int)Math.Ceiling(sf.Width) + Theme.S(40);
                h = Math.Max(Theme.S(40), (int)Math.Ceiling(sf.Height) + Theme.S(14));
            }
            Size = new Size(w, h);
            UpdatePosition();
            Visible = true;
            BringToFront();
            Invalidate();
            _timer.Stop();
            _timer.Start();
        }

        public void UpdatePosition()
        {
            if (Parent == null) return;
            Location = new Point((Parent.Width - Width) / 2, Parent.Height - Theme.S(64) - Height - Theme.S(16));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            Color bg = _error ? Color.FromArgb(220, 58, 58) : Color.FromArgb(31, 41, 55);
            Theme.FillRound(g, new RectangleF(0, 0, Width, Height), Theme.SF(8), bg);
            using (var brush = new SolidBrush(Color.White))
            using (var fmt = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.LineLimit
            })
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.DrawString(_msg, Theme.F(9.5f), brush,
                    new RectangleF(Theme.SF(20), Theme.SF(2), Width - Theme.SF(40), Height - Theme.SF(4)), fmt);
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            _timer.Stop();
            Visible = false;
        }
    }
}