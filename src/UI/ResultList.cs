using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using VideoGrab.Core;

namespace VideoGrab.UI
{
    /// <summary>带圆角区域的白色卡片容器。</summary>
    public class RoundedPanel : Panel
    {
        public int Radius { get; set; }
        public Color BorderColor { get; set; }

        public RoundedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            BorderColor = Color.FromArgb(233, 236, 241);
            Radius = Theme.S(10);
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (Width <= 0 || Height <= 0) return;
            using (var p = Theme.Round(new RectangleF(0, 0, Width, Height), Radius))
            {
                var old = Region;
                Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.DrawRound(e.Graphics, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Radius, BorderColor, 1f);
        }
    }

    /// <summary>结果列表的表头：全选框、标题、类型（带筛选图标）、操作。</summary>
    public sealed class ResultHeader : Control
    {
        public event Action ToggleAllClicked;

        public int CheckedCount { get; set; }
        public int TotalCount { get; set; }

        public ResultHeader()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Height = Theme.S(46);
        }

        private Rectangle CheckRect
        {
            get { return new Rectangle(Theme.S(20), (Height - Theme.S(16)) / 2, Theme.S(16), Theme.S(16)); }
        }

        private Rectangle CheckHit
        {
            get { var r = CheckRect; r.Inflate(Theme.S(6), Theme.S(6)); return r; }
        }

        /// <summary>右侧需要预留的宽度（列表出现滚动条时与列表内容区右缘对齐）。</summary>
        public int RightGutter { get; set; }

