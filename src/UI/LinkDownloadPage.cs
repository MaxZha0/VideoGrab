using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoGrab.Core;

namespace VideoGrab.UI
{
    /// <summary>「链接下载」主页面：输入链接 → 提取 → 选择清晰度 → 下载 / 取消 / 打开。</summary>
    public sealed class LinkDownloadPage : Control
    {
        private sealed class BufferedPanel : Panel
        {
            public BufferedPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                DoubleBuffered = true;
            }
        }

        private static readonly Regex UrlRegex = new Regex(@"https?://[^\s""'<>，。！？、；：（）【】《》\u4e00-\u9fff]+",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly AppSettings _settings;
        private readonly List<MediaItem> _items = new List<MediaItem>();
        private readonly List<MediaItem> _filtered = new List<MediaItem>();
        private readonly Queue<MediaItem> _queue = new Queue<MediaItem>();
        private int _active;
        private bool _extracting;
        private int _extractDone;
        private int _extractTotal;
        private int _failedExtracts;
        private bool _shutdown;
        private string _filterKind;
        private Rectangle _autoRect;

        private readonly LinkInputBox _input;
        private readonly PrimarySplitButton _btnExtract;
        private readonly EmptyStateView _empty;
        private readonly BufferedPanel _resultsHolder;
        private readonly BufferedPanel _toolbar;
        private readonly GhostButton _btnOnlyVideo;
        private readonly GhostButton _btnDownloadAll;
        private readonly RoundedPanel _card;
        private readonly ResultHeader _header;
        private readonly ResultList _list;
        private readonly Label _lblSave;
        private readonly PathBox _pathBox;
        private readonly GhostButton _btnChangeFolder;
        private readonly GhostButton _btnOpenFolder;
        private readonly Toast _toast;

        public LinkDownloadPage(AppSettings settings)
        {
            _settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.PageBg;

            _input = new LinkInputBox();
            _input.InputChanged += delegate { Invalidate(); };
            Controls.Add(_input);

            _btnExtract = new PrimarySplitButton { Text = "提取", ShowArrow = false };
            _btnExtract.Clicked += async delegate { await ExtractAsync(); };
            Controls.Add(_btnExtract);

            _empty = new EmptyStateView();
            Controls.Add(_empty);

            _resultsHolder = new BufferedPanel { BackColor = Theme.PageBg };
            Controls.Add(_resultsHolder);

            _toolbar = new BufferedPanel { BackColor = Theme.PageBg };
            _toolbar.Paint += OnToolbarPaint;
            _resultsHolder.Controls.Add(_toolbar);

            _btnOnlyVideo = new GhostButton { Text = "仅下载视频", Accent = true, ShowChevron = true, ShowChevronGlyph = false };
            _btnOnlyVideo.Clicked += delegate { StartCategory(MediaKind.Video); };
            _btnOnlyVideo.ArrowClicked += ShowOnlyVideoMenu;
            _toolbar.Controls.Add(_btnOnlyVideo);

            _btnDownloadAll = new GhostButton { Text = "全部下载", Accent = true, ShowChevron = true, ShowChevronGlyph = false };
            _btnDownloadAll.Clicked += delegate { StartCategory(null); };
            _btnDownloadAll.ArrowClicked += ShowDownloadAllMenu;
            _toolbar.Controls.Add(_btnDownloadAll);

            _card = new RoundedPanel { BackColor = Color.White, Padding = new Padding(1, 0, 1, 1), Radius = Theme.S(10) };
            _resultsHolder.Controls.Add(_card);

            _list = new ResultList { Dock = DockStyle.Fill };
            _list.DownloadClicked += OnDownloadClicked;
            _list.FolderClicked += OnFolderClicked;
            _list.FormatClicked += OnFormatClicked;
            _list.CheckToggled += delegate { SyncHeaderCounts(); _list.Invalidate(); };
            _list.ViewportChanged += SyncHeaderGutter;
            _card.Controls.Add(_list);

            _header = new ResultHeader { Dock = DockStyle.Top };
            _header.ToggleAllClicked += ToggleAll;
            _card.Controls.Add(_header);

            _lblSave = new Label
            {
                Text = "保存路径",
                AutoSize = true,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(55, 65, 81),
                Font = Theme.F(9.5f)
            };
            Controls.Add(_lblSave);

            _pathBox = new PathBox { TextValue = _settings.SavePath };
            _pathBox.Commit += OnPathCommit;
            Controls.Add(_pathBox);

            _btnChangeFolder = new GhostButton { Text = "更改文件夹" };
            _btnChangeFolder.Clicked += delegate { ChangeFolder(); };
            Controls.Add(_btnChangeFolder);

            _btnOpenFolder = new GhostButton { Icon = IconKind.Folder, Text = "" };
            _btnOpenFolder.Clicked += delegate { OpenFolder(_settings.SavePath); };
            Controls.Add(_btnOpenFolder);

            _toast = new Toast();
            Controls.Add(_toast);

            UpdateVisibility();
            LayoutChildren();
        }

        // ───────────── 对外接口 ─────────────

        public void ReloadFromSettings()
        {
            _pathBox.TextValue = _settings.SavePath ?? "";
            Invalidate();
        }

        /// <summary>从下载历史或浏览器插件跳转过来：把链接填入输入框并立即重新提取。</summary>
        public void LoadAndExtract(string url, bool autoDownloadVideo = false, bool suppressAutoDownload = false)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            _input.TextValue = url.Trim();
            _input.FocusInput();
            _ = ExtractAsync(autoDownloadVideo, suppressAutoDownload);
        }

