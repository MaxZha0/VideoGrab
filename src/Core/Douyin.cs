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
    /// 抖音原生解析：yt-dlp 的抖音提取器需要浏览器新鲜 Cookie 才能访问详情接口，
    /// 这里改用移动端分享页（iesdouyin.com/share/video/&lt;id&gt;/）内嵌的 _ROUTER_DATA JSON，
    /// 无需登录即可拿到视频直链、封面与标题，再由 Downloader 直接 HTTP 下载。
    /// </summary>
    internal static class Douyin
    {
        public const string MobileUserAgent =
            "Mozilla/5.0 (iPhone; CPU iPhone OS 17_2 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.2 Mobile/15E148 Safari/604.1";

        public const string EngineName = "douyin";

        private static readonly Regex IdInVideo = new Regex(@"/video/(\d{8,})", RegexOptions.Compiled);
        private static readonly Regex IdInShare = new Regex(@"/(?:share/)?video/(\d{8,})", RegexOptions.Compiled);
        private static readonly Regex IdInNote = new Regex(@"/(?:note|explore)/(\d{8,}|[0-9a-fA-F]{24})", RegexOptions.Compiled);
        private static readonly Regex IdInModal = new Regex(@"[?&]modal_id=(\d{8,})", RegexOptions.Compiled);
        private static readonly Regex IdInAweme = new Regex(@"[?&]aweme_id=(\d{8,})", RegexOptions.Compiled);

        public static bool IsDouyinUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri u;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out u)) return false;
            string host = u.Host.ToLowerInvariant();
            return host == "douyin.com" || host.EndsWith(".douyin.com") ||
                   host == "iesdouyin.com" || host.EndsWith(".iesdouyin.com");
        }

        private static string ExtractIdFromUrl(string url)
        {
            foreach (var rx in new[] { IdInModal, IdInAweme, IdInShare, IdInVideo, IdInNote })
            {
                Match m = rx.Match(url);
                if (m.Success) return m.Groups[1].Value;
            }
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
            ConfigureHeaders(client);
            return client;
        }

        private static void ConfigureHeaders(HttpClient client)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", MobileUserAgent);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
        }

        private static async Task<string> ResolveAwemeIdAsync(string url, AppSettings st, CancellationToken ct)
        {
            string id = ExtractIdFromUrl(url);
            if (!string.IsNullOrEmpty(id)) return id;

            // v.douyin.com 短链：跟随跳转拿最终地址里的视频编号
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return null;
            if (!u.Host.EndsWith("douyin.com", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                using (var http = CreateClient(st, TimeSpan.FromSeconds(25)))
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                using (var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    string finalUrl = resp.RequestMessage != null && resp.RequestMessage.RequestUri != null
                        ? resp.RequestMessage.RequestUri.AbsoluteUri
                        : "";
                    id = ExtractIdFromUrl(finalUrl);
                    if (!string.IsNullOrEmpty(id)) return id;
                    if (resp.IsSuccessStatusCode)
                    {
                        string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        Match mm = Regex.Match(body ?? "", @"(?:aweme_id|modal_id|video_id)[""':=\s]+(\d{8,})");
                        if (mm.Success) return mm.Groups[1].Value;
                        Match m2 = Regex.Match(body ?? "", @"/video/(\d{8,})");
                        if (m2.Success) return m2.Groups[1].Value;
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { }
            return null;
        }

        public static async Task<List<MediaItem>> ResolveAsync(string url, AppSettings st, CancellationToken ct)
        {
            string id;
            try
            {
                id = await ResolveAwemeIdAsync(url, st, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                throw new ExtractException("抖音短链解析失败：" + ex.Message);
            }
            if (string.IsNullOrEmpty(id))
                throw new ExtractException("无法从链接中识别抖音视频编号，请粘贴单个视频链接（douyin.com/video/… 或 v.douyin.com 短链）");

            string pageUrl = "https://www.douyin.com/video/" + id;
            string shareUrl = "https://www.iesdouyin.com/share/video/" + id + "/";
            string html;
            try
            {
                using (var http = CreateClient(st, TimeSpan.FromSeconds(25)))
                using (var resp = await http.GetAsync(shareUrl, ct).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                        throw new ExtractException("抖音页面访问失败：HTTP " + (int)resp.StatusCode + "，请稍后重试或在「设置」中配置代理");
                    html = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (ExtractException) { throw; }
            catch (Exception)
            {
                throw new ExtractException(!ProxyResolver.UsesProxy(st)
                    ? "网络连接失败：抖音页面无法访问，可在「设置」中配置代理后重试"
                    : "网络连接失败：请检查当前代理是否可用");
            }

            IDictionary<string, object> root = ParseRouterData(html);
            if (root == null)
                throw new ExtractException("抖音页面解析失败：未找到视频数据（可能已删除、设为私密或页面改版）");

            IDictionary<string, object> item = FindItem(root);
            if (item == null)
                throw new ExtractException("内容不存在、已删除或当前地区不可用");

            object[] images = MiniJson.GetArr(item, "images");
            bool isImagePost = images != null && images.Length > 0;
            IDictionary<string, object> video = MiniJson.GetObj(item, "video");
            string playUrl = FirstUrl(MiniJson.Get(video, "play_addr"));
            if (string.IsNullOrEmpty(playUrl) || (isImagePost && MiniJson.Get(item, "video") == null))
                throw new ExtractException("该链接为图文作品，当前只支持下载抖音视频");

            // playwm 带水印，换成 play 为无水印直链
            playUrl = playUrl.Replace("/playwm/", "/play/");

            string desc = (MiniJson.GetStr(item, "desc") ?? "").Trim();
            desc = Regex.Replace(desc, @"\s+", " ");
            if (desc.Length > 120) desc = desc.Substring(0, 120).Trim();
            if (desc.Length == 0) desc = "抖音视频_" + id;

            int height = MiniJson.AsInt(MiniJson.Get(video, "height"), 0);

            string cover = FirstUrl(MiniJson.Get(video, "cover"));
            if (string.IsNullOrEmpty(cover))
            {
                IDictionary<string, object> author = MiniJson.GetObj(item, "author");
                cover = FirstUrl(MiniJson.Get(author, "avatar_thumb"));
            }

            var opt = new FormatOption { Label = "原始画质", Selector = "best", Height = height };
            var list = new List<MediaItem>
            {
                new MediaItem
                {
                    SourceUrl = pageUrl, DirectUrl = playUrl, Title = desc, Kind = MediaKind.Video,
                    Formats = new List<FormatOption> { opt }, SelectedFormat = opt,
                    NativeEngine = EngineName, NativeId = id
                },
                new MediaItem
                {
                    SourceUrl = pageUrl, DirectUrl = playUrl, Title = desc, Kind = MediaKind.Audio,
                    NativeEngine = EngineName, NativeId = id
                }
            };
            if (!string.IsNullOrEmpty(cover) && cover.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new MediaItem
                {
                    SourceUrl = pageUrl, DirectUrl = cover, Title = desc, Kind = MediaKind.Image,
                    NativeEngine = EngineName, NativeId = id
                });
            }
            return list;
        }

        private static string FirstUrl(object addr)
        {
            object[] arr = MiniJson.GetArr(MiniJson.AsObj(addr), "url_list");
            if (arr == null) return null;
            foreach (object t in arr)
            {
                string s = t as string;
                if (!string.IsNullOrEmpty(s)) return s;
            }
            return null;
        }

        private static IDictionary<string, object> ParseRouterData(string html)
        {
            if (string.IsNullOrEmpty(html)) return null;
            int idx = html.IndexOf("_ROUTER_DATA", StringComparison.Ordinal);
            if (idx < 0) return null;
            int eq = html.IndexOf('=', idx);
            if (eq < 0 || eq - idx > 40) return null;
            int end = html.IndexOf("</script>", eq, StringComparison.OrdinalIgnoreCase);
            if (end < 0) return null;
            string json = html.Substring(eq + 1, end - eq - 1).Trim().TrimEnd(';').Trim();
            if (!json.StartsWith("{", StringComparison.Ordinal)) return null;
            try { return MiniJson.AsObj(MiniJson.Parse(json)); }
            catch { return null; }
        }

        private static IDictionary<string, object> FindItem(IDictionary<string, object> root)
        {
            IDictionary<string, object> loader = MiniJson.GetObj(root, "loaderData");
            if (loader == null) return null;
            foreach (KeyValuePair<string, object> prop in loader)
            {
                IDictionary<string, object> page = MiniJson.AsObj(prop.Value);
                if (page == null) continue;
                IDictionary<string, object> vi = MiniJson.GetObj(page, "videoInfoRes");
                if (vi == null) continue;
                object[] list = MiniJson.GetArr(vi, "item_list");
                if (list != null && list.Length > 0)
                {
                    IDictionary<string, object> first = MiniJson.AsObj(list[0]);
                    if (first != null) return first;
                }
            }
            return null;
        }
    }
}