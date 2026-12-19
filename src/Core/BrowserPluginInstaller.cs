using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace VideoGrab.Core
{
    /// <summary>浏览器插件配套：定位 chrome-extension 目录，并注册 Chrome/Edge 的 Native Messaging 宿主清单。</summary>
    public static class BrowserPluginInstaller
    {
        public const string HostName = "com.videograb.native";
        public const string ExtensionId = "jgleefdcnpehklhghlmilfccmmoaicfm";
        private const string ChromeRegPath = @"Software\Google\Chrome\NativeMessagingHosts\" + HostName;
        private const string EdgeRegPath = @"Software\Microsoft\Edge\NativeMessagingHosts\" + HostName;

        public static string ExtensionDir()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] cands =
            {
                Path.Combine(baseDir, "chrome-extension"),
                Path.Combine(baseDir, "..", "chrome-extension"),
                Path.Combine(baseDir, "..", "..", "chrome-extension")
            };
            foreach (string c in cands)
            {
                try
                {
                    if (File.Exists(Path.Combine(c, "manifest.json"))) return Path.GetFullPath(c);
                }
                catch { }
            }
            return Path.GetFullPath(Path.Combine(baseDir, "chrome-extension"));
        }

        public static string HostManifestPath()
        {
            return Path.Combine(Path.Combine(ConfigStore.ConfigDir, "NativeHost"), HostName + ".json");
        }

        public static bool IsInstalled()
        {
            try
            {
                string manifest = HostManifestPath();
                if (!File.Exists(manifest)) return false;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ChromeRegPath))
                {
                    string saved = k != null ? k.GetValue("") as string : null;
                    if (string.IsNullOrEmpty(saved) || !string.Equals(saved, manifest, StringComparison.OrdinalIgnoreCase)) return false;
                }
                string json = File.ReadAllText(manifest, Encoding.UTF8);
                string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                return json.IndexOf(exe.Replace("\\", "\\\\"), StringComparison.OrdinalIgnoreCase) >= 0 ||
                       json.IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>写入 Native Messaging 宿主清单并注册到 Chrome 与 Edge（仅当前用户）。</summary>
        public static bool Install(out string message)
        {
            try
            {
                string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                string manifest = HostManifestPath();
                Directory.CreateDirectory(Path.GetDirectoryName(manifest));
                var obj = new Dictionary<string, object>
                {
                    { "name", HostName },
                    { "description", "VideoGrab Native Messaging Host" },
                    { "path", exe },
                    { "type", "stdio" },
                    { "allowed_origins", new object[] { "chrome-extension://" + ExtensionId + "/" } }
                };
                File.WriteAllText(manifest, MiniJson.Serialize(obj), new UTF8Encoding(false));
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ChromeRegPath))
                {
                    if (k != null) k.SetValue("", manifest);
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(EdgeRegPath))
                {
                    if (k != null) k.SetValue("", manifest);
                }
                message = "本地通信组件已安装，请刷新视频页面后再点击插件图标";
                return true;
            }
            catch (Exception ex)
            {
                message = "安装失败：" + ex.Message;
                return false;
            }
        }
    }
}