        public void Shutdown()
        {
            _shutdown = true;
            foreach (var it in _items)
            {
                try { if (it.Cts != null) it.Cts.Cancel(); } catch { }
            }
        }

        // ───────────── 布局与绘制 ─────────────

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutChildren();
        }

        private void LayoutChildren()
        {
            int W = Width, H = Height;
            if (W <= 0 || H <= 0) return;

            _input.SetBounds(Theme.S(20), Theme.S(46), W - Theme.S(40), Theme.S(104));
            int bw = Theme.S(200), bh = Theme.S(40);
            _btnExtract.SetBounds((W - bw) / 2, Theme.S(166), bw, bh);

            int contentTop = Theme.S(252);
            int contentH = Math.Max(0, H - Theme.S(64) - contentTop);
            _empty.SetBounds(0, contentTop, W, contentH);
            _resultsHolder.SetBounds(0, contentTop, W, contentH);

            _toolbar.SetBounds(Theme.S(20), Theme.S(14), W - Theme.S(40), Theme.S(36));
            int allW = Theme.S(108), onlyW = Theme.S(116);
            _btnDownloadAll.SetBounds(_toolbar.Width - allW, 0, allW, Theme.S(36));
            _btnOnlyVideo.SetBounds(_toolbar.Width - allW - Theme.S(10) - onlyW, 0, onlyW, Theme.S(36));

            int cardY = Theme.S(14) + Theme.S(36) + Theme.S(16);
            int cardH = Math.Max(Theme.S(120), _resultsHolder.Height - cardY - Theme.S(14));
            _card.SetBounds(Theme.S(20), cardY, W - Theme.S(40), cardH);
            SyncHeaderGutter();

            int barY = H - Theme.S(64);
            _lblSave.Location = new Point(Theme.S(20), barY + (Theme.S(64) - _lblSave.Height) / 2);
            int pathX = Theme.S(88);
            int pathW = W - pathX - Theme.S(96) - Theme.S(8) - Theme.S(44) - Theme.S(28);
            // 保存路径输入栏高度在 34 基础上增加 10%（34 × 1.1 ≈ 37），在底栏内垂直居中
            int pathH = (int)Math.Round(Theme.S(34) * 1.1);
            _pathBox.SetBounds(pathX, barY + (Theme.S(64) - pathH) / 2, Math.Max(Theme.S(120), pathW), pathH);
            _btnChangeFolder.SetBounds(_pathBox.Right + Theme.S(8), barY + Theme.S(15), Theme.S(96), Theme.S(34));
            _btnOpenFolder.SetBounds(_btnChangeFolder.Right + Theme.S(8), barY + Theme.S(15), Theme.S(44), Theme.S(34));

            _toast.UpdatePosition();
        }

        private void SyncHeaderGutter()
        {
            if (_list == null || _header == null) return;
            int gutter = Math.Max(0, _list.Width - _list.ClientSize.Width);
            if (_header.RightGutter != gutter)
            {
                _header.RightGutter = gutter;
                _header.Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int W = Width, H = Height;
            g.Clear(Theme.PageBg);

            int bandH = Theme.S(252);
            using (var b = new SolidBrush(Color.White))
                g.FillRectangle(b, 0, 0, W, bandH);
            using (var pen = new Pen(Color.FromArgb(237, 239, 243)))
                g.DrawLine(pen, 0, bandH, W, bandH);

            Theme.Text(g, "链接下载（视频/图片/音频/直播）", Theme.F(14f, true),
                new Rectangle(Theme.S(20), Theme.S(10), W - Theme.S(220), Theme.S(34)),
                Color.FromArgb(17, 24, 39), Color.White, Theme.LeftVC);

            // 右上角：自动下载 开启/关闭
            Font f = Theme.F(9f);
            string label = "自动下载";
            string state = _settings.AutoDownload ? "开启" : "关闭";
            Size sl = Theme.Measure(label, f);
            Size ss = Theme.Measure(state, f);
            int gap = Theme.S(10);
            int total = sl.Width + gap + ss.Width + Theme.S(4) + Theme.S(12);
            int startX = W - Theme.S(20) - total;
            int cy = Theme.S(27);
            Theme.Text(g, label, f, new Rectangle(startX, cy - Theme.S(12), sl.Width + 2, Theme.S(24)),
                Color.FromArgb(107, 114, 128), Color.White, Theme.LeftVC);
            int sx = startX + sl.Width + gap;
            Color stateColor = _settings.AutoDownload ? Theme.Primary : Color.FromArgb(55, 65, 81);
            Theme.Text(g, state, f, new Rectangle(sx, cy - Theme.S(12), ss.Width + 2, Theme.S(24)), stateColor, Color.White, Theme.LeftVC);
            Icons.Draw(g, IconKind.ChevronDown,
                new RectangleF(sx + ss.Width + Theme.S(5), cy - Theme.SF(5), Theme.SF(10), Theme.SF(10)),
                _settings.AutoDownload ? Theme.Primary : Color.FromArgb(107, 114, 128), Theme.SF(1.4f));
            _autoRect = new Rectangle(startX - Theme.S(6), cy - Theme.S(16), total + Theme.S(12), Theme.S(32));

            // 底部保存路径栏背景
            int barY = H - Theme.S(64);
            using (var b = new SolidBrush(Color.White))
                g.FillRectangle(b, 0, barY, W, Theme.S(64));
            using (var pen = new Pen(Color.FromArgb(237, 239, 243)))
                g.DrawLine(pen, 0, barY, W, barY);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = _autoRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && _autoRect.Contains(e.Location))
            {
                _settings.AutoDownload = !_settings.AutoDownload;
                ConfigStore.Save(_settings);
                Invalidate();
                _toast.ShowToast(_settings.AutoDownload ? "已开启自动下载：提取完成后自动开始下载" : "已关闭自动下载");
            }
        }

        private void OnToolbarPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int v = 0, a = 0, im = 0;
            foreach (var it in _items)
            {
                if (it.Kind == MediaKind.Video) v++;
                else if (it.Kind == MediaKind.Audio) a++;
                else im++;
            }
            var parts = new List<string>();
            if (v > 0) parts.Add(v + "个视频");
            if (a > 0) parts.Add(a + "个音频");
            if (im > 0) parts.Add(im + "张图片");
            string s = "共 " + _items.Count + " 行（" + string.Join(" · ", parts) + "）";
            Theme.Text(g, s, Theme.F(10f), new Rectangle(0, 0, _toolbar.Width - Theme.S(280), _toolbar.Height),
                Color.FromArgb(55, 65, 81), Theme.PageBg, Theme.LeftVC);
        }

        // ───────────── 列表状态与视图 ─────────────

        private void UpdateVisibility()
        {
            bool has = _items.Count > 0;
            _empty.Visible = !has;
            _resultsHolder.Visible = has;
        }

        private static string KindKey(MediaKind k)
        {
            return k == MediaKind.Video ? "video" : (k == MediaKind.Audio ? "audio" : "image");
        }

        private int CountChecked()
        {
            int n = 0;
            foreach (var it in _filtered) if (it.Checked) n++;
            return n;
        }

        private void SyncHeaderCounts()
        {
            _header.TotalCount = _filtered.Count;
            _header.CheckedCount = CountChecked();
            _header.Invalidate();
        }

        private void ApplyView()
        {
            _filtered.Clear();
            foreach (var it in _items)
            {
                if (_filterKind == null || KindKey(it.Kind) == _filterKind) _filtered.Add(it);
            }
            _list.SetView(_filtered);
            SyncHeaderGutter();
            SyncHeaderCounts();
            _toolbar.Invalidate();
        }

        private void ToggleAll()
        {
            bool all = _header.TotalCount > 0 && _header.CheckedCount == _header.TotalCount;
            foreach (var it in _filtered) it.Checked = !all;
            SyncHeaderCounts();
            _list.Invalidate();
        }

        // ───────────── 提取 ─────────────

        private void UpdateExtractButton()
        {
            _btnExtract.Enabled = !_extracting;
            _btnExtract.Text = _extracting ? ("提取中 " + _extractDone + "/" + _extractTotal) : "提取";
        }

        private async Task ExtractAsync(bool autoDownloadVideo = false, bool suppressAutoDownload = false)
        {
            if (_extracting) return;
            if (_active > 0 || _queue.Count > 0)
            {
                _toast.ShowToast("当前有下载任务进行中，请等待完成或取消后再重新提取");
                return;
            }

            string raw = _input.TextValue ?? "";
            var urls = new List<string>();
            int invalid = 0;
            foreach (string line in raw.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries))
            {
                string l = line.Trim();
                if (l.Length == 0) continue;
                Match mm = UrlRegex.Match(l);
                if (mm.Success)
                {
                    string u = mm.Value.TrimEnd('.', ',', ';', ')', ']', '}', '!', '?');
                    if (!urls.Contains(u)) urls.Add(u);
                }
                else
                {
                    invalid++;
                }
            }
            if (urls.Count == 0)
            {
                _toast.ShowToast("请先粘贴有效的分享链接（以 http 开头）", true);
                _input.FocusInput();
                return;
            }
            if (urls.Count > 30)
            {
                urls = urls.Take(30).ToList();
                _toast.ShowToast("单次最多支持 30 个链接，已保留前 30 个");
            }
            else if (invalid > 0)
            {
                _toast.ShowToast("已忽略 " + invalid + " 行无效内容");
            }

            _extracting = true;
            _extractDone = 0;
            _extractTotal = urls.Count;
            _failedExtracts = 0;
            UpdateExtractButton();

            _filterKind = null;
            _items.Clear();
            _filtered.Clear();
            _queue.Clear();
            var placeholders = new List<MediaItem>();
            foreach (string u in urls)
            {
                var ph = new MediaItem
                {
                    SourceUrl = u, Title = u, Kind = MediaKind.Video,
                    State = TaskState.Extracting, IsPlaceholder = true
                };
                _items.Add(ph);
                placeholders.Add(ph);
            }
            ApplyView();
            UpdateVisibility();
            LayoutChildren();
            _list.RefreshAnim();

            using (var sem = new SemaphoreSlim(3))
            {
                var tasks = new List<Task>();
                for (int i = 0; i < urls.Count; i++)
                {
                    tasks.Add(EvalOneAsync(urls[i], placeholders[i], sem));
                }
                await Task.WhenAll(tasks);
            }
            if (_shutdown) return;

            _extracting = false;
            UpdateExtractButton();
            ApplyView();
            UpdateVisibility();
            _list.RefreshAnim();

            int okCount = urls.Count - _failedExtracts;
            if (_failedExtracts > 0)
            {
                _toast.ShowToast("提取完成：成功 " + okCount + " 个，失败 " + _failedExtracts + " 个（失败项可点击下载图标重试）", okCount == 0);
            }
            else
            {
                _toast.ShowToast("提取完成，共得到 " + _items.Count + " 行可下载内容");
            }
            if (autoDownloadVideo)
            {
                if (okCount > 0) StartCategory(MediaKind.Video);
            }
            else if (!suppressAutoDownload && _settings.AutoDownload)
            {
                StartCategory(null);
            }
        }

        private async Task EvalOneAsync(string url, MediaItem ph, SemaphoreSlim sem)
        {
            await sem.WaitAsync();
            bool ok = false;
            try
            {
                if (_shutdown) return;
                List<MediaItem> res = await YtDlp.ExtractAsync(url, _settings, CancellationToken.None);
                if (_shutdown || !_items.Contains(ph)) return;
                ReplaceItem(ph, res);
                ok = true;
            }
            catch (Exception ex)
            {
                if (_shutdown) return;
                if (_items.Contains(ph))
                {
                    ph.State = TaskState.Failed;
                    ph.Error = ex.Message;
                    ph.StatusText = "解析失败";
                }
            }
            finally
            {
                sem.Release();
                if (!ok) Interlocked.Increment(ref _failedExtracts);
                _extractDone++;
                if (!_shutdown)
                {
                    UpdateExtractButton();
                    _list.Invalidate();
                    _list.RefreshAnim();
                    _toolbar.Invalidate();
                }
            }
        }

        private void ReplaceItem(MediaItem ph, List<MediaItem> res)
        {
            int idx = _items.IndexOf(ph);
            if (idx < 0) return;
            _items.RemoveAt(idx);
            _items.InsertRange(idx, res);
            ApplyView();
        }

        private async Task ReExtractPlaceholderAsync(MediaItem ph)
        {
            if (_extracting) return;
            ph.State = TaskState.Extracting;
            ph.Error = null;
            _list.Invalidate();
            _list.RefreshAnim();
            try
            {
                List<MediaItem> res = await YtDlp.ExtractAsync(ph.SourceUrl, _settings, CancellationToken.None);
                if (_shutdown) return;
                ReplaceItem(ph, res);
                _toast.ShowToast("解析成功，共得到 " + res.Count + " 行可下载内容");
            }
            catch (Exception ex)
            {
                ph.State = TaskState.Failed;
                ph.Error = ex.Message;
                ph.Title = ph.SourceUrl;
                _list.Invalidate();
                _list.RefreshAnim();
                _toast.ShowToast(ex.Message, true);
            }
        }

        // ───────────── 下载队列 ─────────────

        private void OnDownloadClicked(MediaItem item)
        {
            switch (item.State)
            {
                case TaskState.Extracting:
                    return;
                case TaskState.Queued:
                case TaskState.Downloading:
                case TaskState.Processing:
                    CancelItem(item);
                    return;
                case TaskState.Completed:
                    OpenOutput(item);
                    return;
                default:
                    StartItem(item);
                    return;
            }
        }

        private void StartItem(MediaItem item)
        {
            if (item.IsPlaceholder)
            {
                if (item.State == TaskState.Failed) _ = ReExtractPlaceholderAsync(item);
                return;
            }
            if (item.State == TaskState.Queued || item.State == TaskState.Downloading || item.State == TaskState.Processing) return;
            item.Error = null;
            item.OutputPath = null;
            item.Progress = 0;
            item.SpeedBps = 0;
            item.TotalBytes = 0;
            item.DownloadedBytes = 0;
            item.StatusText = "排队中";
            item.State = TaskState.Queued;
            _queue.Enqueue(item);
            _list.Invalidate();
            _list.RefreshAnim();
            PumpQueue();
        }

        private void PumpQueue()
        {
            if (_shutdown) return;
            int max = Math.Max(1, _settings.MaxConcurrent);
            while (_active < max && _queue.Count > 0)
            {
                MediaItem it = _queue.Dequeue();
                if (it.State != TaskState.Queued) continue;
                _active++;
                var ignored = RunDownloadAsync(it);
            }
        }

        private async Task RunDownloadAsync(MediaItem item)
        {
            var cts = new CancellationTokenSource();
            item.Cts = cts;
            try
            {
                item.State = TaskState.Downloading;
                item.StatusText = "下载中";
                _list.Invalidate();
                _list.RefreshAnim();
                IProgress<DownloadProgress> prog = new Progress<DownloadProgress>(delegate(DownloadProgress p) { ApplyProgress(item, p); });
                string path = await Downloader.DownloadAsync(item, _settings, prog, cts.Token);
                item.OutputPath = path;
                item.State = TaskState.Completed;
                item.Progress = 100;
                item.StatusText = "已完成";
                DownloadHistoryStore.Add(item.SourceUrl, item.Title);
            }
            catch (OperationCanceledException)
            {
                item.State = TaskState.Canceled;
                item.StatusText = "已取消";
                item.Progress = 0;
            }
            catch (Exception ex)
            {
                item.State = TaskState.Failed;
                item.Error = ex.Message;
                item.StatusText = "失败";
            }
            finally
            {
                item.Cts = null;
                try { cts.Dispose(); } catch { }
                _active--;
                if (!_shutdown)
                {
                    _list.Invalidate();
                    _list.RefreshAnim();
                    PumpQueue();
                }
            }
        }

        private void ApplyProgress(MediaItem item, DownloadProgress p)
        {
            if (_shutdown) return;
            if (p.Phase == "processing")
            {
                item.State = TaskState.Processing;
                item.StatusText = string.IsNullOrEmpty(p.Status) ? "处理中…" : p.Status;
            }
            else
            {
                item.State = TaskState.Downloading;
                item.DownloadedBytes = p.Downloaded;
                item.TotalBytes = p.Total;
                item.SpeedBps = p.Speed;
                item.Progress = p.Total > 0 ? Math.Min(100.0, p.Downloaded * 100.0 / p.Total) : -1;
            }
            _list.RefreshAnim();
        }

        private void CancelItem(MediaItem item)
        {
            if (item.State == TaskState.Queued)
            {
                item.State = TaskState.Canceled;
                item.StatusText = "已取消";
                _list.Invalidate();
                _list.RefreshAnim();
                return;
            }
            try { if (item.Cts != null) item.Cts.Cancel(); } catch { }
        }

        private void StartCategory(MediaKind? kind)
        {
            if (_items.Count == 0) return;
            int started = 0;
            foreach (var it in _filtered.ToList())
            {
                if (kind.HasValue && it.Kind != kind.Value) continue;
                if (it.State == TaskState.Pending || it.State == TaskState.Failed || it.State == TaskState.Canceled)
                {
                    StartItem(it);
                    started++;
                }
            }
            if (started == 0) _toast.ShowToast("没有可下载的任务（可能已全部开始或已完成）");
        }

        private void StartChecked()
        {
            int started = 0;
            foreach (var it in _filtered.ToList())
            {
                if (!it.Checked) continue;
                if (it.State == TaskState.Pending || it.State == TaskState.Failed || it.State == TaskState.Canceled)
                {
                    StartItem(it);
                    started++;
                }
            }
            if (started == 0) _toast.ShowToast("没有已勾选的可下载任务");
        }

        private void CancelAll()
        {
            foreach (var it in _items.ToList())
            {
                if (it.IsBusy) CancelItem(it);
            }
            _toast.ShowToast("已取消全部下载任务");
        }

        private void RetryFailed()
        {
            int n = 0;
            foreach (var it in _filtered.ToList())
            {
                if (it.State == TaskState.Failed) { StartItem(it); n++; }
            }
            if (n == 0) _toast.ShowToast("没有失败的任务");
        }

        private void ClearAll()
        {
            foreach (var it in _items.ToList())
            {
                if (it.IsBusy) CancelItem(it);
            }
            _queue.Clear();
            _items.Clear();
            _filtered.Clear();
            _filterKind = null;
            ApplyView();
            UpdateVisibility();
            LayoutChildren();
            Invalidate();
        }

        // ───────────── 菜单 ─────────────

        private void ShowBelow(Control anchor, ContextMenuStrip menu)
        {
            menu.Closed += delegate { DeferDispose(menu); };
            menu.Show(anchor, new Point(0, anchor.Height + Theme.S(2)));
        }

        /// <summary>
        /// 菜单关闭后延迟释放：不能在 Closed 事件里直接 Dispose，
        /// 否则 ToolStripManager.ModalMenuFilter 关闭下拉菜单时会访问已释放对象而抛 ObjectDisposedException。
        /// </summary>
        private void DeferDispose(ContextMenuStrip menu)
        {
            if (IsDisposed || !IsHandleCreated)
            {
                try { menu.Dispose(); } catch { }
                return;
            }
            try
            {
                BeginInvoke((Action)delegate { try { menu.Dispose(); } catch { } });
            }
            catch
            {
                try { menu.Dispose(); } catch { }
            }
        }

        private void ShowOnlyVideoMenu(object sender, EventArgs e)
        {
            ContextMenuStrip m = Menus.Create();
            m.Items.Add(Menus.Item("仅下载视频", delegate { StartCategory(MediaKind.Video); }));
            m.Items.Add(Menus.Item("仅下载音频", delegate { StartCategory(MediaKind.Audio); }));
            m.Items.Add(Menus.Item("仅下载图片", delegate { StartCategory(MediaKind.Image); }));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Menus.Item("仅下载已勾选任务", delegate { StartChecked(); }));
            ShowBelow(_btnOnlyVideo, m);
        }

        private void ShowDownloadAllMenu(object sender, EventArgs e)
        {
            ContextMenuStrip m = Menus.Create();
            m.Items.Add(Menus.Item("全部下载", delegate { StartCategory(null); }));
            m.Items.Add(Menus.Item("全部取消", delegate { CancelAll(); }, _active > 0 || _queue.Count > 0));
            m.Items.Add(Menus.Item("重试失败项", delegate { RetryFailed(); }));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Menus.Item("清空列表", delegate { ClearAll(); }));
            ShowBelow(_btnDownloadAll, m);
        }

        private void OnFormatClicked(MediaItem item, Point screenPt)
        {
            if (item.Formats == null || item.Formats.Count == 0) return;
            ContextMenuStrip m = Menus.Create(true);
            foreach (FormatOption opt in item.Formats)
            {
                FormatOption captured = opt;
                ToolStripMenuItem mi = Menus.Item(captured.Label, null);
                mi.Checked = item.SelectedFormat != null && captured.Label == item.SelectedFormat.Label;
                mi.Click += delegate
                {
                    item.SelectedFormat = captured;
                    _list.Invalidate();
                };
                m.Items.Add(mi);
            }
            m.Closed += delegate { DeferDispose(m); };
            m.Show(screenPt);
        }

        private void OnFolderClicked(MediaItem item, Point screenPt)
        {
            if (item == null) return;
            // 文件已下载：打开所在目录并选中该文件；未下载：打开保存目录
            RevealInExplorer(item.OutputPath);
        }

        // ───────────── 保存路径与文件操作 ─────────────

        private void OnPathCommit(object sender, EventArgs e)
        {
            string p = (_pathBox.TextValue ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(p))
            {
                _pathBox.TextValue = _settings.SavePath;
                return;
            }
            if (!string.Equals(p, _settings.SavePath, StringComparison.OrdinalIgnoreCase))
            {
                _settings.SavePath = p;
                ConfigStore.Save(_settings);
                _toast.ShowToast("保存路径已更新");
            }
            _pathBox.TextValue = _settings.SavePath;
        }

        private void ChangeFolder()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择保存下载文件的文件夹";
                dlg.ShowNewFolderButton = true;
                string current = _settings.SavePath;
                if (!string.IsNullOrEmpty(current) && Directory.Exists(current)) dlg.SelectedPath = current;
                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    _settings.SavePath = dlg.SelectedPath;
                    ConfigStore.Save(_settings);
                    _pathBox.TextValue = dlg.SelectedPath;
                    _toast.ShowToast("保存路径已更新");
                }
            }
        }

        private void OpenFolder(string dir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir)) return;
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _toast.ShowToast("无法打开文件夹：" + ex.Message, true);
            }
        }

        private void RevealInExplorer(string file)
        {
            try
            {
                if (!File.Exists(file)) { OpenFolder(_settings.SavePath); return; }
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + file + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _toast.ShowToast("无法打开文件夹：" + ex.Message, true);
            }
        }

        private void OpenOutput(MediaItem item)
        {
            try
            {
                if (!string.IsNullOrEmpty(item.OutputPath) && File.Exists(item.OutputPath))
                {
                    Process.Start(new ProcessStartInfo(item.OutputPath) { UseShellExecute = true });
                }
                else
                {
                    OpenFolder(_settings.SavePath);
                }
            }
            catch (Exception ex)
            {
                _toast.ShowToast("无法打开文件：" + ex.Message, true);
            }
        }
    }
}