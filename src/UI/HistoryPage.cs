using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using VideoGrab.Core;

namespace VideoGrab.UI
{
    /// <summary>下载历史页：展示已成功下载过的链接和资源名，点击「再次提取」回到链接下载页重新解析。</summary>
    public sealed class HistoryPage : Control
    {
        private readonly RoundedPanel _card;
        private readonly HistoryListView _list;
        private bool _hoverClear;

        public event Action<string> ExtractRequested;

        public HistoryPage()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.PageBg;

            _card = new RoundedPanel { BackColor = Color.White, Radius = Theme.S(10) };
            _list = new HistoryListView { Dock = DockStyle.Fill };
            _list.ExtractRequested += delegate(string url)
            {
                var h = ExtractRequested;
                if (h != null) h(url);
            };
            _list.DeleteRequested += delegate(string url)
            {
                DownloadHistoryStore.Delete(url);
                _list.RemoveEntry(url);
                Invalidate();
            };
            _card.Controls.Add(_list);
            Controls.Add(_card);
        }

        public void RefreshHistory()
        {
            _list.SetEntries(DownloadHistoryStore.Load());
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutChildren();
        }

        private void LayoutChildren()
        {
            int W = Width, H = Height;
            if (W <= 0 || H <= 0) return;
            int top = Theme.S(84);
            _card.SetBounds(Theme.S(20), top, Math.Max(0, W - Theme.S(40)), Math.Max(Theme.S(160), H - top - Theme.S(20)));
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

            Theme.Text(g, "下载历史", Theme.F(14f, true), new Rectangle(Theme.S(20), 0, Theme.S(240), Theme.S(64)),
                Color.FromArgb(17, 24, 39), Color.White, Theme.LeftVC);

            int count = _list.EntryCount;
            Rectangle clearRect = ClearButtonRect();
            if (count > 0)
            {
                string s = "共 " + count + " 条记录";
                Size sz = Theme.Measure(s, Theme.F(9f));
                Theme.Text(g, s, Theme.F(9f), new Rectangle(clearRect.X - Theme.S(14) - sz.Width - Theme.S(4), 0, sz.Width + Theme.S(4), Theme.S(64)),
                    Theme.TextMuted, Color.White, Theme.RightVC);
            }

            Color clearBg = count == 0
                ? Color.FromArgb(252, 165, 165)
                : (_hoverClear ? Color.FromArgb(220, 38, 38) : Theme.Danger);
            Theme.FillRound(g, clearRect, Theme.SF(8), clearBg);
            Theme.Text(g, "全部删除", Theme.F(9.5f, true), clearRect, Color.White, clearBg, Theme.CenterVC);
        }

