using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace VideoGrab.Core
{
    /// <summary>Chrome / Edge Native Messaging 宿主：从 stdin 读取 4 字节长度前缀的 JSON，调用本地 VideoGrab 执行下载。</summary>
    internal static class NativeHost
    {
        public static void Run()
        {
            try
            {
                Stream input = Console.OpenStandardInput();
                Stream output = Console.OpenStandardOutput();
                while (true)
                {
                    byte[] lenBuf = ReadExact(input, 4);
                    if (lenBuf == null) break;
                    int len = BitConverter.ToInt32(lenBuf, 0);
                    if (len <= 0 || len > 1024 * 1024) break;
                    byte[] body = ReadExact(input, len);
                    if (body == null) break;
                    string json = Encoding.UTF8.GetString(body);
                    string response = Handle(json);
                    byte[] outBytes = Encoding.UTF8.GetBytes(response);
                    byte[] outLen = BitConverter.GetBytes(outBytes.Length);
                    output.Write(outLen, 0, 4);
                    output.Write(outBytes, 0, outBytes.Length);
                    output.Flush();
                }
            }
            catch
            {
                // 宿主进程退出不影响主程序
            }
        }

        private static byte[] ReadExact(Stream s, int count)
        {
            byte[] buf = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = s.Read(buf, read, count - read);
                if (n <= 0) return null;
                read += n;
            }
            return buf;
        }

        private static string Handle(string json)
        {
            var resp = new Dictionary<string, object>();
            try
            {
                IDictionary<string, object> o = MiniJson.AsObj(MiniJson.Parse(json));
                string action = MiniJson.GetStr(o, "action") ?? "";
                if (action == "ping")
                {
                    resp["ok"] = true;
                    resp["version"] = typeof(NativeHost).Assembly.GetName().Version.ToString(3);
                    return MiniJson.Serialize(resp);
                }
                if (action == "download")
                {
                    string url = (MiniJson.GetStr(o, "url") ?? "").Trim();
                    if (!(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                          url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                    {
                        resp["ok"] = false;
                        resp["error"] = "只支持 http/https 链接";
                        return MiniJson.Serialize(resp);
                    }
                    if (url.IndexOf('"') >= 0)
                    {
                        resp["ok"] = false;
                        resp["error"] = "链接格式无效";
                        return MiniJson.Serialize(resp);
                    }
                    string exe = Process.GetCurrentProcess().MainModule.FileName;
                    var psi = new ProcessStartInfo(exe, "--download \"" + url + "\"")
                    {
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory
                    };
                    Process.Start(psi);
                    resp["ok"] = true;
                    resp["message"] = "已发送到 VideoGrab";
                    return MiniJson.Serialize(resp);
                }
                resp["ok"] = false;
                resp["error"] = "未知操作：" + action;
            }
            catch (Exception ex)
            {
                resp["ok"] = false;
                resp["error"] = ex.Message;
            }
            return MiniJson.Serialize(resp);
        }
    }
}