using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace VideoGrab.Core
{
    /// <summary>视频主体抠像进度。</summary>
    public sealed class MattingProgress
    {
        public int Frame { get; set; }
        public int TotalFrames { get; set; }
        public int Percent { get; set; }
        public string Status { get; set; }
    }

    /// <summary>
    /// 视频主体抠像：ffmpeg 解码为 RGB 帧 → ONNX Runtime 运行 BiRefNet-lite 生成主体蒙版
    /// （优先 DirectML 显卡加速，失败自动回退 CPU）。普通镜头逐帧用轻量 u2netp 快速处理；
    /// 当首帧判断出近景/特写等 u2netp 不可靠的镜头时，改用 BiRefNet 按关键帧抠像并插值过渡。
    /// 最终合并为 RGBA，编码为带 Alpha 的 ProRes 4444 MOV（可直接拖入 Premiere 叠在原画面上层）。
    /// </summary>
    internal static class VideoMatting
    {
        private const int ModelSize = 320;
        private const int BirefSize = 1024;
        private static readonly float[] Mean = { 0.485f, 0.456f, 0.406f };
        private static readonly float[] Std = { 0.229f, 0.224f, 0.225f };

        private sealed class VideoInfo
        {
            public int Width;
            public int Height;
            public string FpsArg = "25/1";
            public double Fps = 25;
            public double Duration;
            public int Frames;
        }

        /// <summary>封装 BiRefNet 会话：优先 DirectML，推理异常时自动重建 CPU 会话。</summary>
        private sealed class BirefRunner : IDisposable
        {
            private readonly string _modelPath;
            private readonly DenseTensor<float> _tensor;
            private InferenceSession _session;
            private string _inputName;
            private bool _useDml;

            public BirefRunner(string modelPath)
            {
                _modelPath = modelPath;
                _tensor = new DenseTensor<float>(new[] { 1, 3, BirefSize, BirefSize });
                try
                {
                    _session = new InferenceSession(modelPath, NewDmlOptions());
                    _useDml = true;
                }
                catch
                {
                    _useDml = false;
                    try { if (_session != null) _session.Dispose(); } catch { }
                    _session = new InferenceSession(modelPath, NewCpuOptions());
                }
                _inputName = _session.InputMetadata.Keys.First();
            }

            public float Run(byte[] rgb, int W, int H, float[] outMask)
            {
                FillBirefInput(rgb, W, H, _tensor);
                try
                {
                    return RunOnce(outMask);
                }
                catch (Exception)
                {
                    if (!_useDml) throw;
                    _useDml = false;
                    try { _session.Dispose(); } catch { }
                    _session = new InferenceSession(_modelPath, NewCpuOptions());
                    _inputName = _session.InputMetadata.Keys.First();
                    return RunOnce(outMask);
                }
            }

            private float RunOnce(float[] outMask)
            {
                var input = NamedOnnxValue.CreateFromTensor(_inputName, _tensor);
                using (var results = _session.Run(new[] { input }))
                {
                    float[] values = results.First().AsEnumerable<float>().ToArray();
                    int n = Math.Min(outMask.Length, values.Length);
                    int fg = 0;
                    for (int i = 0; i < n; i++)
                    {
                        float v = values[i];
                        if (float.IsNaN(v) || v < 0) v = 0; else if (v > 1) v = 1;
                        outMask[i] = v;
                        if (v > 0.5f) fg++;
                    }
                    return n > 0 ? (float)fg / n : 0f;
                }
            }

            public void Dispose()
            {
                try { if (_session != null) _session.Dispose(); } catch { }
            }
        }

        public static Task<string> ProcessAsync(string inputPath, AppSettings st, IProgress<MattingProgress> prog, CancellationToken ct)
        {
            return Task.Run(() => Process(inputPath, st, prog, ct), ct);
        }

        private static string FindModelPath(string fileName)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string asmDir = "";
            try { asmDir = Path.GetDirectoryName(typeof(VideoMatting).Assembly.Location) ?? ""; } catch { }
            var cands = new List<string>
            {
                Path.Combine(baseDir, "models", fileName),
                Path.Combine(baseDir, "tools", "models", fileName),
                Path.Combine(baseDir, "..", "tools", "models", fileName),
                Path.Combine(baseDir, "..", "models", fileName)
            };
            if (!string.IsNullOrEmpty(asmDir))
            {
                cands.Add(Path.Combine(asmDir, "models", fileName));
                cands.Add(Path.Combine(asmDir, "..", "tools", "models", fileName));
            }
            foreach (string c in cands)
            {
                try { if (File.Exists(c)) return Path.GetFullPath(c); } catch { }
            }
            return null;
        }

        private static string FindFfprobe(string ffmpegPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(ffmpegPath))
                {
                    string dir = Path.GetDirectoryName(ffmpegPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        string p = Path.Combine(dir, "ffprobe.exe");
                        if (File.Exists(p)) return p;
                    }
                }
            }
            catch { }
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string raw in path.Split(';'))
                {
                    string dir = raw.Trim().Trim('"');
                    if (dir.Length == 0) continue;
                    try
                    {
                        string full = Path.Combine(dir, "ffprobe.exe");
                        if (File.Exists(full)) return full;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        private static VideoInfo Probe(string ffprobe, string inputPath, CancellationToken ct)
        {
            string args = "-v error -select_streams v:0 -show_entries stream=width,height,r_frame_rate,avg_frame_rate,nb_frames:format=duration -of default=nw=1 " + YtDlp.Q(inputPath);
            ProcessRunner.RunResult r = ProcessRunner.RunAsync(ffprobe, args, null, null, ct).GetAwaiter().GetResult();
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            if (r.ExitCode != 0)
                throw new Exception("读取视频信息失败，请确认文件是有效的视频：" + Truncate((r.StdErr ?? "").Trim(), 160));

            var info = new VideoInfo();
            string rFps = "25/1", avgFps = "25/1", nbFrames = "";
            foreach (string line in (r.StdOut ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                string v = line.Substring(eq + 1).Trim();
                if (k == "width") int.TryParse(v, out info.Width);
                else if (k == "height") int.TryParse(v, out info.Height);
                else if (k == "r_frame_rate") rFps = v;
                else if (k == "avg_frame_rate") avgFps = v;
                else if (k == "nb_frames") nbFrames = v;
                else if (k == "duration")
                {
                    double d;
                    if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0) info.Duration = d;
                }
            }
            if (info.Width <= 0 || info.Height <= 0)
                throw new Exception("未读取到视频分辨率，请确认文件包含有效的视频画面");

            if (IsValidFps(avgFps)) info.FpsArg = avgFps;
            else if (IsValidFps(rFps)) info.FpsArg = rFps;
            else info.FpsArg = "25/1";
            info.Fps = ParseFps(info.FpsArg);

            int nbf;
            if (int.TryParse(nbFrames, out nbf) && nbf > 0) info.Frames = nbf;
            else if (info.Duration > 0) info.Frames = (int)Math.Round(info.Duration * info.Fps);
            if (info.Frames <= 1) info.Frames = Math.Max(1, (int)Math.Round(info.Duration * info.Fps));
            return info;
        }

        private static bool IsValidFps(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            return ParseFps(s) > 0.1;
        }

        private static double ParseFps(string s)
        {
            try
            {
                if (s.Contains("/"))
                {
                    string[] p = s.Split('/');
                    double a, b;
                    if (p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a) &&
                        double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b) && a > 0 && b > 0)
                        return a / b;
                    return 0;
                }
                double v;
                return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
            }
            catch { return 0; }
        }

        private static SessionOptions NewCpuOptions()
        {
            var opts = new SessionOptions();
            opts.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            opts.IntraOpNumThreads = Math.Max(1, Math.Min(Environment.ProcessorCount, 16));
            opts.InterOpNumThreads = 1;
            return opts;
        }

        private static SessionOptions NewDmlOptions()
        {
            var opts = new SessionOptions();
            opts.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            opts.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
            opts.EnableMemoryPattern = false;
            opts.AppendExecutionProvider_DML(0);
            return opts;
        }

        private static string Process(string inputPath, AppSettings st, IProgress<MattingProgress> prog, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
                throw new Exception("请选择存在的视频文件");
            string ffmpeg = YtDlp.FindFfmpeg(st);
            if (string.IsNullOrEmpty(ffmpeg))
                throw new Exception("未找到 ffmpeg.exe，请在「设置」中指定 ffmpeg 路径");
            string ffprobe = FindFfprobe(ffmpeg);
            if (string.IsNullOrEmpty(ffprobe))
                throw new Exception("未找到 ffprobe.exe，请确认它与 ffmpeg 位于同一目录");
            string model = FindModelPath("birefnet-lite.onnx");
            if (string.IsNullOrEmpty(model))
                throw new Exception("未找到主体抠像模型 models\\birefnet-lite.onnx，请重新下载完整压缩包");
            string generalModel = FindModelPath("u2netp.onnx");

            ct.ThrowIfCancellationRequested();
            Report(prog, 0, 0, "正在读取视频信息…");
            VideoInfo info = Probe(ffprobe, inputPath, ct);
            int W = info.Width, H = info.Height;
            int rgbSize = checked(W * H * 3);
            int rgbaSize = checked(W * H * 4);
            int totalFrames = info.Frames;
            string outDir = Path.GetDirectoryName(inputPath) ?? Environment.CurrentDirectory;
            string baseName = Downloader.SafeName(Path.GetFileNameWithoutExtension(inputPath));
            string outputPath = Path.Combine(outDir, baseName + "_抠像.mov");

            string decArgs = "-v error -i " + YtDlp.Q(inputPath) + " -map 0:v:0 -f rawvideo -pix_fmt rgb24 pipe:1";
            string encArgs = "-y -v error -f rawvideo -pix_fmt rgba -s " + W + "x" + H + " -r " + info.FpsArg +
                             " -i pipe:0 -i " + YtDlp.Q(inputPath) +
                             " -map 0:v:0 -map 1:a:0? -c:v prores_ks -profile:v 4444 -pix_fmt yuva444p10le" +
                             " -alpha_bits 16 -vendor apl0 -qscale:v 9 -c:a pcm_s16le " + YtDlp.Q(outputPath);

            Process dec = null, enc = null;
            var decErr = new StringBuilder();
            var encErr = new StringBuilder();
            BirefRunner biref = null;
            InferenceSession general = null;
            try
            {
                var psiDec = new ProcessStartInfo(ffmpeg, decArgs)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(ffmpeg) ?? Environment.CurrentDirectory
                };
                psiDec.StandardErrorEncoding = Encoding.UTF8;
                dec = new Process { StartInfo = psiDec };
                dec.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (decErr) decErr.AppendLine(e.Data);
                };
                if (!dec.Start()) throw new Exception("无法启动 ffmpeg 解码进程");
                dec.BeginErrorReadLine();

                var psiEnc = new ProcessStartInfo(ffmpeg, encArgs)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(ffmpeg) ?? Environment.CurrentDirectory
                };
                psiEnc.StandardErrorEncoding = Encoding.UTF8;
                enc = new Process { StartInfo = psiEnc };
                enc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (encErr) encErr.AppendLine(e.Data);
                };
                if (!enc.Start())
                {
                    KillQuiet(dec);
                    throw new Exception("无法启动 ffmpeg 编码进程");
                }
                enc.BeginErrorReadLine();

                Report(prog, 0, 0, "正在加载抠像模型…");
                biref = new BirefRunner(model);
                string generalInputName = null;
                if (!string.IsNullOrEmpty(generalModel))
                {
                    general = new InferenceSession(generalModel, NewCpuOptions());
                    generalInputName = general.InputMetadata.Keys.First();
                }

                var rgba = new byte[rgbaSize];
                var resized = new float[ModelSize * ModelSize * 3];
                var u2Tensor = new DenseTensor<float>(new[] { 1, 3, ModelSize, ModelSize });
                float[] u2Mask = new float[ModelSize * ModelSize];
                float[] prevMask = new float[BirefSize * BirefSize];
                float[] nextMask = new float[BirefSize * BirefSize];
                float[] blendMask = new float[BirefSize * BirefSize];

                Stream decOut = dec.StandardOutput.BaseStream;
                Stream encIn = enc.StandardInput.BaseStream;
                int written = 0;

                // 第 1 帧同时用两套模型判断镜头类型：轻量模型与 BiRefNet 结果一致时走快速逐帧模式
                var rgb = new byte[rgbSize];
                bool eof = !ReadFrame(decOut, rgb);
                bool fastMode = false;
                if (!eof)
                {
                    Report(prog, 0, 0, "正在分析画面…");
                    if (general != null)
                    {
                        InferU2Net(general, generalInputName, rgb, W, H, resized, u2Tensor, u2Mask);
                        biref.Run(rgb, W, H, prevMask);
                        float iou = ComputeIoU(u2Mask, ModelSize, ModelSize, prevMask, BirefSize, BirefSize);
                        float covU2 = MaskCoverage(u2Mask);
                        float covBiref = MaskCoverage(prevMask);
                        // 只有两套模型高度一致（且前景占比接近）才走快速路径；否则说明轻量模型漏抠/多抠，改用 BiRefNet
                        fastMode = iou >= 0.9f && Math.Abs(covU2 - covBiref) <= 0.03f;
                        if (fastMode)
                        {
                            ApplyMask(rgb, rgba, W, H, u2Mask, ModelSize, ModelSize);
                        }
                        else
                        {
                            ApplyMask(rgb, rgba, W, H, prevMask, BirefSize, BirefSize);
                        }
                    }
                    else
                    {
                        biref.Run(rgb, W, H, prevMask);
                        ApplyMask(rgb, rgba, W, H, prevMask, BirefSize, BirefSize);
                    }
                    WriteRgba(encIn, rgba, rgbaSize, encErr);
                    written = 1;
                    ReportFrame(prog, written, totalFrames);
                }

                if (!eof && fastMode)
                {
                    // 快速模式：u2netp 逐帧处理，适合常规全身/中景镜头
                    while (ReadFrame(decOut, rgb))
                    {
                        ct.ThrowIfCancellationRequested();
                        InferU2Net(general, generalInputName, rgb, W, H, resized, u2Tensor, u2Mask);
                        ApplyMask(rgb, rgba, W, H, u2Mask, ModelSize, ModelSize);
                        WriteRgba(encIn, rgba, rgbaSize, encErr);
                        written++;
                        ReportFrame(prog, written, totalFrames);
                    }
                }
                else if (!eof)
                {
                    // 高精度模式：近景/特写等画面，BiRefNet 每 K 帧计算一次蒙版，中间帧做线性插值
                    int K = Math.Max(2, Math.Min(10, (int)Math.Round(info.Fps / 10.0)));
                    var pending = new List<byte[]>(K);
                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!ReadFrame(decOut, rgb)) break;
                        byte[] copy = new byte[rgbSize];
                        Buffer.BlockCopy(rgb, 0, copy, 0, rgbSize);
                        pending.Add(copy);
                        if (pending.Count < K) continue;

                        biref.Run(pending[K - 1], W, H, nextMask);
                        for (int j = 0; j < K - 1; j++)
                        {
                            BlendMask(prevMask, nextMask, (j + 1f) / K, blendMask);
                            ApplyMask(pending[j], rgba, W, H, blendMask, BirefSize, BirefSize);
                            WriteRgba(encIn, rgba, rgbaSize, encErr);
                            written++;
                            ReportFrame(prog, written, totalFrames);
                        }
                        ApplyMask(pending[K - 1], rgba, W, H, nextMask, BirefSize, BirefSize);
                        WriteRgba(encIn, rgba, rgbaSize, encErr);
                        written++;
                        ReportFrame(prog, written, totalFrames);
                        float[] tmp = prevMask; prevMask = nextMask; nextMask = tmp;
                        pending.Clear();
                    }
                    if (pending.Count > 0)
                    {
                        int n = pending.Count;
                        biref.Run(pending[n - 1], W, H, nextMask);
                        if (n > 1)
                        {
                            for (int j = 0; j < n - 1; j++)
                            {
                                BlendMask(prevMask, nextMask, (j + 1f) / n, blendMask);
                                ApplyMask(pending[j], rgba, W, H, blendMask, BirefSize, BirefSize);
                                WriteRgba(encIn, rgba, rgbaSize, encErr);
                                written++;
                                ReportFrame(prog, written, totalFrames);
                            }
                        }
                        ApplyMask(pending[n - 1], rgba, W, H, nextMask, BirefSize, BirefSize);
                        WriteRgba(encIn, rgba, rgbaSize, encErr);
                        written++;
                        ReportFrame(prog, written, totalFrames);
                    }
                }

                try { enc.StandardInput.Close(); } catch { }
                try { dec.WaitForExit(); } catch { }
                try { enc.WaitForExit(); } catch { }
                ct.ThrowIfCancellationRequested();

                if (dec.ExitCode != 0)
                {
                    string e = "";
                    lock (decErr) e = decErr.ToString().Trim();
                    throw new Exception("视频解码失败：" + Truncate(e.Length > 0 ? e : "ffmpeg 退出码 " + dec.ExitCode, 240));
                }
                if (enc.ExitCode != 0)
                {
                    string e = "";
                    lock (encErr) e = encErr.ToString().Trim();
                    throw new Exception("导出 ProRes 4444 MOV 失败：" + Truncate(e.Length > 0 ? e : "ffmpeg 退出码 " + enc.ExitCode, 240));
                }
                if (written == 0)
                    throw new Exception("未从视频中解码到任何画面");
                if (!File.Exists(outputPath))
                    throw new Exception("导出完成但未找到输出文件");

                Report(prog, 100, Math.Max(totalFrames, 0), "抠像完成，已导出 ProRes 4444 透明背景 MOV");
                return outputPath;
            }
            catch
            {
                KillQuiet(enc);
                KillQuiet(dec);
                try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { }
                throw;
            }
            finally
            {
                try { if (biref != null) biref.Dispose(); } catch { }
                try { if (general != null) general.Dispose(); } catch { }
                try { if (dec != null) dec.Dispose(); } catch { }
                try { if (enc != null) enc.Dispose(); } catch { }
            }
        }

        private static void WriteRgba(Stream encIn, byte[] rgba, int size, StringBuilder encErr)
        {
            try
            {
                encIn.Write(rgba, 0, size);
            }
            catch (Exception)
            {
                string e = "";
                lock (encErr) e = encErr.ToString().Trim();
                throw new Exception("导出 ProRes 4444 MOV 失败：" + Truncate(e.Length > 0 ? e : "编码进程意外退出", 240));
            }
        }

        private static void ReportFrame(IProgress<MattingProgress> prog, int frame, int totalFrames)
        {
            int total = Math.Max(totalFrames, frame);
            int pct = total > 0 ? Math.Min(99, (int)(frame * 100L / total)) : 0;
            if (frame == 1 || frame % 3 == 0 || frame >= total)
                Report(prog, pct, frame, "正在抠像：第 " + frame + " / " + total + " 帧");
        }

        private static void Report(IProgress<MattingProgress> prog, int percent, int frame, string status)
        {
            if (prog == null) return;
            try
            {
                prog.Report(new MattingProgress { Percent = percent, Frame = frame, Status = status });
            }
            catch { }
        }

        private static bool ReadFrame(Stream s, byte[] buf)
        {
            int got = 0;
            while (got < buf.Length)
            {
                int n = s.Read(buf, got, buf.Length - got);
                if (n <= 0) return false;
                got += n;
            }
            return true;
        }

        /// <summary>按 160x160 网格采样比较两个蒙版的交并比，用于判断轻量模型结果是否可靠。</summary>
        private static float ComputeIoU(float[] a, int aw, int ah, float[] b, int bw, int bh)
        {
            const int N = 160;
            int inter = 0, union = 0;
            for (int y = 0; y < N; y++)
            {
                int ay = Math.Min(ah - 1, (int)((y + 0.5f) * ah / N));
                int by = Math.Min(bh - 1, (int)((y + 0.5f) * bh / N));
                for (int x = 0; x < N; x++)
                {
                    int ax = Math.Min(aw - 1, (int)((x + 0.5f) * aw / N));
                    int bx = Math.Min(bw - 1, (int)((x + 0.5f) * bw / N));
                    bool fa = a[ay * aw + ax] > 0.5f;
                    bool fb = b[by * bw + bx] > 0.5f;
                    if (fa && fb) inter++;
                    if (fa || fb) union++;
                }
            }
            return union > 0 ? (float)inter / union : 0f;
        }

        private static float MaskCoverage(float[] mask)
        {
            int c = 0;
            for (int i = 0; i < mask.Length; i++) if (mask[i] > 0.5f) c++;
            return mask.Length > 0 ? (float)c / mask.Length : 0f;
        }

        private static void BlendMask(float[] a, float[] b, float t, float[] dst)
        {
            float it = 1f - t;
            int n = Math.Min(dst.Length, Math.Min(a.Length, b.Length));
            for (int i = 0; i < n; i++) dst[i] = a[i] * it + b[i] * t;
        }

        /// <summary>把原始 RGB 帧双线性缩放到 1024x1024，按 ImageNet 均值方差归一化后写入 BiRefNet 输入张量。</summary>
        private static void FillBirefInput(byte[] rgb, int W, int H, DenseTensor<float> tensor)
        {
            Span<float> buffer = tensor.Buffer.Span;
            int plane = BirefSize * BirefSize;
            float sx = (float)W / BirefSize;
            float sy = (float)H / BirefSize;
            const float inv255 = 1f / 255f;
            float invStd0 = 1f / Std[0], invStd1 = 1f / Std[1], invStd2 = 1f / Std[2];
            for (int y = 0; y < BirefSize; y++)
            {
                float fy = (y + 0.5f) * sy - 0.5f;
                int y0 = (int)Math.Floor(fy);
                float wy = fy - y0;
                int y0c = y0 < 0 ? 0 : (y0 >= H ? H - 1 : y0);
                int y1c = y0 + 1 < 0 ? 0 : (y0 + 1 >= H ? H - 1 : y0 + 1);
                int row0 = y0c * W;
                int row1 = y1c * W;
                int outRow = y * BirefSize;
                for (int x = 0; x < BirefSize; x++)
                {
                    float fx = (x + 0.5f) * sx - 0.5f;
                    int x0 = (int)Math.Floor(fx);
                    float wx = fx - x0;
                    int x0c = x0 < 0 ? 0 : (x0 >= W ? W - 1 : x0);
                    int x1c = x0 + 1 < 0 ? 0 : (x0 + 1 >= W ? W - 1 : x0 + 1);
                    int i00 = (row0 + x0c) * 3;
                    int i10 = (row0 + x1c) * 3;
                    int i01 = (row1 + x0c) * 3;
                    int i11 = (row1 + x1c) * 3;
                    float w00 = (1 - wx) * (1 - wy), w10 = wx * (1 - wy), w01 = (1 - wx) * wy, w11 = wx * wy;
                    float r = rgb[i00] * w00 + rgb[i10] * w10 + rgb[i01] * w01 + rgb[i11] * w11;
                    float g = rgb[i00 + 1] * w00 + rgb[i10 + 1] * w10 + rgb[i01 + 1] * w01 + rgb[i11 + 1] * w11;
                    float b = rgb[i00 + 2] * w00 + rgb[i10 + 2] * w10 + rgb[i01 + 2] * w01 + rgb[i11 + 2] * w11;
                    int o = outRow + x;
                    buffer[o] = (r * inv255 - Mean[0]) * invStd0;
                    buffer[plane + o] = (g * inv255 - Mean[1]) * invStd1;
                    buffer[plane * 2 + o] = (b * inv255 - Mean[2]) * invStd2;
                }
            }
        }

        /// <summary>运行一次 U2Net 系列（320x320）模型并输出 min-max 归一化后的蒙版。</summary>
        private static void InferU2Net(InferenceSession session, string inputName, byte[] rgb, int W, int H,
            float[] resized, DenseTensor<float> tensor, float[] outMask)
        {
            ResizeRgbToModel(rgb, W, H, resized);
            FillInputTensor(resized, tensor);
            var input = NamedOnnxValue.CreateFromTensor(inputName, tensor);
            using (var results = session.Run(new[] { input }))
            {
                float[] values = results.First().AsEnumerable<float>().ToArray();
                int n = Math.Min(outMask.Length, values.Length);
                float min = float.MaxValue, max = float.MinValue;
                for (int i = 0; i < n; i++)
                {
                    float v = values[i];
                    if (float.IsNaN(v) || float.IsInfinity(v)) v = 0;
                    outMask[i] = v;
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
                float range = max - min;
                if (range > 1e-6f)
                {
                    for (int i = 0; i < n; i++)
                    {
                        float v = (outMask[i] - min) / range;
                        outMask[i] = v < 0 ? 0 : (v > 1 ? 1 : v);
                    }
                }
                else
                {
                    for (int i = 0; i < n; i++) outMask[i] = 0;
                }
            }
        }

        /// <summary>把原始 RGB 帧双线性缩放到 320x320，并按 u2netp 预处理要求除以最大值后做 ImageNet 归一化。</summary>
        private static void ResizeRgbToModel(byte[] rgb, int W, int H, float[] dst)
        {
            float maxVal = 0f;
            float sx = (float)W / ModelSize;
            float sy = (float)H / ModelSize;
            for (int y = 0; y < ModelSize; y++)
            {
                float fy = (y + 0.5f) * sy - 0.5f;
                int y0 = (int)Math.Floor(fy);
                float wy = fy - y0;
                int y0c = y0 < 0 ? 0 : (y0 >= H ? H - 1 : y0);
                int y1c = y0 + 1 < 0 ? 0 : (y0 + 1 >= H ? H - 1 : y0 + 1);
                for (int x = 0; x < ModelSize; x++)
                {
                    float fx = (x + 0.5f) * sx - 0.5f;
                    int x0 = (int)Math.Floor(fx);
                    float wx = fx - x0;
                    int x0c = x0 < 0 ? 0 : (x0 >= W ? W - 1 : x0);
                    int x1c = x0 + 1 < 0 ? 0 : (x0 + 1 >= W ? W - 1 : x0 + 1);
                    int i00 = (y0c * W + x0c) * 3;
                    int i10 = (y0c * W + x1c) * 3;
                    int i01 = (y1c * W + x0c) * 3;
                    int i11 = (y1c * W + x1c) * 3;
                    float w00 = (1 - wx) * (1 - wy), w10 = wx * (1 - wy), w01 = (1 - wx) * wy, w11 = wx * wy;
                    int o = (y * ModelSize + x) * 3;
                    float r = rgb[i00] * w00 + rgb[i10] * w10 + rgb[i01] * w01 + rgb[i11] * w11;
                    float g = rgb[i00 + 1] * w00 + rgb[i10 + 1] * w10 + rgb[i01 + 1] * w01 + rgb[i11 + 1] * w11;
                    float b = rgb[i00 + 2] * w00 + rgb[i10 + 2] * w10 + rgb[i01 + 2] * w01 + rgb[i11 + 2] * w11;
                    dst[o] = r; dst[o + 1] = g; dst[o + 2] = b;
                    if (r > maxVal) maxVal = r;
                    if (g > maxVal) maxVal = g;
                    if (b > maxVal) maxVal = b;
                }
            }
            if (maxVal <= 1e-3f) maxVal = 1f;
            int plane = ModelSize * ModelSize;
            for (int i = 0; i < plane; i++)
            {
                int o = i * 3;
                dst[o] = (dst[o] / maxVal - Mean[0]) / Std[0];
                dst[o + 1] = (dst[o + 1] / maxVal - Mean[1]) / Std[1];
                dst[o + 2] = (dst[o + 2] / maxVal - Mean[2]) / Std[2];
            }
        }

        private static void FillInputTensor(float[] resized, DenseTensor<float> tensor)
        {
            int plane = ModelSize * ModelSize;
            Span<float> buffer = tensor.Buffer.Span;
            for (int i = 0; i < plane; i++)
            {
                int o = i * 3;
                buffer[i] = resized[o];
                buffer[plane + i] = resized[o + 1];
                buffer[plane * 2 + i] = resized[o + 2];
            }
        }

        /// <summary>把模型输出的蒙版双线性放大到原分辨率，写入 RGBA 帧的 Alpha 通道，RGB 保持原画面。</summary>
        private static void ApplyMask(byte[] rgb, byte[] rgba, int W, int H, float[] mask, int maskW, int maskH)
        {
            float mx = (float)maskW / W;
            float my = (float)maskH / H;
            for (int y = 0; y < H; y++)
            {
                float fy = (y + 0.5f) * my - 0.5f;
                int y0 = (int)Math.Floor(fy);
                float wy = fy - y0;
                int y0c = y0 < 0 ? 0 : (y0 >= maskH ? maskH - 1 : y0);
                int y1c = y0 + 1 < 0 ? 0 : (y0 + 1 >= maskH ? maskH - 1 : y0 + 1);
                int row0 = y0c * maskW;
                int row1 = y1c * maskW;
                int rgbRow = y * W * 3;
                int rgbaRow = y * W * 4;
                for (int x = 0; x < W; x++)
                {
                    float fx = (x + 0.5f) * mx - 0.5f;
                    int x0 = (int)Math.Floor(fx);
                    float wx = fx - x0;
                    int x0c = x0 < 0 ? 0 : (x0 >= maskW ? maskW - 1 : x0);
                    int x1c = x0 + 1 < 0 ? 0 : (x0 + 1 >= maskW ? maskW - 1 : x0 + 1);
                    float v = mask[row0 + x0c] * (1 - wx) * (1 - wy) +
                              mask[row0 + x1c] * wx * (1 - wy) +
                              mask[row1 + x0c] * (1 - wx) * wy +
                              mask[row1 + x1c] * wx * wy;
                    if (v < 0) v = 0; else if (v > 1) v = 1;
                    int si = rgbRow + x * 3;
                    int di = rgbaRow + x * 4;
                    rgba[di] = rgb[si];
                    rgba[di + 1] = rgb[si + 1];
                    rgba[di + 2] = rgb[si + 2];
                    rgba[di + 3] = (byte)(v * 255f + 0.5f);
                }
            }
        }

        private static void KillQuiet(Process p)
        {
            if (p == null) return;
            try { ProcessRunner.KillTree(p); } catch { }
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }
    }
}