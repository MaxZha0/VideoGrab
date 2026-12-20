using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VideoGrab.Core
{
    /// <summary>一条下载历史：网站链接、解析出的资源名字与下载时间。</summary>
    public sealed class DownloadHistoryEntry
    {
        public string Url { get; set; }
        public string Title { get; set; }
        public string Time { get; set; }
    }

    /// <summary>下载历史持久化到 %APPDATA%\VideoGrab\history.json，同一链接只保留最新一条。</summary>
    public static class DownloadHistoryStore
    {
        private const int MaxEntries = 200;

        public static string HistoryFile
        {
            get { return Path.Combine(ConfigStore.ConfigDir, "history.json"); }
        }

        public static List<DownloadHistoryEntry> Load()
        {
            var list = new List<DownloadHistoryEntry>();
            try
            {
                if (!File.Exists(HistoryFile)) return list;
                string json = File.ReadAllText(HistoryFile, Encoding.UTF8);
                List<DownloadHistoryEntry> arr = MiniJson.Deserialize<List<DownloadHistoryEntry>>(json);
                if (arr != null)
                {
                    foreach (DownloadHistoryEntry e in arr)
                    {
                        if (e == null || string.IsNullOrWhiteSpace(e.Url)) continue;
                        if (string.IsNullOrWhiteSpace(e.Title)) e.Title = e.Url;
                        list.Add(e);
                    }
                }
            }
            catch
            {
                // 历史文件损坏时忽略，按空历史处理
            }
            return list;
        }

        public static void Add(string url, string title)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            string u = url.Trim();
            string t = string.IsNullOrWhiteSpace(title) ? u : title.Trim();
            List<DownloadHistoryEntry> list = Load();
            list.RemoveAll(delegate(DownloadHistoryEntry e)
            {
                return string.Equals(e.Url, u, StringComparison.OrdinalIgnoreCase);
            });
            list.Insert(0, new DownloadHistoryEntry
            {
                Url = u,
                Title = t,
                Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
            });
            if (list.Count > MaxEntries) list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            Save(list);
        }

        public static void Delete(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            string u = url.Trim();
            List<DownloadHistoryEntry> list = Load();
            int removed = list.RemoveAll(delegate(DownloadHistoryEntry e)
            {
                return string.Equals(e.Url, u, StringComparison.OrdinalIgnoreCase);
            });
            if (removed > 0) Save(list);
        }

        public static void Clear()
        {
            Save(new List<DownloadHistoryEntry>());
        }

        private static void Save(List<DownloadHistoryEntry> list)
        {
            try
            {
                Directory.CreateDirectory(ConfigStore.ConfigDir);
                File.WriteAllText(HistoryFile, MiniJson.Serialize(list), new UTF8Encoding(false));
            }
            catch
            {
                // 写入失败不影响下载主流程
            }
        }
    }
}