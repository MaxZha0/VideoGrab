using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VideoGrab.Core
{
    /// <summary>
    /// 耳聆网原生解析（试听音质）：站点页面有加速乐浏览器安全检查，yt-dlp 通用提取器会被 521 拦截。
    /// 这里只从链接中提取 soundid，直接拼接耳聆网 CDN 的试听 MP3 地址并交给 Downloader 直链下载；
    /// 原始 WAV 需要登录账号，当前不处理。页面能正常访问时会顺带读取标题，否则使用编号兜底命名。
    /// </summary>
    internal static class Ear0
    {
        public const string EngineName = "ear0";

        public const string DesktopUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36";

        private const string PreviewBase = "https://down.ear0.com:3321/index/preview?soundid=";

        private static readonly Regex IdInPath = new Regex(@"/soundid-(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex IdInQuery = new Regex(@"[?&]soundid=(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex TitleTag = new Regex(
            @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        public static bool IsEar0Url(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri u;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out u)) return false;
            string host = u.Host.ToLowerInvariant();
            return host == "ear0.com" || host.EndsWith(".ear0.com");
        }

        public static string ExtractSoundId(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            Match m = IdInPath.Match(url);
            if (m.Success) return m.Groups[1].Value;
            m = IdInQuery.Match(url);
            if (m.Success) return m.Groups[1].Value;
            return null;
        }

        private static HttpClient CreateClient(AppSettings st, TimeSpan timeout)
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseCookies = false
            };
            ProxyResolver.ApplyProxy(handler, st);
            var client = new HttpClient(handler) { Timeout = timeout };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", DesktopUserAgent);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            return client;
        }

        public static async Task<List<MediaItem>> ResolveAsync(string url, AppSettings st, CancellationToken ct)
        {
            string id = ExtractSoundId(url);
            if (string.IsNullOrEmpty(id))
                throw new ExtractException("无法从链接中识别耳聆网声音编号，请粘贴 soundid-… 的页面链接");

            string previewUrl = PreviewBase + id + "&type=mp3";
            try
            {
                using (var http = CreateClient(st, TimeSpan.FromSeconds(20)))
                using (var req = new HttpRequestMessage(HttpMethod.Head, previewUrl))
                using (var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    if ((int)resp.StatusCode == 404)
                        throw new ExtractException("未找到该耳聆网音效（可能已删除或编号无效）");
                    if (!resp.IsSuccessStatusCode)
                        throw new ExtractException("耳聆网音频服务访问失败：HTTP " + (int)resp.StatusCode + "，请稍后重试");
                }
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                throw new ExtractException("耳聆网音频服务连接超时，请检查网络或代理设置");
            }
            catch (ExtractException) { throw; }
            catch (Exception)
            {
                throw new ExtractException(!ProxyResolver.UsesProxy(st)
                    ? "网络连接失败：耳聆网音频服务无法访问，可在「设置」中配置代理后重试"
                    : "网络连接失败：请检查当前代理是否可用");
            }

            string pageUrl = "https://www.ear0.com/sound/show/soundid-" + id;
            string title = await TryGetTitleAsync(pageUrl, st, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(title)) title = "耳聆网音效";

            return new List<MediaItem>
            {
                new MediaItem
                {
                    SourceUrl = pageUrl,
                    DirectUrl = previewUrl,
                    Title = title,
                    Kind = MediaKind.Audio,
                    NativeEngine = EngineName,
                    NativeId = id
                }
            };
        }

        /// <summary>尝试读取页面标题；页面被安全检查拦截或超时都静默回退，不影响试听下载。</summary>
        private static async Task<string> TryGetTitleAsync(string pageUrl, AppSettings st, CancellationToken ct)
        {
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(6));
                    using (var http = CreateClient(st, TimeSpan.FromSeconds(6)))
                    using (var resp = await http.GetAsync(pageUrl, timeout.Token).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) return null;
                        string html = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        Match m = TitleTag.Match(html ?? "");
                        if (!m.Success) return null;
                        string title = WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, @"<[^>]+>", ""));
                        title = Regex.Replace(title, @"\s+", " ").Trim();
                        title = Regex.Replace(title, @"\s*[-_|—]\s*耳聆网.*$", "").Trim();
                        title = Regex.Replace(title, @"\s*[-_|—]\s*声音\s*[-_|—].*$", "").Trim();
                        if (title.Length > 120) title = title.Substring(0, 120).Trim();
                        return title;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return null;
            }
            catch
            {
                return null;
            }
        }
    }
}