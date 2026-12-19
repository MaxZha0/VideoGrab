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
    /// 新华网原生解析：yt-dlp 没有 news.cn / xinhuanet.com 的专用提取器，通用提取器也识别不出页面里的视频。
    /// 新华网图文/视频稿正文里会用 &lt;span class="pageVideo" video_src="..."&gt; 内嵌 mp4 地址，
    /// 这里直接抓取文章页解析 video_src、标题与封面，再由 Downloader 走原生直链下载。
    /// </summary>
    internal static class Xinhua
    {
        public const string EngineName = "xinhua";

        public const string DesktopUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36";

        private static readonly Regex ExternalVideo = new Regex(
            @"<span[^>]*class=[""'][^""']*pageVideo[^""']*[""'][^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex VideoTag = new Regex(
            @"<(?:video|source)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex TitleSpan = new Regex(
            @"<span[^>]*class=[""'][^""']*\btitle\b[^""']*[""'][^>]*>(.*?)</span>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        private static readonly Regex TitleH1 = new Regex(
            @"<h1[^>]*>(.*?)</h1>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        private static readonly Regex TitleTag = new Regex(
            @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        private static readonly Regex ContentIdMeta = new Regex(
            @"<meta[^>]+name=[""']contentid[""'][^>]+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool IsXinhuaUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri u;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out u)) return false;
            string host = u.Host.ToLowerInvariant();
            return host == "news.cn" || host.EndsWith(".news.cn") ||
                   host == "xinhuanet.com" || host.EndsWith(".xinhuanet.com");
        }

        private class VideoHit
        {
            public string Url;
            public int Width;
            public int Height;
            public string Poster;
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
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            return client;
        }

        public static async Task<List<MediaItem>> ResolveAsync(string url, AppSettings st, CancellationToken ct)
        {
            string html;
            try
            {
                using (var http = CreateClient(st, TimeSpan.FromSeconds(25)))
                using (var resp = await http.GetAsync(url, ct).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                        throw new ExtractException("新华网页面访问失败：HTTP " + (int)resp.StatusCode + "，请稍后重试或在「设置」中配置代理");
                    html = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (ExtractException) { throw; }
            catch (Exception)
            {
                throw new ExtractException(!ProxyResolver.UsesProxy(st)
                    ? "网络连接失败：新华网页面无法访问，可在「设置」中配置代理后重试"
                    : "网络连接失败：请检查当前代理是否可用");
            }

            List<VideoHit> hits = FindVideos(html);
            if (hits.Count == 0)
                throw new ExtractException("该新华网页面未找到可下载的视频");

            string title = ExtractTitle(html);
            if (string.IsNullOrWhiteSpace(title)) title = "新华网视频";
            string contentId = "";
            Match cm = ContentIdMeta.Match(html);
            if (cm.Success) contentId = cm.Groups[1].Value.Trim();
            if (contentId.Length == 0)
            {
                // 用视频地址最后一段作为编号，保证输出文件名有区分度
                try { contentId = System.IO.Path.GetFileNameWithoutExtension(new Uri(hits[0].Url).AbsolutePath); } catch { contentId = ""; }
                if (contentId.Length > 24) contentId = contentId.Substring(0, 24);
            }

            var list = new List<MediaItem>();
            int index = 0;
            foreach (VideoHit hit in hits)
            {
                index++;
                string itemTitle = hits.Count > 1 ? title + "（视频" + index + "）" : title;
                string label = hit.Height > 0 ? FormatLabel(hit.Height) : "原始画质";
                var opt = new FormatOption { Label = label, Selector = "best", Height = hit.Height };
                list.Add(new MediaItem
                {
                    SourceUrl = url, DirectUrl = hit.Url, Title = itemTitle, Kind = MediaKind.Video,
                    Formats = new List<FormatOption> { opt }, SelectedFormat = opt,
                    NativeEngine = EngineName, NativeId = contentId
                });
                list.Add(new MediaItem
                {
                    SourceUrl = url, DirectUrl = hit.Url, Title = itemTitle, Kind = MediaKind.Audio,
                    NativeEngine = EngineName, NativeId = contentId
                });
                if (index == 1 && !string.IsNullOrEmpty(hit.Poster) &&
                    hit.Poster.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(new MediaItem
                    {
                        SourceUrl = url, DirectUrl = hit.Poster, Title = itemTitle, Kind = MediaKind.Image,
                        NativeEngine = EngineName, NativeId = contentId
                    });
                }
            }
            return list;
        }

        private static List<VideoHit> FindVideos(string html)
        {
            var hits = new List<VideoHit>();
            if (string.IsNullOrEmpty(html)) return hits;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Match m in ExternalVideo.Matches(html))
            {
                string tag = m.Value;
                string src = Attr(tag, "video_src");
                if (string.IsNullOrEmpty(src)) src = Attr(tag, "src");
                src = NormalizeUrl(src);
                if (src == null || !seen.Add(src)) continue;
                var hit = new VideoHit
                {
                    Url = src,
                    Width = ParseInt(Attr(tag, "video_width")),
                    Height = ParseInt(Attr(tag, "video_height")),
                    Poster = NormalizeUrl(Attr(tag, "poster"))
                };
                hits.Add(hit);
            }

            if (hits.Count == 0)
            {
                foreach (Match m in VideoTag.Matches(html))
                {
                    string tag = m.Value;
                    string src = Attr(tag, "src");
                    if (string.IsNullOrEmpty(src) && tag.StartsWith("<video", StringComparison.OrdinalIgnoreCase))
                        src = Attr(tag, "video_src");
                    src = NormalizeUrl(src);
                    if (src == null || !IsVideoUrl(src) || !seen.Add(src)) continue;
                    hits.Add(new VideoHit
                    {
                        Url = src,
                        Width = ParseInt(Attr(tag, "video_width")),
                        Height = ParseInt(Attr(tag, "video_height")),
                        Poster = NormalizeUrl(Attr(tag, "poster"))
                    });
                }
            }
            return hits;
        }

        private static string ExtractTitle(string html)
        {
            if (string.IsNullOrEmpty(html)) return null;
            Match m = TitleSpan.Match(html);
            if (m.Success)
            {
                string t = CleanText(m.Groups[1].Value);
                if (t.Length > 0) return t;
            }
            m = TitleH1.Match(html);
            if (m.Success)
            {
                string t = CleanText(m.Groups[1].Value);
                if (t.Length > 0) return t;
            }
            m = TitleTag.Match(html);
            if (m.Success)
            {
                string t = CleanText(m.Groups[1].Value);
                t = Regex.Replace(t, @"[-_|—]\s*新华网.*$", "").Trim();
                if (t.Length > 0) return t;
            }
            return null;
        }

        private static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"<[^>]+>", "");
            s = WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"\s+", " ").Trim();
            if (s.Length > 120) s = s.Substring(0, 120).Trim();
            return s;
        }

        private static string Attr(string tag, string name)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            Match m = Regex.Match(tag, "\\b" + Regex.Escape(name) + @"\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            string v = m.Groups[1].Success ? m.Groups[1].Value : (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value);
            return WebUtility.HtmlDecode(v).Trim();
        }

        private static string NormalizeUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = WebUtility.HtmlDecode(raw).Trim().Trim('"', '\'');
            if (s.StartsWith("//", StringComparison.Ordinal)) s = "https:" + s;
            if (!s.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
            return s;
        }

        private static bool IsVideoUrl(string url)
        {
            string u = url.ToLowerInvariant();
            return u.Contains(".mp4") || u.Contains(".m3u8") || u.Contains(".flv") || u.Contains(".mov");
        }

        private static int ParseInt(string s)
        {
            int v;
            if (int.TryParse((s ?? "").Trim(), out v) && v > 0) return v;
            return 0;
        }

        private static string FormatLabel(int h)
        {
            if (h >= 4320) return "8K-MP4";
            if (h >= 2160) return "4K-MP4";
            if (h >= 1440) return "2K-MP4";
            return h + "p-MP4";
        }
    }
}