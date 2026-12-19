using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoGrab.Core;

namespace VideoGrab.UI
{
    /// <summary>检查更新页：显示当前 yt-dlp 版本；点击「检查更新」查询 GitHub Release 列表，逐行列出比当前版本更高的版本并支持单独下载。</summary>
    public sealed class UpdatePage : Control
    {
        /// <summary>GitHub Release 列表接口（最近 30 个正式版本）。</summary>
        public const string ReleasesApiUrl = "https://api.github.com/repos/yt-dlp/yt-dlp/releases?per_page=30";

        /// <summary>Release 资源下载地址前缀（assets 中缺少 yt-dlp.exe 时兜底拼接）。</summary>
        private const string ReleaseDownloadBase = "https://github.com/yt-dlp/yt-dlp/releases/download/";

        private sealed class ReleaseRow
        {
            public string Tag;
            public string Url;
            public string Published;
        }

        /// <summary>版本列表：每行一个版本号 + 右侧「下载」按钮，支持滚动。</summary>
        private sealed class ReleaseList : ScrollableControl
        {
            private readonly List<ReleaseRow> _rows = new List<ReleaseRow>();
            private int _hover = -1;
            private string _busyTag;

            public event Action<ReleaseRow> DownloadClicked;

            public ReleaseList()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                BackColor = Color.White;
                AutoScroll = true;
            }

            private int RowH
            {
                get { return Theme.S(46); }
            }

            public void SetRows(List<ReleaseRow> rows)
            {
                _rows.Clear();
                if (rows != null) _rows.AddRange(rows);
                _hover = -1;
                AutoScrollMinSize = new Size(0, _rows.Count * RowH + Theme.S(8));
                AutoScrollPosition = new Point(0, 0);
                UpdateCursor();
                Invalidate();
            }

            public void SetBusy(string tag)
            {
                _busyTag = tag;
                UpdateCursor();
                Invalidate();
            }

            private Rectangle BtnRect(int i)
            {
                int w = Theme.S(76), h = Theme.S(30);
                return new Rectangle(ClientSize.Width - Theme.S(12) - w, i * RowH + (RowH - h) / 2, w, h);
            }

            private int HitTest(Point pt)
            {
                int y = pt.Y - AutoScrollPosition.Y;
                if (y < 0) return -1;
                int i = y / RowH;
                if (i < 0 || i >= _rows.Count) return -1;
                return BtnRect(i).Contains(new Point(pt.X, y)) ? i : -1;
            }

            private void UpdateCursor()
            {
                Cursor = _hover >= 0 && string.IsNullOrEmpty(_busyTag) ? Cursors.Hand : Cursors.Default;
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
                int cw = ClientSize.Width;
                for (int i = 0; i < _rows.Count; i++)
                {
                    int top = i * RowH + sy;
                    if (top > ClientSize.Height) break;
                    if (top + RowH < 0) continue;
                    ReleaseRow r = _rows[i];

                    using (var pen = new Pen(Theme.BorderLight))
                        g.DrawLine(pen, Theme.S(2), top + RowH - 1, cw - Theme.S(2), top + RowH - 1);

                    Theme.Text(g, r.Tag, Theme.F(10.5f, true), new Rectangle(Theme.S(4), top, Theme.S(160), RowH),
                        Theme.TextPrimary, Color.White, Theme.LeftVC);
                    if (!string.IsNullOrEmpty(r.Published))
                    {
                        Theme.Text(g, "发布日期 " + r.Published, Theme.F(8.5f), new Rectangle(Theme.S(150), top, Theme.S(220), RowH),
                            Theme.TextMuted, Color.White, Theme.LeftVC);
                    }

                    Rectangle br = BtnRect(i);
                    bool isBusy = !string.IsNullOrEmpty(_busyTag) && _busyTag == r.Tag;
                    bool hover = i == _hover && string.IsNullOrEmpty(_busyTag);
                    Color bg = isBusy ? Theme.HoverGray : (hover ? Theme.Primary : Theme.PrimarySoft);
                    Theme.FillRound(g, new RectangleF(br.X + 0.5f, br.Y + 0.5f, br.Width - 1f, br.Height - 1f), Theme.SF(6), bg);
                    string label = isBusy ? "下载中" : "下载";
                    Color fg = isBusy ? Theme.TextMuted : (hover ? Color.White : Theme.Primary);
                    Font bf = Theme.F(9f, !isBusy);
                    Rectangle tr = new Rectangle(br.X, br.Y, br.Width, br.Height);
                    Theme.Text(g, label, bf, tr, fg, bg, Theme.CenterVC);
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = HitTest(e.Location);
                if (h != _hover)
                {
                    _hover = h;
                    UpdateCursor();
                    Invalidate();
                }
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (_hover != -1)
                {
                    _hover = -1;
                    UpdateCursor();
                    Invalidate();
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || !string.IsNullOrEmpty(_busyTag)) return;
                int i = HitTest(e.Location);
                if (i < 0) return;
                var h = DownloadClicked;
                if (h != null) h(_rows[i]);
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                Invalidate();
            }

            protected override void OnScroll(ScrollEventArgs se)
            {
                base.OnScroll(se);
                Invalidate();
            }
        }

