using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VideoGrab.Core
{
    /// <summary>真正执行下载的地方：视频/音频走 yt-dlp 子进程，图片走 HttpClient。</summary>
    internal static class Downloader
    {
        public static async Task<string> DownloadAsync(MediaItem item, AppSettings st, IProgress<DownloadProgress> prog, CancellationToken ct)
        {
            if (item.Kind == MediaKind.Image)
                return await DownloadImageAsync(item, st, prog, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(item.DirectUrl) &&
                (item.NativeEngine == Douyin.EngineName || item.NativeEngine == Xinhua.EngineName ||
                 item.NativeEngine == Ear0.EngineName))
                return await DownloadNativeAsync(item, st, prog, ct).ConfigureAwait(false);
            return await DownloadWithYtDlpAsync(item, st, prog, ct).ConfigureAwait(false);
        }

        private static HttpClient CreateNativeHttp(AppSettings st, string userAgent, string referer)
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseCookies = false
            };
            ProxyResolver.ApplyProxy(handler, st);
            var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
            if (!string.IsNullOrEmpty(referer))
                http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", referer);
            return http;
        }

        /// <summary>原生直链下载（抖音 / 新华网 / 耳聆网）：直连无水印视频、文章内嵌 mp4 或耳聆网试听 MP3；视频类音频行先下视频再用 ffmpeg 转 mp3。</summary>
        private static async Task<string> DownloadNativeAsync(MediaItem item, AppSettings st, IProgress<DownloadProgress> prog, CancellationToken ct, bool proxyRetriedArg = false)
        {
            string saveDir = st.SavePath;
            try
            {
                Directory.CreateDirectory(saveDir);
            }
            catch (Exception ex)
            {
                throw new Exception("无法创建保存目录：" + saveDir + "（" + ex.Message + "）");
            }
            bool isEar0 = item.NativeEngine == Ear0.EngineName;
            bool audio = item.Kind == MediaKind.Audio;
            string baseName = UniqueBaseName(saveDir, SafeName(item.Title), delegate(string c)
            {
                if (isEar0) return File.Exists(Path.Combine(saveDir, c + ".mp3"));
                if (audio)
                    return File.Exists(Path.Combine(saveDir, c + "_音频.mp3")) ||
                           File.Exists(Path.Combine(saveDir, c + "_音频.mp4"));
                return File.Exists(Path.Combine(saveDir, c + ".mp4"));
            });
            string targetPath;
            if (isEar0)
                targetPath = Path.Combine(saveDir, baseName + ".mp3");
            else if (audio)
                targetPath = Path.Combine(saveDir, baseName + "_音频.mp4");
            else
                targetPath = Path.Combine(saveDir, baseName + ".mp4");

            bool isDouyin = item.NativeEngine == Douyin.EngineName;
            string nativeUa = isEar0 ? Ear0.DesktopUserAgent : (isDouyin ? Douyin.MobileUserAgent : Xinhua.DesktopUserAgent);
            string nativeReferer = isEar0
                ? "https://www.ear0.com/"
                : (isDouyin ? "https://www.douyin.com/" : (item.SourceUrl ?? ""));
            bool usesProxy = ProxyResolver.UsesProxy(st);
            bool proxyRetried = proxyRetriedArg;
            try
            {
                using (var http = CreateNativeHttp(st, nativeUa, nativeReferer))
                using (var req = new HttpRequestMessage(HttpMethod.Get, item.DirectUrl))
                using (var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                        throw new Exception((isEar0 ? "音频" : "视频") + "下载失败：HTTP " + (int)resp.StatusCode + "（直链可能已过期，请重新提取）");
                    long total = resp.Content.Headers.ContentLength ?? -1;
                    using (Stream src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        var buf = new byte[81920];
                        long done = 0;
                        int n;
                        var sw = Stopwatch.StartNew();
                        long lastReport = -1000;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            await fs.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                            done += n;
                            if (sw.ElapsedMilliseconds - lastReport >= 120 || (total > 0 && done >= total))
                            {
                                lastReport = sw.ElapsedMilliseconds;
                                prog.Report(new DownloadProgress
                                {
                                    Phase = "download", Downloaded = done, Total = total,
                                    Speed = done / Math.Max(0.05, sw.Elapsed.TotalSeconds)
                                });
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }
                throw;
            }
            catch (Exception) when (!proxyRetried && !isDouyin && usesProxy && !ct.IsCancellationRequested)
            {
                // 新华网 CDN 走本地代理时偶发流中断，回退直连重试一次
                try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }
                var direct = new AppSettings
                {
                    SavePath = st.SavePath, AutoDownload = st.AutoDownload, MaxConcurrent = st.MaxConcurrent,
                    YtDlpPath = st.YtDlpPath, FfmpegPath = st.FfmpegPath,
                    CookiesBrowser = st.CookiesBrowser, Proxy = "direct"
                };
                return await DownloadNativeAsync(item, direct, prog, ct, true).ConfigureAwait(false);
            }

            if (!audio || isEar0) return targetPath;

            string ff = YtDlp.FindFfmpeg(st);
            if (ff == null) return targetPath; // 无 ffmpeg 时保留 mp4（音轨已包含其中）
            prog.Report(new DownloadProgress { Phase = "processing", Status = "正在提取音频…" });
            string mp3Path = Path.Combine(saveDir, baseName + "_音频.mp3");
            try { if (File.Exists(mp3Path)) File.Delete(mp3Path); } catch { }
            string args = "-y -hide_banner -loglevel error -i " + YtDlp.Q(targetPath) +
                          " -vn -c:a libmp3lame -b:a 192k " + YtDlp.Q(mp3Path);
            ProcessRunner.RunResult r = await ProcessRunner.RunAsync(ff, args, null, null, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            if (r.ExitCode == 0 && File.Exists(mp3Path))
            {
                try { File.Delete(targetPath); } catch { }
                return mp3Path;
            }
            return targetPath; // 转码失败时退回 mp4
        }

        private static async Task<string> DownloadWithYtDlpAsync(MediaItem item, AppSettings st, IProgress<DownloadProgress> prog, CancellationToken ct)
        {
            string yt = YtDlp.FindYtDlp(st);
            if (yt == null) throw new Exception("未找到 yt-dlp.exe，请在「设置」中指定 yt-dlp 路径");
            string ff = YtDlp.FindFfmpeg(st);
            string saveDir = st.SavePath;
            try
            {
                Directory.CreateDirectory(saveDir);
            }
            catch (Exception ex)
            {
                throw new Exception("无法创建保存目录：" + saveDir + "（" + ex.Message + "）");
            }

            AppSettings useSt = st;
            bool cookieFailed = false;
            for (int attempt = 0; ; attempt++)
            {
                var a = new List<string>();
                a.Add("--newline"); a.Add("--no-warnings"); a.Add("--ignore-config"); a.Add("--encoding"); a.Add("utf-8");
                a.Add("--no-playlist");
                a.Add("--retries"); a.Add("10"); a.Add("--fragment-retries"); a.Add("10");
                YtDlp.AddCommonArgs(a, useSt, item.SourceUrl);
                if (ff != null) { a.Add("--ffmpeg-location"); a.Add(YtDlp.Q(ff)); }
                a.Add("--progress-template");
                a.Add(YtDlp.Q("download:SGPROG %(progress.downloaded_bytes)s %(progress.total_bytes)s %(progress.total_bytes_estimate)s %(progress.speed)s %(progress.eta)s"));
                a.Add("-P"); a.Add(YtDlp.Q(saveDir));
                // 同名文件已存在时在标题后追加 (1)、(2)…，避免第二次下载被当成已下载或覆盖
                string baseName = UniqueBaseName(saveDir, SafeName(item.Title, 80), delegate(string c)
                {
                    return item.Kind == MediaKind.Audio
                        ? HasFilePrefix(saveDir, c + "_音频.")
                        : HasFilePrefix(saveDir, c + ".");
                });
                string literalBase = EscapeYtDlpTemplate(baseName);
                // 音频使用独立命名，避免 -x 提取后删除与同名视频任务的输出文件互相踩踏
                string outTemplate = item.Kind == MediaKind.Audio
                    ? literalBase + "_音频.%(ext)s"
                    : literalBase + ".%(ext)s";
                a.Add("-o"); a.Add(YtDlp.Q(outTemplate));

                if (item.Kind == MediaKind.Audio)
                {
                    if (ff != null)
                    {
                        a.Add("-f"); a.Add("bestaudio/best");
                        a.Add("-x"); a.Add("--audio-format"); a.Add("mp3"); a.Add("--audio-quality"); a.Add("0");
                    }
                    else
                    {
                        a.Add("-f"); a.Add("bestaudio/best");
                    }
                }
                else
                {
                    string sel = item.SelectedFormat != null && !string.IsNullOrEmpty(item.SelectedFormat.Selector)
                        ? item.SelectedFormat.Selector : "bestvideo+bestaudio/best";
                    if (ff == null && sel.Contains("+")) sel = "best";
                    a.Add("-f"); a.Add(YtDlp.Q(sel));
                    if (ff != null) { a.Add("--merge-output-format"); a.Add("mp4"); }
                }
                a.Add(YtDlp.Q(item.SourceUrl));

                DateTime startTime = DateTime.Now.AddSeconds(-3);
                var errors = new List<string>();
                string outPath = null;

                Action<string> onLine = delegate(string line)
                {
                    if (line.StartsWith("SGPROG ", StringComparison.Ordinal))
                    {
                        string[] parts = line.Split(' ');
                        long dn = ParseLong(parts, 1);
                        long tot = ParseLong(parts, 2);
                        long est = ParseLong(parts, 3);
                        double sp = ParseDouble(parts, 4);
                        if (tot <= 0) tot = est;
                        if (prog != null) prog.Report(new DownloadProgress { Phase = "download", Downloaded = dn, Total = tot, Speed = sp > 0 ? sp : 0 });
                    }
                    else if (line.StartsWith("[Merger]", StringComparison.Ordinal) || line.Contains("Merging formats into"))
                    {
                        string q = ExtractQuotedPath(line);
                        if (q != null) outPath = q;
                        if (prog != null) prog.Report(new DownloadProgress { Phase = "processing", Status = "正在合并音视频…" });
                    }
                    else if (line.StartsWith("[ExtractAudio]", StringComparison.Ordinal))
                    {
                        if (prog != null) prog.Report(new DownloadProgress { Phase = "processing", Status = "正在提取音频…" });
                        const string dest = "[ExtractAudio] Destination:";
                        if (line.StartsWith(dest, StringComparison.Ordinal)) outPath = line.Substring(dest.Length).Trim().Trim('"');
                    }
                    else if (line.StartsWith("[VideoRemuxer]", StringComparison.Ordinal) || line.StartsWith("[VideoConvertor]", StringComparison.Ordinal) ||
                             line.StartsWith("[FixupM3u8]", StringComparison.Ordinal) || line.StartsWith("[FixupM4a]", StringComparison.Ordinal))
                    {
                        if (prog != null) prog.Report(new DownloadProgress { Phase = "processing", Status = "正在转换封装格式…" });
                    }
                    else if (line.Contains("has already been downloaded"))
                    {
                        int idx = line.IndexOf(" has already been downloaded", StringComparison.Ordinal);
                        if (line.StartsWith("[download] ", StringComparison.Ordinal) && idx > 11)
                            outPath = line.Substring(11, idx - 11).Trim();
                    }
                    else if (line.StartsWith("[download] Destination:", StringComparison.Ordinal))
                    {
                        outPath = line.Substring("[download] Destination:".Length).Trim();
                    }
                    else if (line.StartsWith("ERROR:", StringComparison.Ordinal))
                    {
                        lock (errors) errors.Add(line);
                    }
                };

                ProcessRunner.RunResult res = await ProcessRunner.RunAsync(yt, string.Join(" ", a), onLine, null, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                if (res.ExitCode != 0)
                {
                    string err;
                    lock (errors) err = errors.Count > 0 ? errors[errors.Count - 1] : (res.StdErr ?? "");
                    // 浏览器 Cookie 读取失败（占用/加密不兼容）时自动去掉 Cookie 重试一次
                    if (attempt == 0 && !string.IsNullOrEmpty(st.CookiesBrowser) && YtDlp.IsCookieReadError(err))
                    {
                        useSt = YtDlp.WithoutCookies(st);
                        cookieFailed = true;
                        continue;
                    }
                    string friendly = YtDlp.FriendlyError(err, st);
                    if (cookieFailed)
                        friendly = "读取浏览器 Cookie 失败（请先完全退出所选浏览器后重试）；" + friendly;
                    throw new Exception(friendly);
                }
                if (!string.IsNullOrEmpty(outPath) && File.Exists(outPath)) return outPath;
                string found = FindNewestOutput(saveDir, startTime, item.Kind);
                if (found != null) return found;
                return outPath ?? "";
            }
        }

        private static async Task<string> DownloadImageAsync(MediaItem item, AppSettings st, IProgress<DownloadProgress> prog, CancellationToken ct)
        {
            string saveDir = st.SavePath;
            try
            {
                Directory.CreateDirectory(saveDir);
            }
            catch (Exception ex)
            {
                throw new Exception("无法创建保存目录：" + saveDir + "（" + ex.Message + "）");
            }
            var imgHandler = new HttpClientHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            ProxyResolver.ApplyProxy(imgHandler, st);
            using (var http = new HttpClient(imgHandler) { Timeout = TimeSpan.FromSeconds(60) })
            {
                var req = new HttpRequestMessage(HttpMethod.Get, item.DirectUrl);
                string imgUa = item.NativeEngine == Douyin.EngineName
                    ? Douyin.MobileUserAgent
                    : (item.NativeEngine == Xinhua.EngineName
                        ? Xinhua.DesktopUserAgent
                        : "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36");
                req.Headers.TryAddWithoutValidation("User-Agent", imgUa);
                Uri refUri;
                if (Uri.TryCreate(item.SourceUrl, UriKind.Absolute, out refUri)) req.Headers.Referrer = refUri;
                using (HttpResponseMessage resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                        throw new Exception("图片下载失败：HTTP " + (int)resp.StatusCode);
                    long total = resp.Content.Headers.ContentLength ?? -1;
                    string ext = ExtFromContentType(resp.Content.Headers.ContentType != null ? resp.Content.Headers.ContentType.MediaType : null);
                    if (ext == null) ext = ExtFromUrl(item.DirectUrl);
                    if (ext == null) ext = "jpg";
                    string coverBase = UniqueBaseName(saveDir, SafeName(item.Title), delegate(string c)
                    {
                        return HasFilePrefix(saveDir, c + "_封面.");
                    });
                    string fileName = coverBase + "_封面." + ext;
                    string path = Path.Combine(saveDir, fileName);
                    using (Stream src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        var buf = new byte[81920];
                        long done = 0;
                        int n;
                        var sw = Stopwatch.StartNew();
                        long lastReport = -1000;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            await fs.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                            done += n;
                            if (sw.ElapsedMilliseconds - lastReport >= 120 || (total > 0 && done >= total))
                            {
                                lastReport = sw.ElapsedMilliseconds;
                                prog.Report(new DownloadProgress
                                {
                                    Phase = "download", Downloaded = done, Total = total,
                                    Speed = done / Math.Max(0.05, sw.Elapsed.TotalSeconds)
                                });
                            }
                        }
                    }
                    return path;
                }
            }
        }

        private static long ParseLong(string[] parts, int i)
        {
            long v;
            if (i < parts.Length && long.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return 0;
        }

        private static double ParseDouble(string[] parts, int i)
        {
            double v;
            if (i < parts.Length && double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return 0;
        }

        private static string ExtractQuotedPath(string line)
        {
            int a = line.IndexOf('"');
            int b = line.LastIndexOf('"');
            if (a >= 0 && b > a + 1) return line.Substring(a + 1, b - a - 1);
            return null;
        }

        private static string FindNewestOutput(string saveDir, DateTime since, MediaKind kind)
        {
            try
            {
                string best = null;
                DateTime bestTime = DateTime.MinValue;
                foreach (var f in Directory.GetFiles(saveDir))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".part" || ext == ".ytdl" || ext == ".tmp" || ext == ".temp") continue;
                    if (!ExtMatchesKind(ext, kind, f)) continue;
                    var t = File.GetLastWriteTime(f);
                    if (t < since) continue;
                    if (t > bestTime) { bestTime = t; best = f; }
                }
                return best;
            }
            catch
            {
                return null;
            }
        }

        private static bool ExtMatchesKind(string ext, MediaKind kind, string fullPath)
        {
            if (kind == MediaKind.Audio)
            {
                bool audioExt = ext == ".mp3" || ext == ".m4a" || ext == ".opus" || ext == ".wav" || ext == ".aac" || ext == ".flac" || ext == ".ogg";
                return audioExt && fullPath.IndexOf("_音频.", StringComparison.Ordinal) >= 0;
            }
            if (kind == MediaKind.Video)
            {
                bool videoExt = ext == ".mp4" || ext == ".mkv" || ext == ".webm" || ext == ".mov" || ext == ".flv" || ext == ".ts" || ext == ".avi";
                return videoExt && fullPath.IndexOf("_音频.", StringComparison.Ordinal) < 0;
            }
            return ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".webp" || ext == ".gif" || ext == ".avif";
        }

        private static string ExtFromContentType(string mediaType)
        {
            if (string.IsNullOrEmpty(mediaType)) return null;
            switch (mediaType.ToLowerInvariant())
            {
                case "image/jpeg":
                case "image/jpg": return "jpg";
                case "image/png": return "png";
                case "image/webp": return "webp";
                case "image/gif": return "gif";
                case "image/avif": return "avif";
                case "image/bmp": return "bmp";
                default: return null;
            }
        }

        private static string ExtFromUrl(string url)
        {
            try
            {
                string p = new Uri(url).AbsolutePath;
                string ext = Path.GetExtension(p).Trim('.').ToLowerInvariant();
                if (ext.Length >= 2 && ext.Length <= 5 && (ext == "jpg" || ext == "jpeg" || ext == "png" || ext == "webp" || ext == "gif" || ext == "avif" || ext == "bmp"))
                    return ext == "jpeg" ? "jpg" : ext;
            }
            catch { }
            return null;
        }

        public static string SafeName(string title)
        {
            return SafeName(title, 60);
        }

        public static string SafeName(string title, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(title)) title = "未命名";
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (char c in title) sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            string s = sb.ToString().Trim().TrimEnd('.');
            if (s.Length > maxLength) s = s.Substring(0, maxLength).Trim();
            return s.Length == 0 ? "未命名" : s;
        }

        /// <summary>同名输出已存在时，依次尝试 “标题 (1)”“标题 (2)”…。</summary>
        private static string UniqueBaseName(string dir, string baseName, Func<string, bool> exists)
        {
            string candidate = baseName;
            for (int i = 1; exists(candidate); i++)
                candidate = baseName + " (" + i + ")";
            return candidate;
        }

        private static bool HasFilePrefix(string dir, string prefix)
        {
            try
            {
                foreach (string path in Directory.EnumerateFiles(dir))
                {
                    if (Path.GetFileName(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static string EscapeYtDlpTemplate(string value)
        {
            return (value ?? "").Replace("%", "%%");
        }
    }
}