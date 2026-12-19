using System;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VideoGrab.Core
{
    /// <summary>
    /// 小红书链接规范化：yt-dlp 只认 /explore/&lt;id&gt; 形式的地址，
    /// 把 /discovery/item/&lt;id&gt;、xhslink.com 短链统一转成 explore 地址（保留 xsec_token 查询参数）。
    /// </summary>
    internal static class Xiaohongshu
    {
        private static readonly Regex NoteId = new Regex(@"/(?:explore|discovery/item|note)/([0-9a-fA-F]{24})", RegexOptions.Compiled);
        private static readonly Regex TokenParam = new Regex(@"[?&](xsec_token=[^&#]+)", RegexOptions.Compiled);

        public static bool IsXhsUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri u;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out u)) return false;
            string host = u.Host.ToLowerInvariant();
            return host == "xiaohongshu.com" || host.EndsWith(".xiaohongshu.com") ||
                   host == "xhslink.com" || host.EndsWith(".xhslink.com");
        }

        public static async Task<string> NormalizeAsync(string url, AppSettings st, CancellationToken ct)
        {
            if (!IsXhsUrl(url)) return url;
            string candidate = url.Trim();
            Uri u;
            if (Uri.TryCreate(candidate, UriKind.Absolute, out u) && u.Host.EndsWith("xhslink.com", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using (var http = CreateClient(st))
                    using (var resp = await http.GetAsync(candidate, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        if (resp.RequestMessage != null && resp.RequestMessage.RequestUri != null)
                            candidate = resp.RequestMessage.RequestUri.AbsoluteUri;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { return url; }
            }
            Match m = NoteId.Match(candidate);
            if (!m.Success) return url;
            string id = m.Groups[1].Value;
            string q = "";
            Match t = TokenParam.Match(candidate);
            if (t.Success) q = "?" + t.Groups[1].Value;
            return "https://www.xiaohongshu.com/explore/" + id + q;
        }

        private static HttpClient CreateClient(AppSettings st)
        {
            var handler = new HttpClientHandler { AllowAutoRedirect = true, UseCookies = false };
            ProxyResolver.ApplyProxy(handler, st);
            var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Douyin.MobileUserAgent);
            return http;
        }
    }
}