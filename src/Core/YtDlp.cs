using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VideoGrab.Core
{
    /// <summary>带取消能力的进程执行器：逐行回调 stdout / stderr，取消时结束整个进程树。</summary>
    internal static class ProcessRunner
    {
        public sealed class RunResult
        {
            public int ExitCode;
            public string StdOut;
            public string StdErr;
            public bool Canceled;
        }

        public static async Task<RunResult> RunAsync(string exe, string args, Action<string> onLine, Action<string> onErrLine, CancellationToken ct)
        {
            var sbOut = new StringBuilder();
            var sbErr = new StringBuilder();
            int exit = -1;
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory
            };
            try
            {
                using (var proc = new Process { StartInfo = psi, EnableRaisingEvents = true })
                {
                    var exited = new TaskCompletionSource<int>();
                    proc.Exited += delegate
                    {
                        try { exited.TrySetResult(proc.ExitCode); }
                        catch { exited.TrySetResult(-1); }
                    };
                    proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        lock (sbOut) sbOut.AppendLine(e.Data);
                        if (onLine != null) { try { onLine(e.Data); } catch { } }
                    };
                    proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        lock (sbErr) sbErr.AppendLine(e.Data);
                        if (onErrLine != null) { try { onErrLine(e.Data); } catch { } }
                    };
                    if (!proc.Start()) throw new Exception("无法启动进程：" + exe);
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    var canceledSignal = new TaskCompletionSource<bool>();
                    using (ct.Register(delegate { canceledSignal.TrySetResult(true); }))
                    {
                        await Task.WhenAny(exited.Task, canceledSignal.Task).ConfigureAwait(false);
                    }
                    if (exited.Task.IsCompleted)
                    {
                        exit = exited.Task.Result;
                        try { proc.WaitForExit(); } catch { } // 等待异步输出回调刷完
                    }
                    else
                    {
                        KillTree(proc);
                        try { proc.WaitForExit(2000); } catch { }
                        exit = -1;
                    }
                }
            }
            catch (Exception ex)
            {
                sbErr.AppendLine("ERROR: " + ex.Message);
                exit = -1;
            }
            string o, er;
            lock (sbOut) o = sbOut.ToString();
            lock (sbErr) er = sbErr.ToString();
            return new RunResult { ExitCode = exit, StdOut = o, StdErr = er, Canceled = ct.IsCancellationRequested };
        }

        public static void KillTree(Process proc)
        {
            try { if (proc.HasExited) return; } catch { }
            try
            {
                using (var k = Process.Start(new ProcessStartInfo("taskkill", "/PID " + proc.Id + " /T /F")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                }))
                {
                    if (k != null) k.WaitForExit(1500);
                }
            }
            catch { }
            try { if (!proc.HasExited) proc.Kill(); } catch { }
        }
    }

    /// <summary>yt-dlp 后端：定位可执行文件、解析链接元数据、把错误信息转成中文提示。</summary>
    internal static class YtDlp
    {
        public static string Q(string s)
        {
            if (s == null) s = "";
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        public static string FindYtDlp(AppSettings st)
        {
            if (!string.IsNullOrWhiteSpace(st.YtDlpPath) && File.Exists(st.YtDlpPath.Trim().Trim('"'))) return st.YtDlpPath.Trim().Trim('"');
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] cands =
            {
                Path.Combine(baseDir, "tools", "yt-dlp.exe"),
                Path.Combine(baseDir, "yt-dlp.exe"),
                Path.Combine(baseDir, "..", "tools", "yt-dlp.exe"),
                Path.Combine(baseDir, "..", "..", "..", "..", "tools", "yt-dlp.exe")
            };
            foreach (var c in cands)
            {
                try { if (File.Exists(c)) return Path.GetFullPath(c); } catch { }
            }
            return FindInPath("yt-dlp.exe");
        }

        public static string FindFfmpeg(AppSettings st)
        {
            if (!string.IsNullOrWhiteSpace(st.FfmpegPath) && File.Exists(st.FfmpegPath.Trim().Trim('"'))) return st.FfmpegPath.Trim().Trim('"');
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] cands =
            {
                Path.Combine(baseDir, "tools", "ffmpeg.exe"),
                Path.Combine(baseDir, "ffmpeg.exe"),
                Path.Combine(baseDir, "..", "tools", "ffmpeg.exe")
            };
            foreach (var c in cands)
            {
                try { if (File.Exists(c)) return Path.GetFullPath(c); } catch { }
            }
            return FindInPath("ffmpeg.exe");
        }

        private static string FindInPath(string exeName)
        {
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var raw in path.Split(';'))
                {
                    string dir = raw.Trim().Trim('"');
                    if (dir.Length == 0) continue;
                    try
                    {
                        string full = Path.Combine(dir, exeName);
                        if (File.Exists(full)) return full;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        public static bool IsBilibiliUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            try
            {
                string host = new Uri(url).Host.ToLowerInvariant();
                return host == "bilibili.com" || host.EndsWith(".bilibili.com") ||
                       host == "b23.tv" || host.EndsWith(".b23.tv");
            }
            catch
            {
                return url.IndexOf("bilibili.com", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       url.IndexOf("b23.tv", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        public static void AddCommonArgs(List<string> a, AppSettings st, string url = null)
        {
            if (!string.IsNullOrEmpty(st.CookiesBrowser))
            {
                a.Add("--cookies-from-browser");
                a.Add(Q(st.CookiesBrowser));
            }
            // 代理留空时默认走系统代理，但 B 站会因代理出口 IP 返回 HTTP 412，自动模式下改为直连
            bool autoProxy = string.IsNullOrWhiteSpace(st.Proxy);
            if (autoProxy && IsBilibiliUrl(url))
            {
                a.Add("--proxy");
                a.Add(Q(""));
                return;
            }
            string proxy = ProxyResolver.GetEffectiveProxy(st);
            if (!string.IsNullOrEmpty(proxy))
            {
                a.Add("--proxy");
                a.Add(Q(proxy));
            }
            else if (ProxyResolver.IsDirect(st))
            {
                // 明确要求直连时传空代理，避免环境变量或系统代理被 yt-dlp 继承
                a.Add("--proxy");
                a.Add(Q(""));
            }
        }

        /// <summary>是否属于浏览器 Cookie 无法读取（浏览器占用数据库、加密不兼容、未找到 Cookie 库等）。</summary>
        public static bool IsCookieReadError(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            string l = raw.ToLowerInvariant();
            if (l.Contains("could not copy") && l.Contains("cookie")) return true;
            if (l.Contains("failed to decrypt") && (l.Contains("dpapi") || l.Contains("cookie"))) return true;
            if (l.Contains("could not find") && l.Contains("cookies database")) return true;
            if (l.Contains("unable to open database") && l.Contains("cookie")) return true;
            if (l.Contains("failed to read") && l.Contains("cookies")) return true;
            if (l.Contains("cookie database") && (l.Contains("permission") || l.Contains("locked") || l.Contains("denied"))) return true;
            return false;
        }

        public static AppSettings WithoutCookies(AppSettings st)
        {
            var s = new AppSettings
            {
                SavePath = st.SavePath,
                AutoDownload = st.AutoDownload,
                MaxConcurrent = st.MaxConcurrent,
                YtDlpPath = st.YtDlpPath,
                FfmpegPath = st.FfmpegPath,
                Proxy = st.Proxy,
                CookiesBrowser = ""
            };
            return s;
        }

        public static async Task<List<MediaItem>> ExtractAsync(string url, AppSettings st, CancellationToken ct)
        {
            // 抖音改走原生解析（移动端分享页），yt-dlp 的抖音提取器无浏览器 Cookie 时会直接失败
            if (Douyin.IsDouyinUrl(url))
            {
                return await Douyin.ResolveAsync(url, st, ct).ConfigureAwait(false);
            }
            // 新华网没有 yt-dlp 专用提取器，走原生解析
            if (Xinhua.IsXinhuaUrl(url))
            {
                return await Xinhua.ResolveAsync(url, st, ct).ConfigureAwait(false);
            }
            // 耳聆网页面有加速乐安全检查，yt-dlp 会被 521 拦截；原生解析只取试听 MP3
            if (Ear0.IsEar0Url(url))
            {
                return await Ear0.ResolveAsync(url, st, ct).ConfigureAwait(false);
            }
            // 小红书：/discovery/item/ 与 xhslink 短链统一转成 yt-dlp 能识别的 /explore/<id>
            if (Xiaohongshu.IsXhsUrl(url))
            {
                url = await Xiaohongshu.NormalizeAsync(url, st, ct).ConfigureAwait(false);
            }
            string yt = FindYtDlp(st);
            if (yt == null) throw new ExtractException("未找到 yt-dlp.exe，请在「设置」中指定其路径");
            string ff = FindFfmpeg(st);
            AppSettings useSt = st;
            bool cookieFailed = false;
            for (int attempt = 0; ; attempt++)
            {
                var a = new List<string>
                {
                    "-J", "--no-warnings", "--ignore-config", "--encoding", "utf-8",
                    "--flat-playlist", "--playlist-end", "100", "--socket-timeout", "20", "--retries", "3"
                };
                AddCommonArgs(a, useSt, url);
                a.Add(Q(url));

                var errLines = new List<string>();
                ProcessRunner.RunResult res;
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(120));
                    res = await ProcessRunner.RunAsync(yt, string.Join(" ", a), null,
                        delegate(string l) { if (l.StartsWith("ERROR:")) { lock (errLines) errLines.Add(l); } }, timeout.Token).ConfigureAwait(false);
                }
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                if (res.Canceled) throw new ExtractException("解析超时，请检查网络或代理设置");
                if (res.ExitCode != 0 || string.IsNullOrWhiteSpace(res.StdOut))
                {
                    string err = errLines.Count > 0 ? errLines[errLines.Count - 1] : res.StdErr;
                    if (string.IsNullOrWhiteSpace(err)) err = "解析失败（yt-dlp 未返回内容）";
                    // 浏览器正在运行 / 加密不兼容导致 Cookie 读不到时，自动不带 Cookie 重试一次，公共内容仍可正常解析
                    if (attempt == 0 && !string.IsNullOrEmpty(st.CookiesBrowser) && IsCookieReadError(err))
                    {
                        useSt = WithoutCookies(st);
                        cookieFailed = true;
                        continue;
                    }
                    string friendly = FriendlyError(err, st);
                    if (cookieFailed)
                        friendly = "读取浏览器 Cookie 失败（请先完全退出所选浏览器后重试）；" + friendly;
                    throw new ExtractException(friendly);
                }
                try
                {
                    return MediaBuilder.BuildFromJson(res.StdOut, url, ff != null);
                }
                catch (ExtractException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new ExtractException("解析返回数据失败：" + ex.Message);
                }
            }
        }

        public static string FriendlyError(string raw, AppSettings st)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "操作失败（未返回错误信息）";
            string r = raw.Trim();
            string lower = r.ToLowerInvariant();
            if (lower.Contains("unsupported url")) return "不支持的链接：yt-dlp 无法识别该站点或内容类型";
            if (IsCookieReadError(r))
                return "读取浏览器 Cookie 失败：请先完全退出所选浏览器（关闭所有后台进程）后重试，或改用其他浏览器";
            if (lower.Contains("no video formats found") || lower.Contains("no formats found"))
                return "该作品没有可下载的视频（可能是图文笔记或纯图片内容）";
            if (lower.Contains("unable to download api page") || lower.Contains("connection") || lower.Contains("timed out") ||
                lower.Contains("getaddrinfo") || lower.Contains("ssl") || lower.Contains("network") || lower.Contains("connectionreset"))
            {
                return ProxyResolver.UsesProxy(st)
                    ? "网络连接失败：请检查当前代理是否可用（可在「设置」中修改代理或填 direct 直连）"
                    : "网络连接失败：该站点在当前网络不可访问，可在「设置」中配置代理后重试";
            }
            if (lower.Contains("sign in") || lower.Contains("login required") || lower.Contains("log in") ||
                lower.Contains("cookies") || lower.Contains("not a bot") || lower.Contains("authentication"))
                return "该内容需要登录验证：请在「设置」中配置浏览器 Cookie 后重试";
            if (lower.Contains("private video") || lower.Contains("this video is private")) return "该视频为私密内容，无法下载";
            if (lower.Contains("requested format is not available") || lower.Contains("requested format not available"))
                return "所选清晰度不可用，请点击类型列的清晰度按钮切换其他清晰度";
            if (lower.Contains("drm")) return "该内容受 DRM 版权保护，无法下载";
            if (lower.Contains("live event will begin") || lower.Contains("premieres in")) return "直播或首播尚未开始，请稍后再试";
            if (lower.Contains("members-only") || lower.Contains("only available for registered users")) return "该内容仅登录用户/会员可见，请在「设置」中配置已登录的浏览器 Cookie";
            if (lower.Contains("not available in your country") || lower.Contains("geo restrict")) return "该内容存在地区限制，当前网络无法访问";
            if (lower.Contains("unavailable") || lower.Contains("has been removed") || lower.Contains("does not exist") || lower.Contains("deleted"))
                return "内容不存在、已删除或当前地区不可用";
            string msg = r;
            int idx = msg.IndexOf("ERROR:", StringComparison.Ordinal);
            if (idx >= 0) msg = msg.Substring(idx + 6).Trim();
            if (msg.Length > 220) msg = msg.Substring(0, 220) + "…";
            return msg;
        }
    }
}