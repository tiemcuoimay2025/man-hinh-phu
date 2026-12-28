using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SecondScreen
{
    internal enum Feature
    {
        Clock, Lunar, DayProgress, Weather, Timer, Computer, Ai, Claude, Codex, Antigravity, Vps, YouTube, Footer,
        Cpu, Ram, Gpu, Temperature, Disk, Network, Uptime,
        QuickLaunch, NotchTime, NotchDate, NotchMusic, Visualizer, NotchTimer, NotchAi, Controls, DisplayPicker,
        MusicSearch, MusicShortcut, Screenshot, Recording, Gemini, Voice, Translation, Region, Speech,
        GpuAlert, CpuAlert, RamAlert, VpsAlert, AiAlert, TimerSound, TimerAlert,
        Volume, Wifi, Bluetooth, Quiet, Theme, Monitor, Output, Ask, LiveCaptions, GeminiActions, ClipboardHistory, NotchDrop
    }

    internal sealed class Settings
    {
        // Persist only opt-outs so profiles created before feature switches retain their layout.
        private readonly HashSet<Feature> disabled = new HashSet<Feature>();
        public string[] DisabledFeatures
        {
            get { return disabled.Select(item => item.ToString()).ToArray(); }
            set
            {
                disabled.Clear();
                if (value == null) return;
                foreach (string name in value)
                {
                    Feature item;
                    if (Enum.TryParse(name, out item)) disabled.Add(item);
                }
            }
        }
        internal bool On(Feature feature) { return !disabled.Contains(feature); }

        internal bool NotchOn(Feature feature) { return NotchEnabled && On(feature); }
        internal bool UsesVps { get { return (DashboardEnabled && On(Feature.Vps)) || NotchOn(Feature.VpsAlert); } }
        internal bool UsesAi { get { return (On(Feature.Claude) || On(Feature.Codex) || On(Feature.Antigravity)) &&
            ((DashboardEnabled && On(Feature.Ai)) || NotchOn(Feature.NotchAi) || NotchOn(Feature.AiAlert)); } }
        internal bool UsesMachine { get { return (DashboardEnabled && On(Feature.Computer)) || NotchOn(Feature.GpuAlert) || NotchOn(Feature.CpuAlert) || NotchOn(Feature.RamAlert); } }
        internal bool UsesVoice { get { return NotchOn(Feature.Gemini) && On(Feature.Voice); } }
        public Settings()
        {
            City = "Hà Nội"; Latitude = 21.0285; Longitude = 105.8542;
            DashboardEnabled = PetMotion = PetMeals = true;
            NotchPet = 1;
            NotchAvoidBrowserTabs = true;
            FocusMinutes = 25; BreakMinutes = 5; LongBreakMinutes = 15;
            NotchEnabled = true; GeminiReadVoiceReplies = true; NotchEdgeLight = true; CaptureSystemSound = true;
        }
        public string City { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        internal WeatherLocation Location
        {
            get { return new WeatherLocation { Name = City, Latitude = Latitude, Longitude = Longitude }; }
            set { City = value.Name; Latitude = value.Latitude; Longitude = value.Longitude; }
        }
        public string VpsUrl { get; set; }
        public string YouTubeUrl { get; set; }
        public bool UseLightTheme { get; set; }
        public bool NotchEnabled { get; set; }
        public bool DashboardEnabled { get; set; }
        public bool PetMotion { get; set; }
        public bool PetMeals { get; set; }
        public long LastPetMeal { get; set; }
        public bool NotchAttached { get; set; }
        public bool NotchSlim { get; set; }
        public bool NotchAvoidBrowserTabs { get; set; }
        public int NotchPet { get; set; }
        public string NotchDisplay { get; set; }
        public bool NotchEdgeLight { get; set; }
        public int NotchPalette { get; set; }
        public bool CaptureSystemSound { get; set; }
        public bool CaptureMicrophone { get; set; }
        public string[] QuickLaunchHidden { get; set; }
        public string QuickLaunchName { get; set; }
        public string QuickLaunchTarget { get; set; }
        public bool NotchWindowsNotifications { get; set; }
        public long NotchNotificationsClearedUtcTicks { get; set; }
        public string GeminiKeyProtected { get; set; }
        public bool GeminiReadVoiceReplies { get; set; }
        public string VpsName { get; set; }
        public OracleSshProfile Oracle { get; set; }
        public double? ClaudeFive { get; set; }
        public double? ClaudeWeek { get; set; }
        public bool ClaudeCliEnabled { get; set; }
        public bool ManualAiRefresh { get; set; }
        public double? GeminiFive { get; set; }
        public double? GeminiWeek { get; set; }
        public int FocusMinutes { get; set; }
        public int BreakMinutes { get; set; }
        public int LongBreakMinutes { get; set; }
        public TimerState Timer { get; set; }

        private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ManHinhPhu.Native", "settings.json");

        internal static bool FirstLaunch
        {
            // Upgrading a portable profile can leave settings.json in place before the guide has ever been shown.
            get { return !File.Exists(FilePath + ".welcomed"); }
        }

        internal static void MarkWelcomed()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath + ".welcomed", "1");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static Settings Load()
        {
            try { return new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
            catch (IOException) { return new Settings(); }
            catch (UnauthorizedAccessException) { return new Settings(); }
            catch (ArgumentException) { return new Settings(); }
            catch (InvalidOperationException) { return new Settings(); }
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(temporary, FilePath, null);
            else File.Move(temporary, FilePath);
        }
    }

    public sealed class TimerState
    {
        public int Completed { get; set; }
        public bool OnBreak { get; set; }
        public int Seconds { get; set; }
        public long EndUtcTicks { get; set; }
    }

    internal sealed class MachineSample
    {
        public double? Cpu, MemoryUsed, MemoryTotal, Gpu, GpuUsed, GpuTotal, Temperature, Fan, DiskUsed, DiskTotal, Down, Up;
        public TimeSpan Uptime;
        public string Drive;
    }

    internal sealed class MachineMonitor : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FileTime { public uint Low, High; public ulong Value { get { return ((ulong)High << 32) | Low; } } }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public ulong Total, Available, PageTotal, PageAvailable, VirtualTotal, VirtualAvailable, ExtendedAvailable;
        }

        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();

        private ulong lastIdle, lastTotal;
        private long lastNetwork;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private Dictionary<string, long[]> network = new Dictionary<string, long[]>();
        private readonly string nvidia = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        private DateTime nextGpu;
        private MachineSample gpu = new MachineSample();
        private readonly GpuMonitor driver = new GpuMonitor();
        private DateTime nextDisk;
        private readonly MachineSample disk = new MachineSample();
        public void Dispose() { driver.Dispose(); }

        public MachineSample Read()
        {
            return Sample(true, true, true);
        }

        internal MachineSample Sample(bool readDisk, bool readNetwork, bool readGpu)
        {
            var sample = new MachineSample();
            FileTime idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                ulong total = kernel.Value + user.Value;
                if (lastTotal != 0 && total > lastTotal && idle.Value >= lastIdle)
                    sample.Cpu = 100 * (1 - (double)(idle.Value - lastIdle) / (total - lastTotal));
                lastIdle = idle.Value;
                lastTotal = total;
            }
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (GlobalMemoryStatusEx(ref memory))
            {
                sample.MemoryTotal = memory.Total / 1073741824.0;
                sample.MemoryUsed = (memory.Total - memory.Available) / 1073741824.0;
            }
            sample.Uptime = TimeSpan.FromMilliseconds(GetTickCount64());
            if (readDisk && DateTime.UtcNow >= nextDisk) try
            {
                nextDisk = DateTime.UtcNow.AddSeconds(30);
                var systemDrive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                disk.Drive = systemDrive.Name.TrimEnd('\\');
                long total = systemDrive.TotalSize;
                disk.DiskTotal = total / 1073741824.0;
                disk.DiskUsed = (total - systemDrive.TotalFreeSpace) / 1073741824.0;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            sample.Drive = disk.Drive; sample.DiskTotal = disk.DiskTotal; sample.DiskUsed = disk.DiskUsed;
            if (readNetwork) ReadNetwork(sample);
            else lastNetwork = 0;
            if (readGpu)
            {
                if (DateTime.UtcNow >= nextGpu)
                {
                    MachineSample native = driver.Read();
                    gpu = native ?? ReadGpu();
                    nextGpu = DateTime.UtcNow.AddSeconds(native != null ? 5 : gpu.Gpu.HasValue ? 30 : 300);
                }
                sample.Gpu = gpu.Gpu;
                sample.GpuUsed = gpu.GpuUsed;
                sample.GpuTotal = gpu.GpuTotal;
                sample.Temperature = gpu.Temperature;
                sample.Fan = gpu.Fan;
            }
            return sample;
        }

        private void ReadNetwork(MachineSample sample)
        {
            var current = new Dictionary<string, long[]>();
            long now = clock.ElapsedMilliseconds;
            double down = 0, up = 0;
            try
            {
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback || adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    try
                    {
                        IPInterfaceStatistics counters = adapter.GetIPStatistics();
                        current[adapter.Id] = new[] { counters.BytesReceived, counters.BytesSent };
                        long[] previous;
                        if (!network.TryGetValue(adapter.Id, out previous)) continue;
                        down += Math.Max(0, counters.BytesReceived - previous[0]);
                        up += Math.Max(0, counters.BytesSent - previous[1]);
                    }
                    catch (NetworkInformationException) { }
                }
                if (lastNetwork > 0 && now > lastNetwork)
                {
                    sample.Down = down * 1000 / (now - lastNetwork);
                    sample.Up = up * 1000 / (now - lastNetwork);
                }
                network = current;
                lastNetwork = now;
            }
            catch (NetworkInformationException) { }

        }

        private MachineSample ReadGpu()
        {
            var result = new MachineSample();
            if (!File.Exists(nvidia)) return result;
            try
            {
                using (var process = Process.Start(new ProcessStartInfo(nvidia, "--id=0 --query-gpu=utilization.gpu,memory.used,memory.total,temperature.gpu,fan.speed --format=csv,noheader,nounits") {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true
                }))
                {
                    if (!process.WaitForExit(2200)) { process.Kill(); return result; }
                    if (process.ExitCode != 0) return result;
                    string[] values = process.StandardOutput.ReadToEnd().Trim().Split(',');
                    if (values.Length != 5) return result;
                    result.Gpu = Data.Number(values[0]);
                    result.GpuUsed = Data.Number(values[1]) / 1024;
                    result.GpuTotal = Data.Number(values[2]) / 1024;
                    result.Temperature = Data.Number(values[3]);
                    result.Fan = Data.Number(values[4]);
                }
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
            return result;
        }
    }

    internal sealed class WeatherLocation
    {
        public string Name { get; set; }
        public string Area { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public string Label { get { return string.IsNullOrWhiteSpace(Area) ? Name : Name + " · " + Area; } }
        public string Coordinates { get { return Ui.Format(Latitude, "0.#####") + " · " + Ui.Format(Longitude, "0.#####"); } }
    }

    internal sealed class WeatherSample
    {
        public double? Temperature, Humidity, Wind, Uv, High, Low;
        public int Code;
        public bool IsDay;
    }

    internal sealed class VpsSample
    {
        public string Name;
        public double? Cpu, Vcpu, MemoryUsed, MemoryTotal, DiskUsed, DiskTotal, UptimeDays, Down, Up, Latency;
        public Dictionary<string, bool> Services = new Dictionary<string, bool>();
    }

    internal sealed class Quota
    {
        public double? Remaining;
        public DateTimeOffset? Reset;
        public bool Unavailable;
    }

    internal sealed class CodexSample
    {
        public DateTimeOffset Time;
        public Quota Five, Week;
    }

    internal static class Data
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly HttpClient Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 262144 };

        public static double? Number(object value)
        {
            double number;
            if (value is bool || value == null || !double.TryParse(Convert.ToString(value, Invariant), NumberStyles.Float, Invariant, out number) || double.IsNaN(number) || double.IsInfinity(number)) return null;
            return number;
        }

        internal static object Get(object source, string key)
        {
            var dictionary = source as Dictionary<string, object>;
            object value;
            return dictionary != null && dictionary.TryGetValue(key, out value) ? value : null;
        }

        private static object At(object source, string key, int index)
        {
            var array = Get(source, key) as object[];
            return array != null && index >= 0 && index < array.Length ? array[index] : null;
        }

        public static async Task<WeatherLocation[]> SearchWeatherLocations(string query)
        {
            string url = "https://geocoding-api.open-meteo.com/v1/search?count=8&language=vi&format=json&name=" + Uri.EscapeDataString(query);
            object json = new JavaScriptSerializer().DeserializeObject(await Http.GetStringAsync(url).ConfigureAwait(false));
            var results = Get(json, "results") as object[];
            if (results == null) return new WeatherLocation[0];
            var locations = new List<WeatherLocation>();
            foreach (object result in results)
            {
                string name = Get(result, "name") as string;
                double? latitude = Number(Get(result, "latitude")), longitude = Number(Get(result, "longitude"));
                if (string.IsNullOrWhiteSpace(name) || !latitude.HasValue || !longitude.HasValue ||
                    latitude < -90 || latitude > 90 || longitude < -180 || longitude > 180) continue;
                var areas = new[] { Get(result, "admin1") as string, Get(result, "country") as string }
                    .Where(part => !string.IsNullOrWhiteSpace(part) && !name.Equals(part, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                locations.Add(new WeatherLocation { Name = name, Area = string.Join(", ", areas), Latitude = latitude.Value, Longitude = longitude.Value });
            }
            return locations.ToArray();
        }

        public static bool IsRemoteError(Exception error)
        {
            return error is HttpRequestException || error is TaskCanceledException || error is IOException || error is InvalidDataException ||
                error is InvalidOperationException || error is ArgumentException || error is WebException;
        }

        public static async Task<WeatherSample> Weather(Settings settings)
        {
            string url = string.Format(Invariant,
                "https://api.open-meteo.com/v1/forecast?latitude={0:F5}&longitude={1:F5}&current=temperature_2m,relative_humidity_2m,is_day,weather_code,wind_speed_10m&hourly=uv_index&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1",
                settings.Latitude, settings.Longitude);
            object payload = new JavaScriptSerializer().DeserializeObject(await Http.GetStringAsync(url).ConfigureAwait(false));
            object current = Get(payload, "current"), daily = Get(payload, "daily"), hourly = Get(payload, "hourly");
            double? temperature = Number(Get(current, "temperature_2m"));
            if (!temperature.HasValue) throw new InvalidDataException("Missing weather temperature");
            string timestamp = Get(current, "time") as string;
            int hour = 0;
            bool hasHour = timestamp != null && timestamp.Length >= 13 && int.TryParse(timestamp.Substring(11, 2), out hour);
            return new WeatherSample {
                Temperature = temperature, Humidity = Number(Get(current, "relative_humidity_2m")),
                Wind = Number(Get(current, "wind_speed_10m")), Code = (int)(Number(Get(current, "weather_code")) ?? -1),
                IsDay = Number(Get(current, "is_day")) == 1, High = Number(At(daily, "temperature_2m_max", 0)),
                Low = Number(At(daily, "temperature_2m_min", 0)), Uv = hasHour ? Number(At(hourly, "uv_index", hour)) : null
            };
        }

        public static async Task<VpsSample> Vps(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) || uri.UserInfo.Length > 0)
                throw new ArgumentException("Use an HTTPS metrics URL");
            var watch = Stopwatch.StartNew();
            string json = await Http.GetStringAsync(uri).ConfigureAwait(false);
            return ParseVps(json, watch.Elapsed.TotalMilliseconds);
        }

        internal static VpsSample ParseVps(string json, double elapsed)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 262144) throw new InvalidDataException("Invalid VPS response");
            object payload = new JavaScriptSerializer().DeserializeObject(json);
            if (!(payload is Dictionary<string, object>)) throw new InvalidDataException("Invalid VPS response");
            var result = new VpsSample {
                Name = Get(payload, "name") as string, Cpu = Number(Get(payload, "cpu_percent")), Vcpu = Number(Get(payload, "vcpu")),
                MemoryUsed = Number(Get(payload, "ram_used_gib")), MemoryTotal = Number(Get(payload, "ram_total_gib")),
                DiskUsed = Number(Get(payload, "disk_used_gib")), DiskTotal = Number(Get(payload, "disk_total_gib")),
                UptimeDays = Number(Get(payload, "uptime_days")), Down = Number(Get(payload, "rx_bytes_per_second")),
                Up = Number(Get(payload, "tx_bytes_per_second")), Latency = elapsed
            };
            var services = Get(payload, "services") as Dictionary<string, object>;
            if (services != null)
                foreach (var service in services.Where(pair => pair.Value is bool).Take(5))
                    result.Services[service.Key] = (bool)service.Value;
            if (!result.Cpu.HasValue && !result.MemoryTotal.HasValue && !result.DiskTotal.HasValue && !result.UptimeDays.HasValue && result.Services.Count == 0)
                throw new InvalidDataException("No VPS metrics in response");
            return result;
        }

        private static Quota ReadQuota(object limits, int minutes)
        {
            if (Number(Get(limits, "window_minutes")) != minutes) return null;
            double? used = Number(Get(limits, "used_percent"));
            if (!used.HasValue || used < 0 || used > 100) return null;
            var result = new Quota { Remaining = 100 - used.Value };
            double? reset = Number(Get(limits, "resets_at"));
            if (reset > 0 && reset <= 253402300799) result.Reset = DateTimeOffset.FromUnixTimeSeconds((long)reset.Value);
            return result;
        }

        private static string codexFileStamp;
        private static CodexSample codexCached;

        // Walk backwards in small blocks. Only decode bounded lines with a token-count event.
        private static IEnumerable<string> RecentQuotaLines(FileStream stream)
        {
            var buffer = new byte[32768];
            var line = new byte[16384];
            long cursor = stream.Length, limit = Math.Max(0, cursor - 768 * 1024);
            int length = 0;
            bool tooLong = false;
            while (cursor > limit)
            {
                int block = (int)Math.Min(buffer.Length, cursor - limit);
                cursor -= block;
                stream.Position = cursor;
                for (int read = 0; read < block;)
                {
                    int n = stream.Read(buffer, read, block - read);
                    if (n == 0) yield break;
                    read += n;
                }
                for (int i = block - 1; i >= 0; i--)
                {
                    if (buffer[i] != 10)
                    {
                        if (length < line.Length) line[line.Length - 1 - length++] = buffer[i];
                        else tooLong = true;
                    }
                    if (buffer[i] != 10 && cursor + i != 0) continue;
                    if (!tooLong && length > 0)
                    {
                        int start = line.Length - length;
                        const string marker = "\"token_count\"";
                        for (int j = start; j <= line.Length - marker.Length; j++)
                        {
                            if (line[j] != '"') continue;
                            int k = 1;
                            while (k < marker.Length && line[j+k] == marker[k]) k++;
                            if (k != marker.Length) continue;
                            yield return Encoding.UTF8.GetString(line, start, length);
                            break;
                        }
                    }
                    length = 0; tooLong = false;
                }
            }
        }

        public static CodexSample Codex()
        {
            string codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrWhiteSpace(codexHome)) codexHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            string root = Path.Combine(codexHome, "sessions");
            var files = new List<FileInfo>();
            for (int day = 0; day < 14; day++)
            {
                string directory = Path.Combine(root, DateTime.Now.AddDays(-day).ToString("yyyy/MM/dd", Invariant));
                if (Directory.Exists(directory)) files.AddRange(new DirectoryInfo(directory).GetFiles("rollout-*.jsonl"));
            }
            var recent = files.OrderByDescending(item => item.LastWriteTimeUtc).Take(18).ToArray();
            string stamp = string.Join("|", recent.Select(f => f.FullName + ":" + f.LastWriteTimeUtc.Ticks + ":" + f.Length));
            if (codexFileStamp == stamp) return codexCached;
            bool complete = true;
            var parser = new JavaScriptSerializer { MaxJsonLength = 16384 };
            CodexSample best = null;
            foreach (FileInfo file in recent)
            {
                if (best != null && file.LastWriteTimeUtc <= best.Time.UtcDateTime) break;
                try
                {
                    using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        foreach (string line in RecentQuotaLines(stream))
                        {
                            if (!line.Contains("\"rate_limits\"")) continue;
                            object entry;
                            try { entry = parser.DeserializeObject(line); }
                            catch (ArgumentException) { continue; }
                            catch (InvalidOperationException) { continue; }
                            object eventPayload = Get(entry, "payload");
                            if (!string.Equals(Get(entry, "type") as string, "event_msg") || !string.Equals(Get(eventPayload, "type") as string, "token_count")) continue;
                            object limits = Get(eventPayload, "rate_limits");
                            string id = Get(limits, "limit_id") as string;
                            if (id != null && !string.Equals(id, "codex", StringComparison.OrdinalIgnoreCase)) continue;
                            DateTimeOffset time;
                            if (!DateTimeOffset.TryParse(Get(entry, "timestamp") as string, Invariant, DateTimeStyles.AssumeUniversal, out time)) continue;
                            if (best != null && time <= best.Time) break;
                            object primary = Get(limits, "primary"), secondary = Get(limits, "secondary");
                            Quota five = ReadQuota(primary, 300) ?? ReadQuota(secondary, 300);
                            Quota week = ReadQuota(secondary, 10080) ?? ReadQuota(primary, 10080);
                            if (five == null && week == null) continue;
                            best = new CodexSample { Time = time, Five = five, Week = week };
                            break;
                        }
                    }
                }
                catch (IOException) { complete = false; }
                catch (UnauthorizedAccessException) { complete = false; }
                catch (ArgumentException) { complete = false; }
                catch (InvalidOperationException) { complete = false; }
            }
            if (complete) { codexCached = best; codexFileStamp = stamp; }
            return best;
        }
    }
}
