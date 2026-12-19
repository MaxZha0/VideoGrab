using System;
using System.Net;
using System.Net.Http;
using Microsoft.Win32;

namespace VideoGrab.Core
{
    /// <summary>解析生效的代理：设置里有值用设置，留空自动读取 Windows 系统代理，填 direct/none 强制直连。</summary>
    internal static class ProxyResolver
    {
        public static bool IsDirect(AppSettings st)
        {
            string p = (st != null && st.Proxy != null ? st.Proxy : "").Trim().ToLowerInvariant();
            return p == "direct" || p == "none" || p == "直连";
        }

        /// <summary>返回最终应使用的代理地址（已归一化），null 表示不使用代理。</summary>
        public static string GetEffectiveProxy(AppSettings st)
        {
            string raw = (st != null && st.Proxy != null ? st.Proxy : "").Trim();
            if (raw.Length > 0)
                return IsDirect(st) ? null : raw;
            return GetSystemProxy();
        }

        public static bool UsesProxy(AppSettings st)
        {
            return !string.IsNullOrEmpty(GetEffectiveProxy(st));
        }

        public static string GetSystemProxy()
        {
            try
            {
                IWebProxy wp = WebRequest.GetSystemWebProxy();
                if (wp != null)
                {
                    Uri probe = new Uri("https://www.youtube.com/");
                    Uri pr = wp.GetProxy(probe);
                    if (pr != null && !string.IsNullOrEmpty(pr.Host) &&
                        !string.Equals(pr.GetLeftPart(UriPartial.Authority), probe.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
                    {
                        string s = pr.AbsoluteUri;
                        if (s.EndsWith("/", StringComparison.Ordinal)) s = s.TrimEnd('/');
                        return s;
                    }
                }
            }
            catch { }

            // 兜底：直接读注册表 Internet Settings 的 ProxyEnable / ProxyServer
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                {
                    if (key != null)
                    {
                        object en = key.GetValue("ProxyEnable");
                        bool enabled = en != null && Convert.ToInt32(en) != 0;
                        string ps = key.GetValue("ProxyServer") as string;
                        if (enabled && !string.IsNullOrWhiteSpace(ps))
                        {
                            string p = PickRegistryProxy(ps.Trim());
                            if (!string.IsNullOrEmpty(p))
                            {
                                if (!p.Contains("://")) p = "http://" + p;
                                return p;
                            }
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static string PickRegistryProxy(string ps)
        {
            if (ps.IndexOf('=') < 0) return ps;
            string http = null, https = null, socks = null;
            foreach (string part in ps.Split(';'))
            {
                int i = part.IndexOf('=');
                if (i <= 0) continue;
                string k = part.Substring(0, i).Trim().ToLowerInvariant();
                string v = part.Substring(i + 1).Trim();
                if (k == "https") https = v;
                else if (k == "http") http = v;
                else if (k == "socks") socks = v;
            }
            if (!string.IsNullOrEmpty(https)) return https;
            if (!string.IsNullOrEmpty(http)) return http;
            if (!string.IsNullOrEmpty(socks)) return socks.Contains("://") ? socks : "socks5://" + socks;
            return null;
        }

        /// <summary>给 HttpClientHandler 套用最终生效的代理；无代理时禁用系统代理继承，确保 direct 生效。</summary>
        public static void ApplyProxy(HttpClientHandler handler, AppSettings st)
        {
            if (handler == null) return;
            string proxy = GetEffectiveProxy(st);
            if (!string.IsNullOrEmpty(proxy))
            {
                try
                {
                    handler.Proxy = new WebProxy(proxy);
                    handler.UseProxy = true;
                    return;
                }
                catch { }
            }
            handler.UseProxy = false;
        }
    }
}