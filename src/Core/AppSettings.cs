using System;
using System.IO;
using System.Text;

namespace VideoGrab.Core
{
    /// <summary>应用配置，持久化到 %APPDATA%\VideoGrab\config.json。</summary>
    public sealed class AppSettings
    {
        public string SavePath { get; set; }
        public bool AutoDownload { get; set; }
        public int MaxConcurrent { get; set; }
        public string YtDlpPath { get; set; }
        public string FfmpegPath { get; set; }
        /// <summary>为空表示不使用浏览器 Cookie；可选 chrome / edge / firefox / brave / chromium。</summary>
        public string CookiesBrowser { get; set; }
        public string Proxy { get; set; }

        public AppSettings()
        {
            AutoDownload = false;
            MaxConcurrent = 3;
            YtDlpPath = "";
            FfmpegPath = "";
            CookiesBrowser = "";
            Proxy = "";
            SavePath = DefaultSavePath();
        }

        public static string DefaultSavePath()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string downloads = Path.Combine(profile, "Downloads");
            if (Directory.Exists(downloads)) return downloads;
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            return Path.Combine(desktop, "VideoGrab");
        }

        public void Normalize()
        {
            if (string.IsNullOrWhiteSpace(SavePath)) SavePath = DefaultSavePath();
            if (MaxConcurrent < 1) MaxConcurrent = 1;
            if (MaxConcurrent > 8) MaxConcurrent = 8;
            if (YtDlpPath == null) YtDlpPath = "";
            if (FfmpegPath == null) FfmpegPath = "";
            if (CookiesBrowser == null) CookiesBrowser = "";
            if (Proxy == null) Proxy = "";
        }
    }

    public static class ConfigStore
    {
        public static string ConfigDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VideoGrab"); }
        }

        public static string ConfigFile
        {
            get { return Path.Combine(ConfigDir, "config.json"); }
        }

        public static AppSettings Load()
        {
            AppSettings s = null;
            try
            {
                if (File.Exists(ConfigFile))
                {
                    string json = File.ReadAllText(ConfigFile, Encoding.UTF8);
                    s = MiniJson.Deserialize<AppSettings>(json);
                }
            }
            catch
            {
                s = null;
            }
            if (s == null) s = new AppSettings();
            s.Normalize();
            return s;
        }

        public static void Save(AppSettings s)
        {
            try
            {
                s.Normalize();
                Directory.CreateDirectory(ConfigDir);
                File.WriteAllText(ConfigFile, MiniJson.Serialize(s), new UTF8Encoding(false));
            }
            catch
            {
                // 配置写入失败不影响主流程
            }
        }
    }
}