        private readonly AppSettings _settings;
        private readonly RoundedPanel _card;
        private readonly Label _lblName, _lblCur, _lblSource, _lblTarget, _lblHint, _lblStatus;
        private readonly GhostButton _btnCheck;
        private readonly ReleaseList _list;
        private readonly Toast _toast;

        private bool _busy;
        private string _curVersion;
        private bool _versionLoaded;
        private string _versionKey;
        private int _versionGen;
        private int _pendingGen = -1;
        private string _pendingVer;
        private List<ReleaseRow> _releases = new List<ReleaseRow>();

        public UpdatePage(AppSettings settings)
        {
            _settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.PageBg;

            _card = new RoundedPanel { BackColor = Color.White, Radius = Theme.S(10) };
            Controls.Add(_card);

            _lblName = MakeLabel("yt-dlp 下载引擎", Theme.F(11f, true), Color.FromArgb(17, 24, 39));
            _lblCur = MakeLabel("当前版本：读取中…", Theme.F(10f), Color.FromArgb(55, 65, 81));
            _lblSource = MakeLabel("更新源：GitHub Release 版本列表（yt-dlp/yt-dlp）", Theme.F(9.5f), Color.FromArgb(75, 85, 99));
            _lblTarget = MakeLabel("", Theme.F(9.5f), Color.FromArgb(75, 85, 99));
            _lblHint = MakeLabel("点击「检查更新」后会从 GitHub 查询所有比当前版本更高的版本，每一行可单独下载对应版本的 yt-dlp.exe，并覆盖程序目录 tools\\ 下的同名文件。若当前网络无法访问 GitHub，请先在「设置」中配置代理后重试。",
                Theme.F(8.5f), Color.FromArgb(140, 148, 160));

            _btnCheck = new GhostButton { Text = "检查更新", Accent = true, Bold = true, Icon = IconKind.Refresh };
            _btnCheck.Clicked += async delegate { await CheckAsync(); };

            _lblStatus = MakeLabel("", Theme.F(9.5f), Theme.TextSecondary);

            _list = new ReleaseList { Visible = false };
            _list.DownloadClicked += async delegate(ReleaseRow row) { await DownloadReleaseAsync(row); };

            _card.Controls.AddRange(new Control[]
            {
                _lblName, _lblCur, _lblSource, _lblTarget, _lblHint, _btnCheck, _lblStatus, _list
            });

            _toast = new Toast();
            Controls.Add(_toast);

            RefreshInfo();
        }

