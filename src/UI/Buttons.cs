using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoGrab.UI
{
    /// <summary>蓝色主按钮（提取 / 保存设置），可带右侧下拉箭头。</summary>
    public sealed class PrimarySplitButton : Control
    {
        private string _text = "提取";
        private bool _hoverMain;
        private bool _hoverArrow;

        public event EventHandler Clicked;
        public event EventHandler ArrowClicked;

        public bool ShowArrow { get; set; }

        public new string Text
        {
            get { return _text; }
            set { _text = value ?? ""; Invalidate(); }
        }

        public PrimarySplitButton()
        {
            ShowArrow = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Cursor = Cursors.Hand;
        }

        private int ArrowW
        {
            get { return ShowArrow ? Theme.S(46) : 0; }
        }

        private Rectangle ArrowRect
        {
            get { return new Rectangle(Width - ArrowW, 0, ArrowW, Height); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            Color fill = !Enabled ? Theme.PrimaryDisabled : ((_hoverMain || _hoverArrow) ? Theme.PrimaryHover : Theme.Primary);
            RectangleF rect = new RectangleF(0, 0, Width, Height);
            Theme.FillRound(g, rect, Theme.SF(8), fill);

            int mainW = Width - ArrowW;
            Theme.Text(g, _text, Theme.F(10.5f, true), new Rectangle(0, 0, mainW, Height), Color.White, fill, Theme.CenterVC);

            if (ShowArrow)
            {
                using (var pen = new Pen(Color.FromArgb(95, 255, 255, 255), 1f))
                    g.DrawLine(pen, Width - ArrowW, Theme.S(9), Width - ArrowW, Height - Theme.S(9));
                Icons.Draw(g, IconKind.ChevronDown,
                    new RectangleF(Width - ArrowW + ArrowW / 2f - Theme.SF(6), Height / 2f - Theme.SF(6), Theme.SF(12), Theme.SF(12)),
                    Color.White, Theme.SF(1.7f));
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool over = ClientRectangle.Contains(e.Location);
            bool hm = over && Enabled && !(ShowArrow && ArrowRect.Contains(e.Location));
            bool ha = over && Enabled && ShowArrow && ArrowRect.Contains(e.Location);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            if (hm != _hoverMain || ha != _hoverArrow)
            {
                _hoverMain = hm;
                _hoverArrow = ha;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverMain || _hoverArrow)
            {
                _hoverMain = false;
                _hoverArrow = false;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            if (!ClientRectangle.Contains(e.Location)) return;
            if (ShowArrow && ArrowRect.Contains(e.Location))
            {
                var ha = ArrowClicked;
                if (ha != null) ha(this, EventArgs.Empty);
            }
            else
            {
                var h = Clicked;
                if (h != null) h(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>白底描边的轻量按钮（可带图标、下拉箭头或主色填充）。</summary>
    public sealed class GhostButton : Control
    {
        private string _text = "";
        private bool _showChevron;
        private bool _showChevronGlyph = true;
        private bool _accent;
        private bool _bold;
        private IconKind? _icon;
        private bool _hoverMain;
        private bool _hoverArrow;

        public event EventHandler Clicked;
        public event EventHandler ArrowClicked;

        public new string Text
        {
            get { return _text; }
            set { _text = value ?? ""; Invalidate(); }
        }

        public bool ShowChevron
        {
            get { return _showChevron; }
            set { _showChevron = value; Invalidate(); }
        }

        /// <summary>是否绘制右侧下三角标识；为 false 时不显示标识，但右侧热区仍可触发 ArrowClicked。</summary>
        public bool ShowChevronGlyph
        {
            get { return _showChevronGlyph; }
            set { _showChevronGlyph = value; Invalidate(); }
        }

        public bool Accent
        {
            get { return _accent; }
            set { _accent = value; Invalidate(); }
        }

        public bool Bold
        {
            get { return _bold; }
            set { _bold = value; Invalidate(); }
        }

        public IconKind? Icon
        {
            get { return _icon; }
            set { _icon = value; Invalidate(); }
        }

        public GhostButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Cursor = Cursors.Hand;
        }

        private int ArrowW
        {
            get { return ShowChevron ? Theme.S(26) : 0; }
        }

        private Rectangle ArrowRect
        {
            get { return new Rectangle(Width - ArrowW, 0, ArrowW, Height); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color bg, border, fg;
            if (Accent)
            {
                bg = !Enabled ? Theme.PrimaryDisabled : (_hoverMain ? Theme.PrimaryHover : Theme.Primary);
                border = bg;
                fg = Color.White;
            }
            else
            {
                bg = !Enabled ? Color.FromArgb(249, 250, 251) : ((_hoverMain || _hoverArrow) ? Color.FromArgb(244, 247, 252) : Color.White);
                border = Color.FromArgb(226, 229, 234);
                fg = Enabled ? (Bold ? Theme.TextPrimary : Color.FromArgb(55, 65, 81)) : Theme.TextMuted;
            }
            float radius = Theme.SF(Math.Min(8, Height / 4f));
            Theme.FillRound(g, rect, radius, bg);
            Theme.DrawRound(g, rect, radius, border, 1f);

            int mainW = Width - (ShowChevronGlyph ? ArrowW : 0);
            bool hasText = !string.IsNullOrEmpty(_text);
            bool hasIcon = _icon.HasValue;
            bool drawChevron = ShowChevron && ShowChevronGlyph;
            Font font = Bold ? Theme.F(9.5f, true) : Theme.F(9.5f);
            int tw = hasText ? Theme.Measure(_text, font).Width : 0;
            int iconSize = Theme.S(hasText ? 15 : 18);
            int gap1 = hasIcon && hasText ? Theme.S(5) : 0;
            int gap2 = drawChevron && hasText ? Theme.S(3) : 0;
            int arrowSize = drawChevron && hasText ? Theme.S(10) : 0;
            int total = (hasIcon ? iconSize : 0) + gap1 + tw + gap2 + arrowSize;
            int x = Math.Max(0, (mainW - total) / 2);

            if (hasIcon)
            {
                Icons.Draw(g, _icon.Value, new RectangleF(x, (Height - iconSize) / 2f, iconSize, iconSize), fg, Theme.SF(1.6f));
                x += iconSize + gap1;
            }
            if (hasText)
            {
                Theme.Text(g, _text, font, new Rectangle(x, 0, tw + Theme.S(2), Height), fg, bg, Theme.LeftVC);
                x += tw + gap2;
            }
            if (drawChevron)
            {
                float chev = hasText ? Theme.SF(10) : Theme.SF(12);
                float cx2 = hasText ? x : mainW / 2f - chev / 2f;
                float cy2 = hasText ? (Height - chev) / 2f : (Height - chev) / 2f;
                Icons.Draw(g, IconKind.ChevronDown, new RectangleF(cx2, cy2, chev, chev), fg, Theme.SF(1.6f));
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool over = ClientRectangle.Contains(e.Location);
            bool ha = over && Enabled && ShowChevron && ArrowRect.Contains(e.Location);
            bool hm = over && Enabled && !ha;
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            if (hm != _hoverMain || ha != _hoverArrow)
            {
                _hoverMain = hm;
                _hoverArrow = ha;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverMain || _hoverArrow)
            {
                _hoverMain = false;
                _hoverArrow = false;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            if (!ClientRectangle.Contains(e.Location)) return;
            if (ShowChevron && ArrowRect.Contains(e.Location))
            {
                var ha = ArrowClicked;
                if (ha != null) ha(this, EventArgs.Empty);
            }
            else
            {
                var h = Clicked;
                if (h != null) h(this, EventArgs.Empty);
            }
        }
    }
}