        public int TypeColumnX
        {
            get { return Width - RightGutter - Theme.S(276); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);

            bool all = TotalCount > 0 && CheckedCount == TotalCount;
            bool some = CheckedCount > 0 && !all;
            Rectangle cr = CheckRect;
            if (all || some)
            {
                Theme.FillRound(g, cr, Theme.SF(4), Theme.Primary);
                if (all) Icons.Draw(g, IconKind.Check, new RectangleF(cr.X + Theme.SF(2), cr.Y + Theme.SF(2), cr.Width - Theme.SF(4), cr.Height - Theme.SF(4)), Color.White, Theme.SF(2f));
                else Theme.FillRound(g, new RectangleF(cr.X + Theme.SF(4), cr.Y + cr.Height / 2f - Theme.SF(1.2f), cr.Width - Theme.SF(8), Theme.SF(2.4f)), Theme.SF(1.2f), Color.White);
            }
            else
            {
                Theme.DrawRound(g, cr, Theme.SF(4), Color.FromArgb(203, 210, 220), Theme.SF(1.4f));
            }

            Font f = Theme.F(9f);
            Color gray = Color.FromArgb(156, 163, 175);
            Theme.Text(g, "标题", f, new Rectangle(Theme.S(58), 0, Theme.S(200), Height), gray, Color.White, Theme.LeftVC);
            int tx = TypeColumnX;
            Theme.Text(g, "类型", f, new Rectangle(tx, 0, Theme.S(60), Height), gray, Color.White, Theme.LeftVC);
            Size ts = Theme.Measure("类型", f);
            Icons.Draw(g, IconKind.Filter, new RectangleF(tx + ts.Width + Theme.S(6), Height / 2f - Theme.SF(5), Theme.SF(10), Theme.SF(10)),
                Color.FromArgb(170, 176, 186), Theme.SF(1.2f));
            Theme.Text(g, "操作", f, new Rectangle(Width - Theme.S(100), 0, Theme.S(80), Height), gray, Color.White, Theme.CenterVC);

            using (var pen = new Pen(Theme.BorderLight))
                g.DrawLine(pen, Theme.S(16), Height - 1, Width - Theme.S(16), Height - 1);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = CheckHit.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (CheckHit.Contains(e.Location))
            {
                var h = ToggleAllClicked;
                if (h != null) h();
            }
        }
    }

    /// <summary>自绘的结果列表：每行含序号/勾选框、标题、类型（清晰度胶囊 / 进度条 / 状态）、下载与更多按钮。</summary>
    public sealed class ResultList : ScrollableControl
    {
        private const int PartNone = 0, PartCheck = 1, PartType = 2, PartDownload = 3, PartFolder = 4;

        private readonly List<MediaItem> _view = new List<MediaItem>();
        private readonly Timer _anim;
        private int _animPhase;
        private int _hoverIndex = -1;
        private int _hoverPart;
        private readonly int _rowH;
        private readonly ToolTip _tip = new ToolTip();
        private string _tipText;

        public event Action<MediaItem> DownloadClicked;
        public event Action<MediaItem, Point> FolderClicked;
        public event Action<MediaItem, Point> FormatClicked;
        public event Action CheckToggled;
        public event Action ViewportChanged;

        public ResultList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            AutoScroll = true;
            BackColor = Color.White;
            TabStop = false;
            _rowH = Theme.S(54);
            _anim = new Timer { Interval = 50 };
            _anim.Tick += delegate { _animPhase = (_animPhase + 1) % 60; Invalidate(); };
        }

        public int RowHeight
        {
            get { return _rowH; }
        }

        public IList<MediaItem> ViewItems
        {
            get { return _view; }
        }

        private int CW
        {
            get { return ClientSize.Width; }
        }

        private int TypeX
        {
            get { return CW - Theme.S(276); }
        }

        private int DlCx
        {
            get { return CW - Theme.S(84); }
        }

        private int FolderCx
        {
            get { return CW - Theme.S(36); }
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            var h = ViewportChanged;
            if (h != null) h();
        }

        public void SetView(IEnumerable<MediaItem> items)
        {
            _view.Clear();
            if (items != null) _view.AddRange(items);
            _hoverIndex = -1;
            _hoverPart = 0;
            AutoScrollMinSize = new Size(0, _view.Count * _rowH + Theme.S(10));
            AutoScrollPosition = new Point(0, 0);
            UpdateAnim();
            Invalidate();
        }

        public void RefreshAnim()
        {
            UpdateAnim();
            Invalidate();
        }

        private void UpdateAnim()
        {
            bool need = false;
            foreach (var it in _view)
            {
                if (it.State == TaskState.Processing || it.State == TaskState.Extracting || it.State == TaskState.Queued ||
                    (it.State == TaskState.Downloading && it.Progress < 0))
                {
                    need = true;
                    break;
                }
            }
            if (need) { if (!_anim.Enabled) _anim.Start(); }
            else if (_anim.Enabled) _anim.Stop();
        }

        private Rectangle RowRect(int i)
        {
            return new Rectangle(0, i * _rowH, CW, _rowH);
        }

        private Rectangle PillRect(int i)
        {
            return new Rectangle(TypeX, i * _rowH + (_rowH - Theme.S(28)) / 2, Theme.S(146), Theme.S(28));
        }

        private Rectangle BtnRect(int i, int cx)
        {
            int s = Theme.S(36);
            return new Rectangle(cx - s / 2, i * _rowH + (_rowH - s) / 2, s, s);
        }

        private Rectangle IndexRect(int i)
        {
            return new Rectangle(Theme.S(8), i * _rowH, Theme.S(42), _rowH);
        }

        private void HitTest(Point pt, out int index, out int part)
        {
            index = -1;
            part = PartNone;
            Point cp = new Point(pt.X, pt.Y - AutoScrollPosition.Y);
            if (cp.Y < 0) return;
            int i = cp.Y / _rowH;
            if (i < 0 || i >= _view.Count) return;
            index = i;
            MediaItem item = _view[i];
            if (IndexRect(i).Contains(cp)) { part = PartCheck; return; }
            if (item.Kind == MediaKind.Video && !item.IsBusy && PillRect(i).Contains(cp)) { part = PartType; return; }
            if (BtnRect(i, DlCx).Contains(cp)) { part = PartDownload; return; }
            if (BtnRect(i, FolderCx).Contains(cp)) { part = PartFolder; return; }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.White);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // 不用 g.TranslateTransform：TextRenderer（GDI）不吃 GDI+ 的全局变换，滚动后文字与图形会错位，
            // 这里把滚动偏移直接加到每一行的绘制坐标里，文字和图形共用同一坐标系。
            int sy = AutoScrollPosition.Y;

            if (_view.Count == 0)
            {
                Theme.Text(g, "暂无内容", Theme.F(9.5f), new Rectangle(0, Theme.S(36), CW, Theme.S(24)), Theme.TextMuted, Color.White, Theme.CenterVC);
                return;
            }
            for (int i = 0; i < _view.Count; i++)
            {
                int top = i * _rowH + sy;
                if (top > ClientSize.Height) break;
                if (top + _rowH < 0) continue;
                PaintRow(g, _view[i], i, top, i == _hoverIndex ? _hoverPart : 0);
            }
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

        private static RectangleF Inset(Rectangle r, int inset)
        {
            return new RectangleF(r.X + inset, r.Y + inset, r.Width - inset * 2, r.Height - inset * 2);
        }

        private void PaintRow(Graphics g, MediaItem item, int index, int top, int hoverPart)
        {
            Rectangle row = new Rectangle(0, top, CW, _rowH);
            bool active = item.State == TaskState.Downloading || item.State == TaskState.Processing || item.State == TaskState.Extracting;
            Color rowBg = active ? Color.FromArgb(249, 251, 255) : (hoverPart != 0 ? Theme.RowHover : Color.White);
            if (rowBg != Color.White)
            {
                using (var b = new SolidBrush(rowBg))
                    g.FillRectangle(b, row);
            }
            using (var pen = new Pen(Theme.BorderLight))
                g.DrawLine(pen, Theme.S(16), top + _rowH - 1, CW - Theme.S(16), top + _rowH - 1);

            // 序号 / 勾选框：默认显示序号，取消勾选或悬停在序号列时显示勾选框
            bool showCheck = !item.Checked || hoverPart == PartCheck;
            if (showCheck)
            {
                Rectangle cr = new Rectangle(Theme.S(22), top + (_rowH - Theme.S(16)) / 2, Theme.S(16), Theme.S(16));
                if (item.Checked)
                {
                    Theme.FillRound(g, cr, Theme.SF(4), Theme.Primary);
                    Icons.Draw(g, IconKind.Check, Inset(cr, 2), Color.White, Theme.SF(2f));
                }
                else
                {
                    Theme.DrawRound(g, cr, Theme.SF(4), hoverPart == PartCheck ? Theme.Primary : Color.FromArgb(203, 210, 220), Theme.SF(1.4f));
                }
            }
            else
            {
                Theme.Text(g, (index + 1).ToString(), Theme.F(9.5f), new Rectangle(Theme.S(20), top, Theme.S(36), _rowH),
                    Color.FromArgb(107, 114, 128), rowBg, Theme.LeftVC);
            }

            // 标题
            int titleX = Theme.S(58);
            int titleW = TypeX - titleX - Theme.S(16);
            Color titleColor = item.State == TaskState.Canceled ? Theme.TextMuted : Theme.TextPrimary;
            Theme.Text(g, item.Title ?? "", Theme.F(10f), new Rectangle(titleX, top, titleW, _rowH), titleColor, rowBg, Theme.LeftVC);

            // 类型列
            PaintTypeCell(g, item, top, rowBg, hoverPart);

            // 下载 / 取消 / 完成 按钮
            Rectangle dl = BtnRect(index, DlCx);
            dl.Offset(0, top - index * _rowH);
            if (hoverPart == PartDownload) Theme.FillRound(g, dl, Theme.SF(8), Theme.PrimarySoft);
            PaintDownloadIcon(g, item, dl);

            // 文件夹按钮：打开文件所在目录
            Rectangle fo = BtnRect(index, FolderCx);
            fo.Offset(0, top - index * _rowH);
            if (hoverPart == PartFolder) Theme.FillRound(g, fo, Theme.SF(8), Theme.PrimarySoft);
            Icons.Draw(g, IconKind.Folder, new RectangleF(fo.X + Theme.SF(9), fo.Y + Theme.SF(9), Theme.SF(18), Theme.SF(18)),
                hoverPart == PartFolder ? Theme.Primary : Color.FromArgb(107, 114, 128), Theme.SF(1.7f));
        }

        private void PaintDownloadIcon(Graphics g, MediaItem item, Rectangle dl)
        {
            switch (item.State)
            {
                case TaskState.Extracting:
                    return;
                case TaskState.Queued:
                case TaskState.Downloading:
                case TaskState.Processing:
                    Icons.Draw(g, IconKind.Stop, new RectangleF(dl.X + Theme.SF(8), dl.Y + Theme.SF(8), Theme.SF(20), Theme.SF(20)), Theme.Danger, Theme.SF(1.5f));
                    return;
                case TaskState.Completed:
                    Icons.Draw(g, IconKind.CheckCircle, new RectangleF(dl.X + Theme.SF(8), dl.Y + Theme.SF(8), Theme.SF(20), Theme.SF(20)), Theme.Success, Theme.SF(1.8f));
                    return;
                default:
                    Icons.Draw(g, IconKind.Download, new RectangleF(dl.X + Theme.SF(8), dl.Y + Theme.SF(8), Theme.SF(20), Theme.SF(20)), Theme.Primary, Theme.SF(1.9f));
                    return;
            }
        }

        private void PaintTypeCell(Graphics g, MediaItem item, int top, Color rowBg, int hoverPart)
        {
            int cy = top + _rowH / 2;
            int tx = TypeX;
            Color txt = Color.FromArgb(55, 65, 81);

            switch (item.State)
            {
                case TaskState.Extracting:
                    DrawIndeterminate(g, tx, cy, "解析中…", rowBg);
                    return;
                case TaskState.Queued:
                    DrawIndeterminate(g, tx, cy, "排队中…", rowBg);
                    return;
                case TaskState.Processing:
                    DrawIndeterminate(g, tx, cy, string.IsNullOrEmpty(item.StatusText) ? "处理中…" : item.StatusText, rowBg);
                    return;
                case TaskState.Downloading:
                    DrawDownloading(g, item, tx, cy, rowBg);
                    return;
                case TaskState.Failed:
                    Icons.Draw(g, IconKind.Alert, new RectangleF(tx, cy - Theme.SF(7), Theme.SF(14), Theme.SF(14)), Theme.Danger, Theme.SF(1.4f));
                    Theme.Text(g, item.IsPlaceholder ? "解析失败" : "下载失败", Theme.F(9f), new Rectangle(tx + Theme.S(20), top, Theme.S(120), _rowH), Theme.Danger, rowBg, Theme.LeftVC);
                    return;
            }

            if (item.Kind == MediaKind.Video)
            {
                Rectangle pill = new Rectangle(tx, cy - Theme.S(14), Theme.S(146), Theme.S(28));
                bool hv = hoverPart == PartType;
                Color pillBg = hv ? Color.FromArgb(246, 249, 255) : Color.White;
                Theme.FillRound(g, pill, Theme.SF(6), pillBg);
                Theme.DrawRound(g, pill, Theme.SF(6), hv ? Theme.Primary : Color.FromArgb(227, 230, 235), 1f);
                Icons.Draw(g, IconKind.Video, new RectangleF(pill.X + Theme.SF(9), cy - Theme.SF(7), Theme.SF(14), Theme.SF(14)), txt, Theme.SF(1.3f));
                string label = item.SelectedFormat != null ? item.SelectedFormat.Label : "最佳画质";
                Theme.Text(g, label, Theme.F(9f), new Rectangle(pill.X + Theme.S(29), pill.Y, pill.Width - Theme.S(52), pill.Height), txt, pillBg, Theme.LeftVC);
                Icons.Draw(g, IconKind.ChevronDown, new RectangleF(pill.Right - Theme.SF(22), cy - Theme.SF(5), Theme.SF(10), Theme.SF(10)),
                    Color.FromArgb(140, 148, 160), Theme.SF(1.4f));
            }
            else if (item.Kind == MediaKind.Audio)
            {
                Icons.Draw(g, IconKind.Music, new RectangleF(tx + Theme.SF(6), cy - Theme.SF(8), Theme.SF(16), Theme.SF(16)), txt, Theme.SF(1.4f));
                Theme.Text(g, "音频", Theme.F(9f), new Rectangle(tx + Theme.S(30), top, Theme.S(110), _rowH), txt, rowBg, Theme.LeftVC);
            }
            else
            {
                Icons.Draw(g, IconKind.Image, new RectangleF(tx + Theme.SF(6), cy - Theme.SF(8), Theme.SF(16), Theme.SF(16)), txt, Theme.SF(1.4f));
                Theme.Text(g, "图片", Theme.F(9f), new Rectangle(tx + Theme.S(30), top, Theme.S(110), _rowH), txt, rowBg, Theme.LeftVC);
            }
        }

        private void DrawDownloading(Graphics g, MediaItem item, int tx, int cy, Color rowBg)
        {
            int trackW = Theme.S(146);
            int trackH = Theme.S(6);
            Rectangle track = new Rectangle(tx, cy + Theme.S(3), trackW, trackH);
            string pctText = item.Progress >= 0 ? item.Progress.ToString("0.0") + "%" : Theme.FormatSize(item.DownloadedBytes);
            Theme.Text(g, pctText, Theme.F(9f, true), new Rectangle(tx, cy - Theme.S(19), Theme.S(78), Theme.S(18)), Theme.Primary, rowBg, Theme.LeftVC);
            string right = Theme.FormatSpeed(item.SpeedBps);
            if (!string.IsNullOrEmpty(right))
                Theme.Text(g, right, Theme.F(8f), new Rectangle(tx + Theme.S(66), cy - Theme.S(19), Theme.S(80), Theme.S(18)), Theme.TextMuted, rowBg, Theme.RightVC);
            Theme.FillRound(g, track, Theme.SF(3), Color.FromArgb(230, 236, 249));
            if (item.Progress > 0)
            {
                int w = (int)Math.Max(Theme.S(3), trackW * Math.Min(100.0, item.Progress) / 100.0);
                Theme.FillRound(g, new RectangleF(tx, track.Y, w, trackH), Theme.SF(3), Theme.Primary);
            }
        }

        private void DrawIndeterminate(Graphics g, int tx, int cy, string text, Color rowBg)
        {
            Theme.Text(g, text, Theme.F(9f), new Rectangle(tx, cy - Theme.S(19), Theme.S(146), Theme.S(18)), Theme.Primary, rowBg, Theme.LeftVC);
            int trackW = Theme.S(146);
            int trackH = Theme.S(6);
            Rectangle track = new Rectangle(tx, cy + Theme.S(3), trackW, trackH);
            Theme.FillRound(g, track, Theme.SF(3), Color.FromArgb(230, 236, 249));
            int segW = Theme.S(46);
            using (var clip = Theme.Round(track, Theme.SF(3)))
            {
                GraphicsState state = g.Save();
                g.SetClip(clip, CombineMode.Intersect);
                float t = _animPhase / 60f;
                float x = tx - segW + t * (trackW + segW);
                using (var b = new SolidBrush(Theme.Primary))
                    g.FillRectangle(b, x, track.Y, segW, trackH);
                g.Restore(state);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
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
                Cursor = part != PartNone ? Cursors.Hand : Cursors.Default;
                Invalidate();
                UpdateTooltip(idx, part);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1 || _hoverPart != 0)
            {
                _hoverIndex = -1;
                _hoverPart = 0;
                Cursor = Cursors.Default;
                Invalidate();
            }
            _tip.Hide(this);
            _tipText = null;
        }

        private void UpdateTooltip(int idx, int part)
        {
            string t = null;
            if (idx >= 0 && idx < _view.Count)
            {
                MediaItem it = _view[idx];
                if (part == PartDownload) t = "下载";
                else if (part == PartFolder) t = "打开文件目录";
                else if (it.State == TaskState.Failed && !string.IsNullOrEmpty(it.Error)) t = it.Error;
                else t = it.Title;
            }
            if (t != _tipText)
            {
                _tipText = t;
                _tip.SetToolTip(this, t ?? "");
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            int idx, part;
            HitTest(e.Location, out idx, out part);
            if (idx < 0 || part == PartNone) return;
            MediaItem item = _view[idx];
            switch (part)
            {
                case PartCheck:
                    item.Checked = !item.Checked;
                    var ct = CheckToggled;
                    if (ct != null) ct();
                    Invalidate();
                    break;
                case PartType:
                    var hf = FormatClicked;
                    if (hf != null)
                    {
                        Rectangle p = PillRect(idx);
                        p.Offset(0, AutoScrollPosition.Y);
                        hf(item, PointToScreen(new Point(p.Left, p.Bottom + Theme.S(2))));
                    }
                    break;
                case PartDownload:
                    var hd = DownloadClicked;
                    if (hd != null) hd(item);
                    break;
                case PartFolder:
                    var hf2 = FolderClicked;
                    if (hf2 != null)
                    {
                        Rectangle p = BtnRect(idx, FolderCx);
                        p.Offset(0, AutoScrollPosition.Y);
                        hf2(item, PointToScreen(new Point(p.Right - Theme.S(6), p.Bottom + Theme.S(2))));
                    }
                    break;
            }
        }
    }

    /// <summary>扁平化菜单样式与创建工具。</summary>
    internal sealed class FlatMenuRenderer : ToolStripProfessionalRenderer
    {
        public FlatMenuRenderer() : base(new FlatColorTable())
        {
            RoundedEdges = false;
        }
    }

    internal sealed class FlatColorTable : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return Color.FromArgb(240, 244, 251); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(240, 244, 251); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(240, 244, 251); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(240, 244, 251); } }
        public override Color MenuBorder { get { return Color.FromArgb(226, 229, 234); } }
        public override Color ToolStripDropDownBackground { get { return Color.White; } }
        public override Color ImageMarginGradientBegin { get { return Color.White; } }
        public override Color ImageMarginGradientMiddle { get { return Color.White; } }
        public override Color ImageMarginGradientEnd { get { return Color.White; } }
        public override Color SeparatorDark { get { return Color.FromArgb(236, 238, 242); } }
        public override Color SeparatorLight { get { return Color.White; } }
        public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(240, 244, 251); } }
        public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(240, 244, 251); } }
        public override Color CheckBackground { get { return Color.FromArgb(232, 240, 255); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(232, 240, 255); } }
        public override Color CheckPressedBackground { get { return Color.FromArgb(232, 240, 255); } }
    }

    internal static class Menus
    {
        public static ContextMenuStrip Create(bool withCheckMargin = false)
        {
            return new ContextMenuStrip
            {
                Renderer = new FlatMenuRenderer(),
                Font = Theme.F(9.5f),
                BackColor = Color.White,
                ForeColor = Theme.TextPrimary,
                ShowCheckMargin = withCheckMargin,
                ShowImageMargin = withCheckMargin,
                Padding = new Padding(0, 4, 0, 4),
                DropShadowEnabled = true
            };
        }

        public static ToolStripMenuItem Item(string text, EventHandler onClick, bool enabled = true, bool accent = false)
        {
            var it = new ToolStripMenuItem(text)
            {
                Enabled = enabled,
                ForeColor = accent ? Theme.Primary : Theme.TextPrimary,
                Padding = new Padding(4, 3, 6, 3)
            };
            if (onClick != null) it.Click += onClick;
            return it;
        }
    }
}