        /// <summary>更新落盘位置：程序目录下的 tools\yt-dlp.exe。</summary>
        public string TargetPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "yt-dlp.exe"); }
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

        private static string ExeKey(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists) return path + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
            }
            catch { }
            return path ?? "";
        }

        /// <summary>刷新当前版本与目标路径显示；版本号在后台读取，不阻塞界面。</summary>
        public void RefreshInfo()
        {
            _lblTarget.Text = "更新目标：" + TargetPath;
            string exe = YtDlp.FindYtDlp(_settings);
            if (exe == null)
            {
                _versionKey = "";
                _versionLoaded = false;
                _curVersion = null;
                _lblCur.Text = "当前版本：未找到 yt-dlp.exe（可点击「检查更新」下载）";
                LayoutControls();
                return;
            }
            string key = ExeKey(exe);
            if (_versionLoaded && key == _versionKey)
            {
                _lblCur.Text = "当前版本：" + _curVersion;
                LayoutControls();
                return;
            }
            _versionKey = key;
            _versionLoaded = false;
            _lblCur.Text = "当前版本：读取中…";
            int gen = ++_versionGen;
            string path = exe;
            Task.Run(() => GetVersion(path)).ContinueWith(t => OnVersionRead(gen, t.Result));
            LayoutControls();
        }

        private void OnVersionRead(int gen, string ver)
        {
            if (IsDisposed) return;
            if (!IsHandleCreated)
            {
                _pendingGen = gen;
                _pendingVer = ver;
                return;
            }
            try { BeginInvoke(new Action<int, string>(ApplyVersion), gen, ver); } catch { }
        }

        private void ApplyVersion(int gen, string ver)
        {
            if (IsDisposed || gen != _versionGen) return;
            if (string.IsNullOrEmpty(ver))
            {
                _curVersion = null;
                _versionLoaded = false;
                _lblCur.Text = "当前版本：读取失败（可点击「检查更新」重新下载）";
            }
            else
            {
                _curVersion = ver;
                _versionLoaded = true;
                _lblCur.Text = "当前版本：" + ver;
            }
            LayoutControls();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_pendingGen >= 0)
            {
                int g = _pendingGen;
                string v = _pendingVer;
                _pendingGen = -1;
                _pendingVer = null;
                ApplyVersion(g, v);
            }
        }

        /// <summary>调用 yt-dlp --version 读取版本号；失败返回 null。必须放在后台线程调用。</summary>
        public static string GetVersion(string exePath)
        {
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return null;
            try
            {
                var psi = new ProcessStartInfo(exePath, "--version")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return null;
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(10000))
                    {
                        try { p.Kill(); } catch { }
                        return null;
                    }
                    output = (output ?? "").Trim();
                    int nl = output.IndexOfAny(new[] { '\r', '\n' });
                    if (nl >= 0) output = output.Substring(0, nl).Trim();
                    return output.Length > 0 && output.Length <= 40 ? output : null;
                }
            }
            catch
            {
                return null;
            }
        }

        public void Shutdown()
        {
            try { _toast.Visible = false; } catch { }
        }

        private HttpClientHandler CreateHandler()
        {
            var handler = new HttpClientHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            ProxyResolver.ApplyProxy(handler, _settings);
            return handler;
        }

        private string DescribeError(Exception ex, string fallbackPrefix)
        {
            bool network = ex is HttpRequestException || ex is WebException || ex is TaskCanceledException || ex is OperationCanceledException;
            if (network)
            {
                return ProxyResolver.UsesProxy(_settings)
                    ? "网络不通，无法连接 GitHub：请检查当前代理是否可用（可在「设置」中修改代理）"
                    : "网络不通，无法连接 GitHub：请检查网络，或在「设置」中配置代理后重试";
            }
            if (ex is IOException) return ex.Message;
            if (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
                return "GitHub 返回的数据格式异常，请稍后重试";
            return fallbackPrefix + ex.Message;
        }

        // ───────────── 版本比较 ─────────────

        private static int[] ParseVersion(string v)
        {
            if (string.IsNullOrEmpty(v)) return new int[0];
            string s = v.Trim().TrimStart('v', 'V');
            string[] parts = s.Split('.');
            var list = new List<int>();
            foreach (string p in parts)
            {
                int n;
                if (!int.TryParse(p, out n)) break;
                list.Add(n);
            }
            return list.ToArray();
        }

        /// <summary>按点分数字逐段比较版本号：a &gt; b 返回正数，相等返回 0。</summary>
        public static int CompareVersion(string a, string b)
        {
            int[] pa = ParseVersion(a), pb = ParseVersion(b);
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                int x = i < pa.Length ? pa[i] : 0;
                int y = i < pb.Length ? pb[i] : 0;
                if (x != y) return x < y ? -1 : 1;
            }
            return 0;
        }

        private static List<ReleaseRow> FilterNewer(List<ReleaseRow> all, string cur)
        {
            var res = new List<ReleaseRow>();
            if (all != null)
            {
                foreach (ReleaseRow r in all)
                {
                    if (string.IsNullOrEmpty(cur) || CompareVersion(r.Tag, cur) > 0) res.Add(r);
                }
            }
            res.Sort(delegate(ReleaseRow x, ReleaseRow y) { return CompareVersion(y.Tag, x.Tag); });
            return res;
        }

        private static List<ReleaseRow> ParseReleases(string json)
        {
            var list = new List<ReleaseRow>();
            object root = MiniJson.Parse(json);
            object[] arr = MiniJson.AsArr(root);
            if (arr == null) return list;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object item in arr)
            {
                IDictionary<string, object> o = MiniJson.AsObj(item);
                if (o == null) continue;
                string tag = (MiniJson.GetStr(o, "tag_name") ?? "").Trim();
                if (tag.Length == 0) continue;
                object draft = MiniJson.Get(o, "draft");
                object pre = MiniJson.Get(o, "prerelease");
                if (draft is bool && (bool)draft) continue;
                if (pre is bool && (bool)pre) continue;
                if (ParseVersion(tag).Length == 0) continue; // 跳过 nightly 等非数字版本号
                if (!seen.Add(tag)) continue;

                string url = null;
                object[] assets = MiniJson.GetArr(o, "assets");
                if (assets != null)
                {
                    foreach (object a in assets)
                    {
                        IDictionary<string, object> ao = MiniJson.AsObj(a);
                        if (ao == null) continue;
                        if (string.Equals(MiniJson.GetStr(ao, "name"), "yt-dlp.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            url = MiniJson.GetStr(ao, "browser_download_url");
                            if (!string.IsNullOrEmpty(url)) break;
                        }
                    }
                }
                if (string.IsNullOrEmpty(url)) url = ReleaseDownloadBase + tag + "/yt-dlp.exe";
                string published = MiniJson.GetStr(o, "published_at") ?? "";
                if (published.Length >= 10) published = published.Substring(0, 10);
                list.Add(new ReleaseRow { Tag = tag, Url = url, Published = published });
            }
            return list;
        }

        private async Task<List<ReleaseRow>> FetchReleasesAsync()
        {
            using (var handler = CreateHandler())
            using (var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("VideoGrab/1.0");
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                using (var resp = await http.GetAsync(ReleasesApiUrl).ConfigureAwait(true))
                {
                    if (!resp.IsSuccessStatusCode)
                        throw new HttpRequestException("HTTP " + (int)resp.StatusCode);
                    string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(true);
                    return ParseReleases(json);
                }
            }
        }

        /// <summary>点击「检查更新」：查询 GitHub 上比当前版本更高的版本并列出；无更新时提示已是最新。</summary>
        public async Task<bool> CheckAsync()
        {
            if (_busy) return false;
            _busy = true;
            _btnCheck.Enabled = false;
            SetStatus("正在检查更新…", Theme.TextSecondary);
            try
            {
                string exe = YtDlp.FindYtDlp(_settings);
                string cur = _curVersion;
                if (string.IsNullOrEmpty(cur) && exe != null)
                {
                    string path = exe;
                    cur = await Task.Run(() => GetVersion(path)).ConfigureAwait(true);
                    if (!string.IsNullOrEmpty(cur))
                    {
                        _curVersion = cur;
                        _versionLoaded = true;
                        _versionKey = ExeKey(exe);
                        _lblCur.Text = "当前版本：" + cur;
                        LayoutControls();
                    }
                }

                List<ReleaseRow> all = await FetchReleasesAsync().ConfigureAwait(true);
                _releases = all;
                List<ReleaseRow> newer = FilterNewer(all, cur);
                _list.Visible = newer.Count > 0;
                _list.SetRows(newer);
                if (newer.Count == 0)
                {
                    string msg = string.IsNullOrEmpty(cur) ? "当前已是最新版本" : "当前已是最新版本（" + cur + "）";
                    SetStatus(msg, Theme.Success);
                    ShowToastSafe(msg, false);
                }
                else
                {
                    string msg = string.IsNullOrEmpty(cur)
                        ? "GitHub 上共有 " + newer.Count + " 个可下载版本，点击右侧「下载」获取对应版本"
                        : "发现 " + newer.Count + " 个比当前版本更高的版本（当前 " + cur + "）";
                    SetStatus(msg, Theme.Success);
                }
                return true;
            }
            catch (Exception ex)
            {
                string msg = DescribeError(ex, "检查更新失败：");
                SetStatus(msg, Color.FromArgb(220, 58, 58));
                ShowToastSafe(msg, true);
                return false;
            }
            finally
            {
                _busy = false;
                if (!IsDisposed) _btnCheck.Enabled = true;
            }
        }

        /// <summary>下载指定版本的 yt-dlp.exe 并覆盖到 tools\yt-dlp.exe；失败时弹 toast 提示。</summary>
        private async Task<bool> DownloadReleaseAsync(ReleaseRow row)
        {
            if (_busy || row == null) return false;
            _busy = true;
            _btnCheck.Enabled = false;
            _list.SetBusy(row.Tag);
            SetStatus("正在连接 GitHub 下载 " + row.Tag + " …", Theme.TextSecondary);

            string tmp = Path.Combine(Path.GetTempPath(), "VideoGrab_yt-dlp_update.exe");
            try
            {
                long total = 0;
                long received = 0;
                using (var handler = CreateHandler())
                using (var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("VideoGrab/1.0");
                    using (var resp = await http.GetAsync(row.Url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(true))
                    {
                        if (!resp.IsSuccessStatusCode)
                            throw new HttpRequestException("HTTP " + (int)resp.StatusCode);
                        total = resp.Content.Headers.ContentLength ?? 0;
                        using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(true))
                        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            var buf = new byte[81920];
                            int n;
                            while ((n = await src.ReadAsync(buf, 0, buf.Length).ConfigureAwait(true)) > 0)
                            {
                                fs.Write(buf, 0, n);
                                received += n;
                                if (total > 0)
                                {
                                    int pct = (int)(received * 100 / total);
                                    SetStatus("正在下载 yt-dlp " + row.Tag + " … " + pct + "%（" + (received / 1048576.0).ToString("0.0") +
                                              " MB / " + (total / 1048576.0).ToString("0.0") + " MB）", Theme.TextSecondary);
                                }
                                else
                                {
                                    SetStatus("正在下载 yt-dlp " + row.Tag + " … " + (received / 1048576.0).ToString("0.0") + " MB", Theme.TextSecondary);
                                }
                            }
                        }
                    }
                }

                if (received < 1024 * 1024)
                    throw new IOException("下载内容不完整（仅 " + received + " 字节），已放弃替换");

                string target = TargetPath;
                string dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(target))
                {
                    try { File.Delete(target); }
                    catch (IOException)
                    {
                        throw new IOException("yt-dlp.exe 正在被占用，请先停止正在进行的下载任务后再试");
                    }
                    catch (UnauthorizedAccessException)
                    {
                        throw new IOException("没有权限替换 " + target);
                    }
                }
                File.Move(tmp, target);

                string newKey = ExeKey(target);
                string ver = await Task.Run(() => GetVersion(target)).ConfigureAwait(true);
                _versionKey = newKey;
                _versionLoaded = !string.IsNullOrEmpty(ver);
                _curVersion = ver;
                _lblCur.Text = string.IsNullOrEmpty(ver) ? "当前版本：读取失败" : "当前版本：" + ver;

                List<ReleaseRow> newer = FilterNewer(_releases, string.IsNullOrEmpty(ver) ? null : ver);
                _list.Visible = newer.Count > 0;
                _list.SetRows(newer);

                string okMsg = string.IsNullOrEmpty(ver) ? "yt-dlp 已更新到 " + row.Tag : "yt-dlp 已更新到 " + ver;
                SetStatus(okMsg, Theme.Success);
                ShowToastSafe(okMsg, false);
                LayoutControls();
                return true;
            }
            catch (Exception ex)
            {
                string msg = DescribeError(ex, "更新失败：");
                SetStatus(msg, Color.FromArgb(220, 58, 58));
                ShowToastSafe(msg, true);
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                return false;
            }
            finally
            {
                _busy = false;
                if (!IsDisposed)
                {
                    _btnCheck.Enabled = true;
                    _list.SetBusy(null);
                }
            }
        }

        private void SetStatus(string text, Color color)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string, Color>(SetStatus), text, color); } catch { }
                return;
            }
            _lblStatus.ForeColor = color;
            _lblStatus.Text = text;
        }

        private void ShowToastSafe(string msg, bool error)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string, bool>(ShowToastSafe), msg, error); } catch { }
                return;
            }
            _toast.ShowToast(msg, error);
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

            int leftX = Theme.S(28);
            int cardW = _card.Width;
            int y = Theme.S(26);
            _lblName.Location = new Point(leftX, y);
            y += Theme.S(42);
            _lblCur.Location = new Point(leftX, y);
            y += Theme.S(32);
            _lblSource.Location = new Point(leftX, y);
            y += Theme.S(26);
            _lblTarget.Location = new Point(leftX, y);
            y += Theme.S(30);

            _lblHint.MaximumSize = new Size(Math.Max(Theme.S(200), cardW - leftX * 2), 0);
            _lblHint.Location = new Point(leftX, y);
            y += _lblHint.Height + Theme.S(14);

            _btnCheck.SetBounds(leftX, y, Theme.S(140), Theme.S(38));
            y += Theme.S(38) + Theme.S(12);
            _lblStatus.Location = new Point(leftX, y);
            y += Theme.S(30);

            int listH = Math.Max(Theme.S(80), _card.Height - y - Theme.S(14));
            _list.SetBounds(leftX, y, Math.Max(Theme.S(200), cardW - leftX * 2), listH);

            _toast.UpdatePosition();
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
            Theme.Text(g, "检查更新", Theme.F(14f, true), new Rectangle(Theme.S(20), 0, W - Theme.S(40), Theme.S(64)),
                Color.FromArgb(17, 24, 39), Color.White, Theme.LeftVC);
        }
    }
}