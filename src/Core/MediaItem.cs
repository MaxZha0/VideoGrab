using System.Collections.Generic;
using System.Threading;

namespace VideoGrab.Core
{
    public enum MediaKind
    {
        Video,
        Audio,
        Image
    }

    public enum TaskState
    {
        Pending,
        Extracting,
        Queued,
        Downloading,
        Processing,
        Completed,
        Failed,
        Canceled
    }

    /// <summary>视频清晰度选项，对应 yt-dlp 的 -f 选择器。</summary>
    public sealed class FormatOption
    {
        public string Label { get; set; }
        public string Selector { get; set; }
        public int Height { get; set; }

        public override string ToString()
        {
            return Label;
        }
    }

    /// <summary>列表中的一行：一个待下载的视频 / 音频 / 图片任务。</summary>
    public sealed class MediaItem
    {
        public string SourceUrl { get; set; }
        public string DirectUrl { get; set; }
        public string Title { get; set; }
        public MediaKind Kind { get; set; }
        public List<FormatOption> Formats { get; set; }
        public FormatOption SelectedFormat { get; set; }

        /// <summary>非 yt-dlp 的原生解析/下载引擎（如 "douyin"）；为空表示走 yt-dlp。</summary>
        public string NativeEngine { get; set; }
        /// <summary>原生引擎对应的内容编号（仅用于解析标识，不再拼接到输出文件名）。</summary>
        public string NativeId { get; set; }

        public TaskState State { get; set; }
        public bool IsPlaceholder { get; set; }
        public bool Checked { get; set; }

        public double Progress { get; set; }
        public long DownloadedBytes { get; set; }
        public long TotalBytes { get; set; }
        public double SpeedBps { get; set; }
        public string StatusText { get; set; }
        public string OutputPath { get; set; }
        public string Error { get; set; }

        public CancellationTokenSource Cts { get; set; }

        public MediaItem()
        {
            Checked = true;
            State = TaskState.Pending;
            Title = "";
            SourceUrl = "";
            Formats = new List<FormatOption>();
        }

        public bool IsBusy
        {
            get
            {
                return State == TaskState.Queued || State == TaskState.Downloading ||
                       State == TaskState.Processing || State == TaskState.Extracting;
            }
        }
    }

    public sealed class DownloadProgress
    {
        /// <summary>"download" 或 "processing"</summary>
        public string Phase { get; set; }
        public long Downloaded { get; set; }
        public long Total { get; set; }
        public double Speed { get; set; }
        public string Status { get; set; }
    }

    public sealed class ExtractException : System.Exception
    {
        public ExtractException(string message) : base(message) { }
    }
}