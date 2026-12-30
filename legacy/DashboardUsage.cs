using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SecondScreen
{
    internal sealed class UsageSnapshot
    {
        public DateTimeOffset Time;
        public Quota Five, Week;
    }

    internal sealed class AgyResult
    {
        public UsageSnapshot Snapshot;
        public string Status;
    }

    internal static class Usage
    {
        private const int JsonLimit = 256 * 1024;
        private static readonly string ClaudeCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ManHinhPhu.Native", "claude-quota.json");
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        private static object Parse(string json) { return new JavaScriptSerializer { MaxJsonLength = JsonLimit }.DeserializeObject(json); }

        private static DateTimeOffset? Timestamp(object input)
        {
            double? unix = Data.Number(input);
            if (unix > 0 && unix <= 253402300799) return DateTimeOffset.FromUnixTimeSeconds((long)unix.Value);
            var text = input as string;
            DateTimeOffset iso;
            return text != null && DateTimeOffset.TryParse(text, Invariant, DateTimeStyles.AssumeUniversal, out iso) && iso > DateTimeOffset.FromUnixTimeSeconds(0) ? iso : (DateTimeOffset?)null;
        }

        private static Quota QuotaFromRemaining(double? remaining, object reset)
        {
            return remaining >= 0 && remaining <= 100 ? new Quota { Remaining = remaining, Reset = Timestamp(reset) } : null;
        }

        private static Quota ClaudeWindow(object window)
        {
            return QuotaFromRemaining(100 - Data.Number(Data.Get(window, "used_percentage")), Data.Get(window, "resets_at"));
        }

        public static void CaptureClaude(TextReader input, TextWriter output, string cachePath = null)
        {
            cachePath = cachePath ?? ClaudeCache;
            try
            {
                var characters = new char[JsonLimit + 1];
                int count = input.ReadBlock(characters, 0, characters.Length);
                if (count == 0 || count > JsonLimit) return;
                object payload = Parse(new string(characters, 0, count));
                object limits = Data.Get(payload, "rate_limits");
                Quota five = ClaudeWindow(Data.Get(limits, "five_hour"));
                Quota week = ClaudeWindow(Data.Get(limits, "seven_day"));
                if (five == null && week == null) { output.WriteLine("Claude"); return; }

                SaveClaude(new UsageSnapshot { Time = DateTimeOffset.UtcNow, Five = five, Week = week }, cachePath);
                string fiveLabel = five == null ? "" : " | 5h left " + five.Remaining.Value.ToString("0.#", Invariant) + "%";
                string weekLabel = week == null ? "" : " | 7d left " + week.Remaining.Value.ToString("0.#", Invariant) + "%";
                output.WriteLine("Claude" + fiveLabel + weekLabel);
            }
            catch (Exception error) { if (!SourceError(error)) throw; }
        }

        internal static object ClaudeData(UsageSnapshot snapshot)
        {
            if (snapshot == null) return null;
            var five = snapshot.Five;
            var week = snapshot.Week;
            return new { time = snapshot.Time.ToUnixTimeSeconds(),
                five_percent = five == null ? null : five.Remaining, five_reset = Epoch(five),
                week_percent = week == null ? null : week.Remaining, week_reset = Epoch(week) };
        }

        internal static void SaveClaude(UsageSnapshot snapshot, string cachePath = null)
        {
            if (snapshot == null || (snapshot.Five == null && snapshot.Week == null)) return;
            cachePath = cachePath ?? ClaudeCache;
            string temporary = null;
            try
            {
                var capture = ClaudeData(snapshot);
                Directory.CreateDirectory(Path.GetDirectoryName(cachePath));
                temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(capture), new UTF8Encoding(false));
                if (File.Exists(cachePath)) File.Replace(temporary, cachePath, null);
                else File.Move(temporary, cachePath);
            }
            catch (Exception error) { if (!SourceError(error)) throw; }
            finally
            {
                if (temporary != null)
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
            }
        }

        private static long? Epoch(Quota quota) { return quota != null && quota.Reset.HasValue ? quota.Reset.Value.ToUnixTimeSeconds() : (long?)null; }

        public static UsageSnapshot ReadClaude(string cachePath = null)
        {
            try
            {
                object capture = Parse(File.ReadAllText(cachePath ?? ClaudeCache));
                DateTimeOffset? time = Timestamp(Data.Get(capture, "time"));
                if (!time.HasValue || time < DateTimeOffset.UtcNow.AddDays(-7)) return null;
                return new UsageSnapshot { Time = time.Value,
                    Five = QuotaFromRemaining(Data.Number(Data.Get(capture, "five_percent")), Data.Get(capture, "five_reset")),
                    Week = QuotaFromRemaining(Data.Number(Data.Get(capture, "week_percent")), Data.Get(capture, "week_reset")) };
            }
            catch (Exception error) { if (!SourceError(error)) throw; return null; }
        }

        public static string ClaudeSettingsSnippet()
        {
            string executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Man-hinh-phu.exe").Replace('\\', '/').Replace("'", "''");
            string command = "powershell -NoProfile -Command \"Start-Process -FilePath '" + executable + "' -ArgumentList '--claude-statusline' -NoNewWindow -Wait\"";
            return "\"statusLine\": {\r\n  \"type\": \"command\",\r\n  \"command\": " + new JavaScriptSerializer().Serialize(command) + "\r\n}";
        }

        public static AgyResult Antigravity()
        {
            string executable = FindAgy();
            if (executable == null) return new AgyResult { Status = "Cài Antigravity CLI để tự cập nhật nhóm Gemini." };
            try
            {
                var start = new ProcessStartInfo(executable, "usage --json") {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardInput = true,
                    RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
                };
                start.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                using (var process = Process.Start(start))
                {
                    process.StandardInput.Close();
                    Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                    Task<string> stderr = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(12000))
                    {
                        try { process.Kill(); } catch (InvalidOperationException) { }
                        return new AgyResult { Status = "Antigravity CLI chưa trả về số liệu." };
                    }
                    if (!Task.WaitAll(new Task[] { stdout, stderr }, 1200)) return new AgyResult { Status = "Antigravity CLI chưa trả về số liệu." };
                    if (process.ExitCode != 0) return new AgyResult { Status = AgyError(stderr.Result + "\n" + stdout.Result) };
                    UsageSnapshot snapshot = ReadAgyJson(stdout.Result);
                    return new AgyResult { Snapshot = snapshot, Status = snapshot == null ? "Chưa thấy hạn mức phần trăm của nhóm Gemini." : null };
                }
            }
            catch (Exception error)
            {
                if (!SourceError(error) && !(error is Win32Exception) && !(error is AggregateException)) throw;
                return new AgyResult { Status = "Chưa đọc được hạn mức từ Antigravity CLI." };
            }
        }

        internal static string AgyError(string output)
        {
            string message = (output ?? "").ToLowerInvariant();
            // Never echo raw CLI output, which can include account-specific verification links.
            if (message.Contains("verify your account") || message.Contains("account verification"))
                return "Google yêu cầu xác minh tài khoản. Mở agy để xác minh, rồi bấm Làm mới.";
            if (message.Contains("not eligible") || message.Contains("eligibility check failed"))
                return "Tài khoản chưa đủ điều kiện. Kiểm tra trong agy hoặc đổi tài khoản Google.";
            if (message.Contains("unauthenticated") || message.Contains("sign in") || message.Contains("login") || message.Contains("log in"))
                return "Mở agy trong PowerShell, đăng nhập Google rồi bấm Làm mới.";
            if (message.Contains("unknown command") || message.Contains("unknown flag"))
                return "Cập nhật Antigravity CLI để dùng agy usage --json.";
            return "Không đọc được hạn mức. Chạy agy usage --json trong PowerShell để kiểm tra.";
        }

        internal static string FindAgy()
        {
            string preferred = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
            if (File.Exists(preferred)) return preferred;
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string directory in path.Split(Path.PathSeparator))
            {
                try
                {
                    string clean = directory.Trim().Trim('"');
                    if (!Path.IsPathRooted(clean) || clean.StartsWith("\\\\", StringComparison.Ordinal)) continue;
                    string candidate = Path.Combine(clean, "agy.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        internal static UsageSnapshot ReadAgyJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > JsonLimit) return null;
            object root = Parse(json.TrimStart('\uFEFF'));
            object data = Data.Get(Data.Get(root, "command"), "data") ?? Data.Get(root, "data") ?? root;
            var groups = Data.Get(data, "groups") as object[];
            if (groups == null) return null;
            foreach (object group in groups)
            {
                string label = new[] { "name", "label", "display_name", "group_name", "group", "group_id", "id" }
                    .Select(field => Data.Get(group, field) as string).FirstOrDefault(IsGeminiGroup);
                if (label == null) continue;
                var buckets = Data.Get(group, "buckets") as object[];
                if (buckets == null) continue;
                var snapshot = new UsageSnapshot { Time = DateTimeOffset.UtcNow };
                foreach (object bucket in buckets)
                {
                    var window = Data.Get(bucket, "window") as string;
                    if (window == null) continue;
                    string period = new string(window.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
                    object disabled = Data.Get(bucket, "disabled");
                    Quota quota = disabled is bool && (bool)disabled ? new Quota { Unavailable = true } :
                        QuotaFromRemaining(Data.Number(Data.Get(bucket, "remaining_fraction")) * 100, Data.Get(bucket, "reset_time"));
                    if (period == "5h" || period == "5hour" || period == "5hours" || period == "fivehour" || period.StartsWith("5hourlimit", StringComparison.Ordinal)) snapshot.Five = quota;
                        if (period == "7d" || period == "7day" || period == "7days" || period == "sevenday" || period == "sevendays" || period == "week" || period.StartsWith("weekly", StringComparison.Ordinal)) snapshot.Week = quota;
                }
                if (snapshot.Five != null || snapshot.Week != null) return snapshot;
            }
            return null;
        }

        private static bool IsGeminiGroup(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return false;
            string normalized = new string(label.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
            return normalized == "gemini" || normalized == "geminimodels" || normalized == "geminimodelgroup";
        }

        private static bool SourceError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is InvalidOperationException;
        }
    }
}
