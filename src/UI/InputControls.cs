using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoGrab.UI
{
    /// <summary>链接输入框：圆角边框、多行粘贴、行内占位提示（空态灰字，由输入框自身绘制，类似 Android hint）、一键清空。</summary>
    public sealed class LinkInputBox : Control
    {
        private const string HintText = "请在此粘贴单个帖子分享链接，每行1个，支持最多30个链接";

        /// <summary>多行 TextBox：没有悬浮 Label 图层。占位提示由 Edit 控件在自身 WM_PAINT 末尾直接绘制在空白区域内，
        /// 仅当 TextLength == 0 时绘制；一旦有任何文字（打字、粘贴、程序写入）就不再绘制，天然不会遮挡内容。</summary>
        private sealed class HintTextBox : TextBox
        {
            private const int WM_PAINT = 0x000F;
            public string Hint;

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != WM_PAINT || TextLength != 0 || string.IsNullOrEmpty(Hint)) return;
                using (Graphics g = Graphics.FromHwnd(Handle))
                {
                    TextRenderer.DrawText(g, Hint, Font, new Point(0, 0), Theme.HintText,
                        TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }
            }
        }

        private readonly HintTextBox _tb;
        private bool _hoverClear;

        public event EventHandler InputChanged;

        public LinkInputBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            _tb = new HintTextBox
            {
                Multiline = true,
                BorderStyle = BorderStyle.None,
                WordWrap = true,
                Font = Theme.F(10f),
                ForeColor = Theme.TextPrimary,
                BackColor = Color.White,
                AcceptsReturn = true,
                MaxLength = 8000,
                Hint = HintText
            };
            _tb.TextChanged += delegate
            {
                _tb.Invalidate();
                var h = InputChanged;
                if (h != null) h(this, EventArgs.Empty);
                Invalidate();
            };
            _tb.GotFocus += delegate { _tb.Invalidate(); Invalidate(); };
            _tb.LostFocus += delegate { _tb.Invalidate(); Invalidate(); };
            Controls.Add(_tb);
        }

        public string TextValue
        {
            get { return _tb.Text; }
            set
            {
                _tb.Text = value ?? "";
                _tb.Invalidate();
                Invalidate();
            }
        }

        public bool HasText
        {
            get { return _tb.TextLength > 0; }
        }

        public void Clear()
        {
            _tb.Clear();
        }

        public void FocusInput()
        {
            _tb.Focus();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int tw = Math.Max(10, Width - Theme.S(16) - Theme.S(46));
            int th = Math.Max(10, Height - Theme.S(30));
            _tb.SetBounds(Theme.S(16), Theme.S(15), tw, th);
        }

        private Rectangle ClearRect
        {
            get { return new Rectangle(Width - Theme.S(44), Theme.S(12), Theme.S(30), Theme.S(30)); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.Round(rect, Theme.SF(10)))
            using (var b = new SolidBrush(Color.White))
                g.FillPath(b, path);

            Color border = _tb.Focused ? Theme.Primary : Color.FromArgb(223, 227, 233);
            Theme.DrawRound(g, rect, Theme.SF(10), border, _tb.Focused ? 1.6f : 1f);

            if (HasText)
            {
                Rectangle cr = ClearRect;
                if (_hoverClear) Theme.FillRound(g, cr, Theme.SF(6), Color.FromArgb(243, 244, 246));
                Icons.Draw(g, IconKind.Close,
                    new RectangleF(cr.X + Theme.SF(8), cr.Y + Theme.SF(8), cr.Width - Theme.SF(16), cr.Height - Theme.SF(16)),
                    _hoverClear ? Theme.TextPrimary : Theme.TextMuted, Theme.SF(1.6f));
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool h = HasText && ClearRect.Contains(e.Location);
            if (h != _hoverClear)
            {
                _hoverClear = h;
                Cursor = h ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverClear)
            {
                _hoverClear = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (HasText && ClearRect.Contains(e.Location))
            {
                Clear();
                _tb.Focus();
                return;
            }
            _tb.Focus();
        }
    }

    /// <summary>底部“保存路径”单行输入框。</summary>
    public sealed class PathBox : Control
    {
        private readonly TextBox _tb;
        private bool _setting;

        public event EventHandler Commit;

        public PathBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            _tb = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Font = Theme.F(9.5f),
                ForeColor = Theme.TextPrimary,
                BackColor = Color.White
            };
            _tb.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    FireCommit();
                }
            };
            _tb.LostFocus += delegate { FireCommit(); };
            _tb.GotFocus += delegate { Invalidate(); };
            _tb.TextChanged += delegate { Invalidate(); };
            Controls.Add(_tb);
        }

        public string TextValue
        {
            get { return _tb.Text; }
            set
            {
                _setting = true;
                _tb.Text = value ?? "";
                _setting = false;
            }
        }

        private void FireCommit()
        {
            if (_setting) return;
            var h = Commit;
            if (h != null) h(this, EventArgs.Empty);
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int th = _tb.PreferredHeight;
            _tb.SetBounds(Theme.S(11), Math.Max(0, (Height - th) / 2), Math.Max(10, Width - Theme.S(22)), th);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.Round(rect, Theme.SF(6)))
            using (var b = new SolidBrush(Color.White))
                g.FillPath(b, path);
            Color border = _tb.Focused ? Theme.Primary : Color.FromArgb(223, 227, 233);
            Theme.DrawRound(g, rect, Theme.SF(6), border, _tb.Focused ? 1.5f : 1f);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _tb.Focus();
        }
    }
}