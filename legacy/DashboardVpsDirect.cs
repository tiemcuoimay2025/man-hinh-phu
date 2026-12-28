using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace SecondScreen
{
    internal sealed partial class OracleTunnel
    {
        internal static string DirectCommand(bool windows)
        {
            if (windows) return "powershell.exe -NoLogo -NoProfile -NonInteractive -Command -";
            return "python3 -u -c 'import base64;exec(base64.b64decode(\"" + Embedded("OracleMetrics") + "\"))' --stdio";
        }

        internal static string SampleRequest(bool windows)
        {
            if (!windows) return "metrics";
            return Encoding.UTF8.GetString(Convert.FromBase64String(Embedded("WindowsMetrics"))).Trim().Replace("\r", "").Replace("\n", " ");
        }

        // Reuse a single SSH channel. The only input to the remote process is the bundled read-only sampler.
        public async Task<VpsSample> ReadDirect(OracleSshProfile profile)
        {
            bool windows = profile.Mode == "windows";
            var timer = Stopwatch.StartNew();
            Process current = process;
            try
            {
                if (current == null || current.HasExited)
                {
                    DisposeProcess();
                    lastError = null;
                    var info = StartInfo(profile, false, DirectCommand(windows));
                    info.RedirectStandardInput = info.RedirectStandardOutput = true;
                    info.StandardOutputEncoding = Encoding.UTF8;
                    current = process = Process.Start(info);
                    current.ErrorDataReceived += (sender, e) =>
                    {
                        if (sender != process || string.IsNullOrWhiteSpace(e.Data)) return;
                        if (Contains(e.Data, "Permission denied") || Contains(e.Data, "host key") || Contains(e.Data, "timed out"))
                            lastError = SetupError(255, e.Data, profile.Host, false);
                    };
                    current.BeginErrorReadLine();
                }
                var line = Fetch(current, SampleRequest(windows));
                if (await Task.WhenAny(line, Task.Delay(16000)) != line)
                {
                    DisposeProcess();
                    try { await line; } catch (Exception error) { if (!Data.IsRemoteError(error)) throw; }
                    throw new IOException("Timeout");
                }
                string json = await line;
                if (current != process) throw new IOException("Connection changed");
                var sample = Data.ParseVps(json, timer.Elapsed.TotalMilliseconds);
                lastError = null;
                return sample;
            }
            catch (Exception ex)
            {
                if (!Data.IsRemoteError(ex) && !(ex is Win32Exception) && !(ex is UnauthorizedAccessException)) throw;
                if (process == current || process == null)
                {
                    if (lastError == null) lastError = windows ?
                        "Kiểm tra khóa SSH, PowerShell và quyền đọc CIM trên Windows Server." :
                        "Kiểm tra khóa SSH, Python 3 và quyền đọc /proc trên Linux.";
                    DisposeProcess();
                }
                throw new IOException(lastError ?? "SSH disconnected", ex);
            }
        }

        private static async Task<string> Fetch(Process current, string request)
        {
            await current.StandardInput.WriteLineAsync(request).ConfigureAwait(false);
            await current.StandardInput.FlushAsync().ConfigureAwait(false);
            for (int i = 0; i < 8; i++)
            {
                string line = await current.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                if (line == null) break;
                if (line.TrimStart().StartsWith("{", StringComparison.Ordinal)) return line;
            }
            throw new IOException("Missing VPS sample");
        }
    }
}
