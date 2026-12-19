using System;
using System.Collections.Generic;

namespace VideoGrab.Core
{
    /// <summary>把 yt-dlp -J 返回的 JSON 转成界面列表行（视频 / 音频 / 封面图片）。</summary>
    internal static class MediaBuilder
    {
        public static List<MediaItem> BuildFromJson(string json, string inputUrl, bool ffmpeg)
        {
            IDictionary<string, object> o;
            try
            {
                o = MiniJson.AsObj(MiniJson.Parse(json));
            }
            catch (Exception)
            {
                o = null;
            }
            if (o == null)
            {
                throw new ExtractException("解析返回数据失败：返回内容不是有效的 JSON");
            }

            string type = MiniJson.GetStr(o, "_type") ?? "";
            if (type == "playlist" || type == "multi_video")
            {
                return BuildPlaylist(o, ffmpeg);
            }

            var list = new List<MediaItem>();
            string title = MiniJson.GetStr(o, "title");
            if (string.IsNullOrWhiteSpace(title)) title = MiniJson.GetStr(o, "id");
            if (string.IsNullOrWhiteSpace(title)) title = "未命名";
            string pageUrl = MiniJson.GetStr(o, "webpage_url");
            if (string.IsNullOrWhiteSpace(pageUrl)) pageUrl = inputUrl;

            object[] formats = MiniJson.GetArr(o, "formats");
            var heights = new SortedSet<int>(Comparer<int>.Create(delegate(int x, int y) { return y.CompareTo(x); }));
            bool hasAudio = formats == null || formats.Length == 0;
            if (formats != null)
            {
                foreach (object fo in formats)
                {
                    IDictionary<string, object> f = MiniJson.AsObj(fo);
                    if (f == null) continue;
                    string ac = MiniJson.GetStr(f, "acodec");
                    if (ac != "none") hasAudio = true;
                    string vc = MiniJson.GetStr(f, "vcodec");
                    if (string.IsNullOrEmpty(vc) || vc == "none") continue;
                    int? h = MiniJson.AsNullableInt(MiniJson.Get(f, "height"));
                    if (h.HasValue && h.Value > 0) heights.Add(h.Value);
                }
            }

            List<FormatOption> opts;
            FormatOption chosen;
            if (heights.Count == 0)
            {
                int? infoH = MiniJson.AsNullableInt(MiniJson.Get(o, "height"));
                string label = infoH.HasValue && infoH.Value > 0 ? FormatLabel(infoH.Value) : "原始画质";
                opts = new List<FormatOption> { new FormatOption { Label = label, Selector = "best", Height = infoH ?? 0 } };
                chosen = opts[0];
            }
            else
            {
                opts = new List<FormatOption>();
                opts.Add(new FormatOption
                {
                    Label = "最佳画质",
                    Selector = ffmpeg ? "bestvideo+bestaudio/best" : "best[ext=mp4]/best",
                    Height = 0
                });
                int taken = 0;
                foreach (int h in heights)
                {
                    if (taken >= 6) break;
                    string sel = ffmpeg
                        ? "bestvideo[height<=" + h + "]+bestaudio/best[height<=" + h + "]"
                        : "best[height<=" + h + "][ext=mp4]/best[height<=" + h + "]";
                    opts.Add(new FormatOption { Label = FormatLabel(h), Selector = sel, Height = h });
                    taken++;
                }
                FormatOption best = null;
                foreach (var op in opts) { if (op.Height == 1080) { best = op; break; } }
                if (best == null)
                {
                    foreach (var op in opts)
                        if (op.Height > 0 && op.Height <= 1080 && (best == null || op.Height > best.Height)) best = op;
                }
                if (best == null)
                {
                    foreach (var op in opts)
                        if (op.Height > 0 && (best == null || op.Height < best.Height)) best = op;
                }
                if (best == null) best = opts[0];
                chosen = best;
            }

            list.Add(new MediaItem
            {
                SourceUrl = pageUrl, Title = title, Kind = MediaKind.Video,
                Formats = opts, SelectedFormat = chosen
            });

            if (hasAudio)
            {
                list.Add(new MediaItem { SourceUrl = pageUrl, Title = title, Kind = MediaKind.Audio });
            }

            string thumb = MiniJson.GetStr(o, "thumbnail");
            if (string.IsNullOrEmpty(thumb))
            {
                object[] thumbs = MiniJson.GetArr(o, "thumbnails");
                if (thumbs != null && thumbs.Length > 0)
                {
                    for (int i = thumbs.Length - 1; i >= 0; i--)
                    {
                        string u = MiniJson.GetStr(MiniJson.AsObj(thumbs[i]), "url");
                        if (!string.IsNullOrEmpty(u)) { thumb = u; break; }
                    }
                }
            }
            if (!string.IsNullOrEmpty(thumb) && thumb.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new MediaItem { SourceUrl = pageUrl, Title = title, Kind = MediaKind.Image, DirectUrl = thumb });
            }
            return list;
        }

        private static List<MediaItem> BuildPlaylist(IDictionary<string, object> o, bool ffmpeg)
        {
            var items = new List<MediaItem>();
            object[] entries = MiniJson.GetArr(o, "entries");
            string selector = ffmpeg ? "bestvideo+bestaudio/best" : "best[ext=mp4]/best";
            if (entries != null)
            {
                foreach (object eo in entries)
                {
                    IDictionary<string, object> e = MiniJson.AsObj(eo);
                    if (e == null) continue;
                    string eu = MiniJson.GetStr(e, "webpage_url");
                    if (string.IsNullOrEmpty(eu)) eu = MiniJson.GetStr(e, "url");
                    if (string.IsNullOrEmpty(eu)) eu = MiniJson.GetStr(e, "original_url");
                    if (string.IsNullOrEmpty(eu) || !eu.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    string title = MiniJson.GetStr(e, "title");
                    if (string.IsNullOrWhiteSpace(title)) title = MiniJson.GetStr(e, "id") ?? "未命名";
                    var opt = new FormatOption { Label = "最佳画质", Selector = selector, Height = 0 };
                    items.Add(new MediaItem
                    {
                        SourceUrl = eu, Title = title, Kind = MediaKind.Video,
                        Formats = new List<FormatOption> { opt }, SelectedFormat = opt
                    });
                    if (items.Count >= 100) break;
                }
            }
            if (items.Count == 0) throw new ExtractException("未找到可下载的内容（播放列表可能为空，或需要登录后重试）");
            return items;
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