        private Rectangle ClearButtonRect()
        {
            int w = Theme.S(96), h = Theme.S(32);
            return new Rectangle(Math.Max(0, Width - Theme.S(20) - w), (Theme.S(64) - h) / 2, w, h);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hover = _list.EntryCount > 0 && ClearButtonRect().Contains(e.Location);
            if (hover != _hoverClear)
            {
                _hoverClear = hover;
                Cursor = hover ? Cursors.Hand : Cursors.Default;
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
            if (_list.EntryCount == 0 || !ClearButtonRect().Contains(e.Location)) return;
            DownloadHistoryStore.Clear();
            _list.SetEntries(new List<DownloadHistoryEntry>());
            _hoverClear = false;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    /// <summary>自绘历史列表：标题 + 链接 + 下载时间 + 右侧「再次提取」「删除」按钮，支持滚轮滚动。</summary>
    internal sealed class HistoryListView : ScrollableControl
    {
        private const int PartNone = 0, PartExtract = 1, PartDelete = 2;

        private readonly List<DownloadHistoryEntry> _entries = new List<DownloadHistoryEntry>();
        private readonly int _rowH;
        private int _hoverIndex = -1;
        private int _hoverPart;

        public event Action<string> ExtractRequested;
        public event Action<string> DeleteRequested;

        public HistoryListView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            AutoScroll = true;
            BackColor = Color.White;
            TabStop = false;
            _rowH = Theme.S(90);
        }

        public int EntryCount
        {
            get { return _entries.Count; }
        }

        private int CW
        {
            get { return ClientSize.Width; }
        }

        public void SetEntries(List<DownloadHistoryEntry> entries)
        {
            _entries.Clear();
            if (entries != null) _entries.AddRange(entries);
            _hoverIndex = -1;
            _hoverPart = PartNone;
            AutoScrollMinSize = new Size(0, Math.Max(0, _entries.Count * _rowH + Theme.S(8)));
            AutoScrollPosition = new Point(0, 0);
            Invalidate();
        }

        public void RemoveEntry(string url)
        {
            int idx = _entries.FindIndex(delegate(DownloadHistoryEntry e)
            {
                return string.Equals(e.Url, url, StringComparison.OrdinalIgnoreCase);
            });
            if (idx < 0) return;
            _entries.RemoveAt(idx);
            _hoverIndex = -1;
            _hoverPart = PartNone;
            Cursor = Cursors.Default;
            AutoScrollMinSize = new Size(0, Math.Max(0, _entries.Count * _rowH + Theme.S(8)));
            Invalidate();
        }

        private Rectangle DeleteRect(int i)
        {
            int w = Theme.S(64), h = Theme.S(34);
            return new Rectangle(CW - Theme.S(20) - w, i * _rowH + (_rowH - h) / 2, w, h);
        }

        private Rectangle BtnRect(int i)
        {
            int w = Theme.S(96), h = Theme.S(34);
            int right = DeleteRect(i).X - Theme.S(8);
            return new Rectangle(right - w, i * _rowH + (_rowH - h) / 2, w, h);
        }

        private void HitTest(Point pt, out int index, out int part)
        {
            index = -1;
            part = PartNone;
            if (_entries.Count == 0) return;
            Point cp = new Point(pt.X, pt.Y - AutoScrollPosition.Y);
            if (cp.Y < 0) return;
            int i = cp.Y / _rowH;
            if (i < 0 || i >= _entries.Count) return;
            index = i;
            if (DeleteRect(i).Contains(cp)) part = PartDelete;
            else if (BtnRect(i).Contains(cp)) part = PartExtract;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.White);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int sy = AutoScrollPosition.Y;
            int cw = CW;

            if (_entries.Count == 0)
            {
                int cy = Math.Max(Theme.S(90), ClientSize.Height / 2 - Theme.S(30));
                int circle = Theme.S(64);
                Theme.FillRound(g, new RectangleF(cw / 2f - circle / 2f, cy - circle / 2f, circle, circle), circle / 2f, Theme.PrimarySoft);
                Icons.Draw(g, IconKind.Playlist, new RectangleF(cw / 2f - Theme.SF(16), cy - Theme.SF(16), Theme.SF(32), Theme.SF(32)), Theme.Primary, Theme.SF(2.2f));
                Theme.Text(g, "暂无下载历史", Theme.F(11f, true),
                    new Rectangle(0, cy + Theme.S(44), cw, Theme.S(26)), Theme.TextSecondary, Color.White, Theme.CenterVC);
                Theme.Text(g, "成功下载的视频、音频或封面会自动记录在这里", Theme.F(9f),
                    new Rectangle(0, cy + Theme.S(72), cw, Theme.S(22)), Theme.TextMuted, Color.White, Theme.CenterVC);
                return;
            }

            for (int i = 0; i < _entries.Count; i++)
            {
                int top = i * _rowH + sy;
                if (top > ClientSize.Height) break;
                if (top + _rowH < 0) continue;
                PaintRow(g, _entries[i], i, top, i == _hoverIndex ? _hoverPart : PartNone);
            }
        }

        private void PaintRow(Graphics g, DownloadHistoryEntry entry, int index, int top, int hoverPart)
        {
            int cw = CW;
            Color rowBg = hoverPart != PartNone ? Theme.RowHover : Color.White;
            if (rowBg != Color.White)
            {
                using (var b = new SolidBrush(rowBg))
                    g.FillRectangle(b, 0, top, cw, _rowH);
            }
            using (var pen = new Pen(Theme.BorderLight))
                g.DrawLine(pen, Theme.S(20), top + _rowH - 1, cw - Theme.S(20), top + _rowH - 1);

            Rectangle btn = BtnRect(index);
            btn.Offset(0, top - index * _rowH);
            Rectangle del = DeleteRect(index);
            del.Offset(0, top - index * _rowH);
            int textX = Theme.S(24);
            int textW = Math.Max(Theme.S(80), btn.X - textX - Theme.S(20));

            Theme.Text(g, string.IsNullOrEmpty(entry.Title) ? entry.Url : entry.Title, Theme.F(10f, true),
                new Rectangle(textX, top + Theme.S(10), textW, Theme.S(26)),
                Theme.TextPrimary, rowBg, Theme.LeftVC);
            Theme.Text(g, entry.Url ?? "", Theme.F(9f),
                new Rectangle(textX, top + Theme.S(36), textW, Theme.S(20)),
                Theme.TextMuted, rowBg, Theme.LeftVC);
            string timeText = string.IsNullOrWhiteSpace(entry.Time)
                ? "下载时间：未知"
                : "下载时间：" + entry.Time.Trim();
            Theme.Text(g, timeText, Theme.F(8.5f),
                new Rectangle(textX, top + Theme.S(58), textW, Theme.S(20)),
                Theme.TextMuted, rowBg, Theme.LeftVC);

            bool hover = hoverPart == PartExtract;
            Color bg = hover ? Theme.PrimaryHover : Theme.Primary;
            Theme.FillRound(g, btn, Theme.SF(7), bg);
            Theme.Text(g, "再次提取", Theme.F(9.5f, true), btn, Color.White, bg, Theme.CenterVC);

            bool hoverDel = hoverPart == PartDelete;
            Color delBg = hoverDel ? Theme.Danger : Color.FromArgb(254, 242, 242);
            Color delBorder = hoverDel ? Theme.Danger : Color.FromArgb(252, 165, 165);
            Color delFg = hoverDel ? Color.White : Theme.Danger;
            Theme.FillRound(g, del, Theme.SF(7), delBg);
            Theme.DrawRound(g, del, Theme.SF(7), delBorder, 1f);
            Theme.Text(g, "删除", Theme.F(9.5f, true), del, delFg, delBg, Theme.CenterVC);
        }

        protected override void OnScroll(ScrollEventArgs se)
        {
            base.OnScroll(se);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx, part;
            HitTest(e.Location, out idx, out part);
            if (idx != _hoverIndex || part != _hoverPart)
            {
                _hoverIndex = idx;
                _hoverPart = part;
                Cursor = part == PartExtract || part == PartDelete ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1 || _hoverPart != PartNone)
            {
                _hoverIndex = -1;
                _hoverPart = PartNone;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx, part;
            HitTest(e.Location, out idx, out part);
            if (idx < 0 || part == PartNone) return;
            string url = _entries[idx].Url;
            if (part == PartExtract)
            {
                var h = ExtractRequested;
                if (h != null) h(url);
            }
            else if (part == PartDelete)
            {
                var h = DeleteRequested;
                if (h != null) h(url);
            }
        }
    }
}