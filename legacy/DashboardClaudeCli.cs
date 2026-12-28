using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace SecondScreen
{
    internal sealed class ClaudeCliResult
    {
        public UsageSnapshot Snapshot;
        public string Status;
    }

    internal static class ClaudeCli
    {
        private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        private static readonly Regex Prompt = new Regex(@"(?m)^[^\S\r\n]*[❯>][^\S\r\n]*(?:$|Try\b)", RegexOptions.CultureInvariant);
        private static readonly Regex Heading = new Regex(@"(?mi)^[ \t]*Current\s+(session|week(?:\s*\([^\r\n)]*\))?)\s*$", RegexOptions.CultureInvariant);
        private static readonly Regex Used = new Regex(@"(?<![\d.])(\d{1,3}(?:\.\d+)?)\s*%\s*used\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Reset = new Regex(@"Resets\s+(?:([A-Z][a-z]{2})\s+(\d{1,2}),?\s+)?(\d{1,2})(?::(\d{2}))?\s*(am|pm)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static ClaudeCliResult Read()
        {
            try
            {
                string binary = Locate();
                if (binary == null) return Error("Chưa tìm thấy Claude Code trên Windows.");
                string directory = TrustedDirectory();
                if (directory == null) return Error("Mở Claude Code lần đầu trong thư mục làm việc anh tin cậy.");
                using (var terminal = new ConsoleSession(binary, "--restricted --strict-mcp-config --tools \"\" --permission-mode plan", directory))
                {
                    var elapsed = Stopwatch.StartNew();
                    bool ready = false;
                    while (!terminal.Exited && elapsed.ElapsedMilliseconds < 12000)
                    {
                        string screen = terminal.Text();
                        if (screen.IndexOf("Quick safety check", StringComparison.OrdinalIgnoreCase) >= 0)
                            return Error("Claude Code cần mở một thư mục đã được anh xác nhận tin cậy.");
                        if (screen.IndexOf("Claude Code", StringComparison.OrdinalIgnoreCase) >= 0 && Prompt.IsMatch(screen))
                        { ready = true; break; }
                        Thread.Sleep(100);
                    }
                    if (!ready) return Error("Claude Code chưa mở được dòng lệnh. Kiểm tra đăng nhập Claude trên máy.");

                    // Run the built-in display command in a fresh CLI session, with model tools disabled.
                    terminal.Write("/usage\r");
                    elapsed.Restart();
                    UsageSnapshot partial = null;
                    while (!terminal.Exited && elapsed.ElapsedMilliseconds < 18000)
                    {
                        string screen = terminal.Text();
                        bool refreshInProgress = screen.IndexOf("Refreshing usage", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!refreshInProgress)
                        {
                            UsageSnapshot current = ParseScreen(screen, DateTimeOffset.Now);
                            if (current != null)
                            {
                                partial = current;
                                if (current.Five != null && current.Week != null) return new ClaudeCliResult { Snapshot = current };
                            }
                        }
                        if (screen.IndexOf("Couldn't load usage data", StringComparison.OrdinalIgnoreCase) >= 0)
                            return Error("Claude Code chưa tải được trang Usage. Kiểm tra mạng hoặc phiên đăng nhập.");
                        Thread.Sleep(130);
                    }
                    return partial == null ? Error("Trang Usage chưa trả về hạn mức của tài khoản.") : new ClaudeCliResult { Snapshot = partial };
                }
            }
            catch (Exception error)
            {
                if (!(error is IOException) && !(error is UnauthorizedAccessException) && !(error is ArgumentException) &&
                    !(error is InvalidOperationException) && !(error is Win32Exception) && !(error is COMException)) throw;
                return Error("Chưa đọc được trang Usage của Claude Code.");
            }
        }

        private static ClaudeCliResult Error(string message) { return new ClaudeCliResult { Status = message }; }

        internal static string Locate()
        {
            var locations = new List<string> {
                Path.Combine(Profile, ".local", "bin"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@anthropic-ai", "claude-code", "bin")
            };
            foreach (string item in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                string directory = item.Trim().Trim('"');
                if (string.IsNullOrEmpty(directory) || !Path.IsPathRooted(directory) || directory.StartsWith("\\\\", StringComparison.Ordinal)) continue;
                locations.Add(directory);
                locations.Add(Path.Combine(directory, "node_modules", "@anthropic-ai", "claude-code", "bin"));
            }
            return locations.Select(directory => Path.Combine(directory, "claude.exe")).FirstOrDefault(File.Exists);
        }

        private static string TrustedDirectory()
        {
            string configDirectory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            string path = string.IsNullOrWhiteSpace(configDirectory) ? Path.Combine(Profile, ".claude.json") : Path.Combine(configDirectory, ".claude.json");
            if (!File.Exists(path)) return null;
            var json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024, RecursionLimit = 100 }.DeserializeObject(File.ReadAllText(path));
            var projects = Data.Get(json, "projects") as Dictionary<string, object>;
            if (projects == null) return null;
            return projects.Where(project => object.Equals(Data.Get(project.Value, "hasTrustDialogAccepted"), true))
                .Select(project => project.Key).Where(directory => Path.IsPathRooted(directory) && Directory.Exists(directory))
                .OrderBy(directory => directory.Length).FirstOrDefault();
        }

        internal static UsageSnapshot ParseScreen(string screen, DateTimeOffset now)
        {
            var usage = new UsageSnapshot { Time = now };
            MatchCollection headings = Heading.Matches(screen);
            for (int i = 0; i < headings.Count; i++)
            {
                Match heading = headings[i];
                string label = Regex.Replace(heading.Groups[1].Value, @"\s+", " ").ToLowerInvariant();
                bool session = label == "session";
                if (!session && label != "week" && label != "week (all models)") continue;
                int start = heading.Index + heading.Length;
                int end = i + 1 < headings.Count ? headings[i + 1].Index : screen.Length;
                string section = screen.Substring(start, Math.Min(320, end - start));
                Match fraction = Used.Match(section);
                if (!fraction.Success) continue;
                double? used = Data.Number(fraction.Groups[1].Value);
                if (!used.HasValue || used < 0 || used > 100) continue;
                var quota = new Quota { Remaining = 100 - used, Reset = ResetTime(Reset.Match(section), now) };
                if (session) usage.Five = quota;
                else usage.Week = quota;
            }
            return usage.Five == null && usage.Week == null ? null : usage;
        }

        private static DateTimeOffset? ResetTime(Match reset, DateTimeOffset now)
        {
            if (!reset.Success) return null;
            int hour = int.Parse(reset.Groups[3].Value, CultureInfo.InvariantCulture);
            int minute = reset.Groups[4].Success ? int.Parse(reset.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
            if (hour < 1 || hour > 12 || minute > 59) return null;
            hour = hour % 12 + (reset.Groups[5].Value.Equals("pm", StringComparison.OrdinalIgnoreCase) ? 12 : 0);
            DateTime day = now.Date;
            if (reset.Groups[1].Success)
            {
                DateTime month;
                if (!DateTime.TryParseExact(reset.Groups[1].Value, "MMM", CultureInfo.InvariantCulture, DateTimeStyles.None, out month)) return null;
                int dayNumber = int.Parse(reset.Groups[2].Value, CultureInfo.InvariantCulture);
                int year = day.Year + (day.Month == 12 && month.Month == 1 ? 1 : 0);
                if (dayNumber < 1 || dayNumber > DateTime.DaysInMonth(year, month.Month)) return null;
                day = new DateTime(year, month.Month, dayNumber);
            }
            DateTime time = day.AddHours(hour).AddMinutes(minute);
            if (!reset.Groups[1].Success && time < now.DateTime.AddMinutes(-1)) time = time.AddDays(1);
            return new DateTimeOffset(time, TimeZoneInfo.Local.GetUtcOffset(time));
        }
    }
}
