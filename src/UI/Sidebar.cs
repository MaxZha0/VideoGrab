using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoGrab.UI
{
    /// <summary>左侧导航栏：顶部入口（链接下载 / 下载历史 / 浏览器插件 / 视频抠像）+ 底部检查更新 / 设置 + 用户信息。</summary>
    public sealed class Sidebar : Control
    {
        private sealed class Entry
        {
            public string Key;
            public string Title;
            public IconKind Icon;
        }

        private readonly List<Entry> _top = new List<Entry>();
        private readonly List<Entry> _bottom = new List<Entry>();

        public event Action<string> NavClicked;
        public event Action CollapsedChanged;

        private string _selectedKey = "link";
        private int _hoverTop = -1;
        private int _hoverBottom = -1;
        private bool _hoverCollapse;
        private bool _collapsed;

        public Sidebar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Width = Theme.S(220);

            _top.Add(new Entry { Key = "link", Title = "链接下载", Icon = IconKind.Download });
            _top.Add(new Entry { Key = "history", Title = "下载历史", Icon = IconKind.Playlist });
            _top.Add(new Entry { Key = "plugin", Title = "浏览器插件", Icon = IconKind.Globe });
            _top.Add(new Entry { Key = "matting", Title = "视频抠像", Icon = IconKind.Video });

            _bottom.Add(new Entry { Key = "update", Title = "检查更新", Icon = IconKind.Refresh });
            _bottom.Add(new Entry { Key = "settings", Title = "设置", Icon = IconKind.Gear });
        }

        public string SelectedKey
        {
            get { return _selectedKey; }
            set { if (_selectedKey != value) { _selectedKey = value ?? ""; Invalidate(); } }
        }

        public bool Collapsed
        {
            get { return _collapsed; }
            set
            {
                if (_collapsed == value) return;
                _collapsed = value;
                Width = Theme.S(_collapsed ? 68 : 220);
                _hoverTop = -1;
                _hoverBottom = -1;
                _hoverCollapse = false;
                Invalidate();
                var h = CollapsedChanged;
                if (h != null) h();
            }
        }

        private Rectangle TopRect(int i)
        {
            return new Rectangle(Theme.S(12), Theme.S(96) + i * Theme.S(48), Width - Theme.S(24), Theme.S(44));
        }

        private int BottomStart
        {
            get { return Height - Theme.S(72) - Theme.S(10) - _bottom.Count * Theme.S(46); }
        }

        private Rectangle BottomRect(int i)
        {
            return new Rectangle(Theme.S(12), BottomStart + i * Theme.S(46), Width - Theme.S(24), Theme.S(44));
        }

        private Rectangle CollapseRect
        {
            get
            {
                if (_collapsed) return new Rectangle(Width / 2 - Theme.S(13), Theme.S(52), Theme.S(26), Theme.S(26));
                return new Rectangle(Width - Theme.S(44), Theme.S(37), Theme.S(26), Theme.S(26));
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);

            using (var pen = new Pen(Color.FromArgb(236, 238, 242)))
                g.DrawLine(pen, Width - 1, 0, Width - 1, Height);

            DrawLogo(g);

            for (int i = 0; i < _top.Count; i++)
                DrawEntry(g, TopRect(i), _top[i], i == _hoverTop, _top[i].Key == _selectedKey);

            for (int i = 0; i < _bottom.Count; i++)
                DrawEntry(g, BottomRect(i), _bottom[i], i == _hoverBottom, _bottom[i].Key == _selectedKey);

            DrawUser(g);
        }

        private void DrawLogo(Graphics g)
        {
            int logoSize = Theme.S(28);
            int logoX = _collapsed ? (Width - logoSize) / 2 : Theme.S(18);
            int logoY = _collapsed ? Theme.S(16) : Theme.S(36);
            Theme.FillRound(g, new RectangleF(logoX, logoY, logoSize, logoSize), Theme.SF(8), Theme.Primary);
            Icons.Draw(g, IconKind.Download, new RectangleF(logoX + Theme.SF(6), logoY + Theme.SF(6), logoSize - Theme.SF(12), logoSize - Theme.SF(12)), Color.White, Theme.SF(2f));
            if (!_collapsed)
            {
                Theme.Text(g, "VideoGrab", Theme.F(14f, true), new Rectangle(Theme.S(52), logoY - Theme.S(2), Theme.S(130), logoSize + Theme.S(4)),
                    Color.FromArgb(17, 24, 39), Color.White, Theme.LeftVC);
            }

            Rectangle cr = CollapseRect;
            Color bg = _hoverCollapse ? Color.FromArgb(232, 236, 242) : Color.FromArgb(243, 245, 248);
            using (var b = new SolidBrush(bg))
                g.FillEllipse(b, cr);
            Icons.Draw(g, _collapsed ? IconKind.ChevronRight : IconKind.ChevronLeft,
                new RectangleF(cr.X + Theme.SF(7), cr.Y + Theme.SF(7), cr.Width - Theme.SF(14), cr.Height - Theme.SF(14)),
                Color.FromArgb(140, 148, 160), Theme.SF(1.5f));
        }

        private void DrawEntry(Graphics g, Rectangle rect, Entry en, bool hover, bool selected)
        {
            Color bg = selected ? Theme.PrimarySoft : (hover ? Theme.HoverGray : Color.White);
            if (selected || hover)
                Theme.FillRound(g, rect, Theme.SF(8), bg);

            Color color = selected ? Theme.Primary : Theme.NavText;
            int iconSize = Theme.S(19);
            int iconX = _collapsed ? (Width - iconSize) / 2 : rect.X + Theme.S(11);
            int iconY = rect.Y + (rect.Height - iconSize) / 2;
            Icons.Draw(g, en.Icon, new RectangleF(iconX, iconY, iconSize, iconSize), color, Theme.SF(1.7f));

            if (!_collapsed)
            {
                Font font = selected ? Theme.F(10.5f, true) : Theme.F(10.5f);
                // 文字背景色必须与整行底色一致，否则选中/悬停时文字周围会露出一块白色
                Theme.Text(g, en.Title, font, new Rectangle(rect.X + Theme.S(40), rect.Y, rect.Width - Theme.S(44), rect.Height),
                    color, bg, Theme.LeftVC);
            }
        }

        private void DrawUser(Graphics g)
        {
            int lineY = Height - Theme.S(72);
            using (var pen = new Pen(Theme.BorderLight))
                g.DrawLine(pen, Theme.S(12), lineY, Width - Theme.S(12), lineY);

            int r = Theme.S(15);
            int cx = _collapsed ? Width / 2 : Theme.S(33);
            int cy = Height - Theme.S(36);
            using (var b = new SolidBrush(Theme.Primary))
                g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
            Icons.Draw(g, IconKind.Person, new RectangleF(cx - Theme.SF(8), cy - Theme.SF(8), Theme.SF(16), Theme.SF(16)), Color.White, Theme.SF(1.2f));

            if (!_collapsed)
            {
                Theme.Text(g, "本地用户", Theme.F(10f, true), new Rectangle(Theme.S(59), cy - Theme.S(16), Width - Theme.S(70), Theme.S(32)),
                    Color.FromArgb(17, 24, 39), Color.White, Theme.LeftVC);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int ht = -1, hb = -1;
            bool hc = CollapseRect.Contains(e.Location);
            for (int i = 0; i < _top.Count; i++) { if (TopRect(i).Contains(e.Location)) { ht = i; break; } }
            if (ht < 0) for (int i = 0; i < _bottom.Count; i++) { if (BottomRect(i).Contains(e.Location)) { hb = i; break; } }
            if (ht != _hoverTop || hb != _hoverBottom || hc != _hoverCollapse)
            {
                _hoverTop = ht; _hoverBottom = hb; _hoverCollapse = hc;
                Cursor = (ht >= 0 || hb >= 0 || hc) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverTop != -1 || _hoverBottom != -1 || _hoverCollapse)
            {
                _hoverTop = -1; _hoverBottom = -1; _hoverCollapse = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (CollapseRect.Contains(e.Location)) { Collapsed = !Collapsed; return; }
            for (int i = 0; i < _top.Count; i++)
            {
                if (TopRect(i).Contains(e.Location)) { Raise(_top[i].Key); return; }
            }
            for (int i = 0; i < _bottom.Count; i++)
            {
                if (BottomRect(i).Contains(e.Location)) { Raise(_bottom[i].Key); return; }
            }
        }

        private void Raise(string key)
        {
            var h = NavClicked;
            if (h != null) h(key);
        }
    }
}