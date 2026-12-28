using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace SecondScreen
{
    public sealed class OracleSshProfile
    {
        public string Host { get; set; }
        public string User { get; set; }
        public string KeyFile { get; set; }
        public int Port { get; set; }
        public int LocalPort { get; set; }
        // An absent mode denotes the original, forwarded Linux service.
        public string Mode { get; set; }
        internal bool Direct { get { return Mode == "linux" || Mode == "windows"; } }
        internal string MetricsUrl
        {
            get
            {
                if (Direct) return "ssh://" + (Host.Contains(":") ? "[" + Host + "]" : Host) + ":" + Port.ToString(CultureInfo.InvariantCulture) + "/" + Mode;
                return "http://127.0.0.1:" + LocalPort.ToString(CultureInfo.InvariantCulture) + "/metrics";
            }
        }
    }

    internal sealed partial class OracleTunnel : IDisposable
    {
        private const int MetricsPort = 18765;
        private const int MetricsUnavailable = 23;
        private static readonly string SshExe = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        // Published IPv4 ranges of the shared Cloudflare proxy, not an access policy.
        // https://www.cloudflare.com/ips-v4/
        private static readonly string[] CloudflareIpv4 = {
            "173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18",
            "108.162.192.0/18", "190.93.240.0/20", "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17",
            "162.158.0.0/15", "104.16.0.0/13", "104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22"
        };
        internal const string CloudflareHint = "Đây có thể là IP proxy Cloudflare. Dùng IP gốc hoặc tên máy SSH do nhà cung cấp VPS cấp.";
        private Process process;
        private DateTime nextAttempt;
        private string lastError;
        public string LastError { get { return lastError; } }

        public static bool IsHost(string host)
        {
            IPAddress address;
            if (IPAddress.TryParse(host, out address)) return true;
            return !string.IsNullOrEmpty(host) && host.Length <= 253 &&
                host.Split('.').All(part => Regex.IsMatch(part, @"\A[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\z"));
        }

        public static bool IsUser(string user) { return user != null && Regex.IsMatch(user, @"\A[a-zA-Z_][a-zA-Z0-9_.-]{0,63}\z"); }

        internal static bool IsCloudflareProxyIpv4(string host)
        {
            IPAddress address;
            if (!IPAddress.TryParse(host, out address)) return false;
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            if (address.AddressFamily != AddressFamily.InterNetwork) return false;
            uint target = AddressNumber(address);
            foreach (string range in CloudflareIpv4)
            {
                string[] parts = range.Split('/');
                uint mask = uint.MaxValue << (32 - int.Parse(parts[1], CultureInfo.InvariantCulture));
                if ((target & mask) == AddressNumber(IPAddress.Parse(parts[0]))) return true;
            }
            return false;
        }

        private static uint AddressNumber(IPAddress address)
        {
            byte[] octets = address.GetAddressBytes();
            return (uint)octets[0] << 24 | (uint)octets[1] << 16 | (uint)octets[2] << 8 | octets[3];
        }

        public static int FindLocalPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, MetricsPort);
            try { listener.Start(); }
            catch (SocketException) { listener.Stop(); listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); }
            try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
        }

        public void KeepOpen(OracleSshProfile profile)
        {
            if (DateTime.UtcNow < nextAttempt || (process != null && !process.HasExited)) return;
            DisposeProcess();
            nextAttempt = DateTime.UtcNow.AddSeconds(30);
            try
            {
                var start = StartInfo(profile, false);
                process = Process.Start(start);
                lastError = null;
                process.ErrorDataReceived += (sender, args) =>
                {
                    if (sender != process || string.IsNullOrWhiteSpace(args.Data)) return;
                    if (args.Data.IndexOf("Permission denied", StringComparison.OrdinalIgnoreCase) >= 0)
                        lastError = "SSH chưa xác thực được. Kiểm tra khóa hoặc nạp khóa vào ssh-agent.";
                    else if (args.Data.IndexOf("host key", StringComparison.OrdinalIgnoreCase) >= 0)
                        lastError = "SSH chưa xác minh được máy chủ. Mở lại thiết lập VPS.";
                    else if (args.Data.IndexOf("Address already in use", StringComparison.OrdinalIgnoreCase) >= 0)
                        lastError = "Cổng trên Windows đang bận. Mở lại thiết lập VPS để chọn cổng trống.";
                    else if (lastError == null) lastError = "Chưa mở được kết nối SSH tới VPS.";
                };
                process.BeginErrorReadLine();
            }
            catch (Exception error)
            {
                if (!(error is Win32Exception) && !(error is IOException) && !(error is ArgumentException) && !(error is InvalidOperationException)) throw;
                lastError = error is Win32Exception || error is FileNotFoundException ? "Kiểm tra OpenSSH Client và tệp khóa trên Windows." : "Chưa mở được kết nối SSH tới VPS.";
                DisposeProcess();
            }
        }

        public void Restart()
        {
            DisposeProcess();
            nextAttempt = DateTime.MinValue;
            lastError = null;
        }

        private void DisposeProcess()
        {
            Process old = process;
            process = null;
            if (old == null) return;
            try { if (!old.HasExited) old.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            finally { old.Dispose(); }
        }

        public void Dispose() { DisposeProcess(); }

        public static async Task<string> Prepare(OracleSshProfile profile, bool install)
        {
            return await Task.Run(() =>
            {
                string logPath = Path.Combine(Path.GetTempPath(), "man-hinh-phu-ssh-" + Guid.NewGuid().ToString("N") + ".log");
                try
                {
                    var start = StartInfo(profile, true, profile.Direct ? (profile.Mode == "windows" ? "whoami" : "python3 --version") : RemoteCommand(install));
                    start.Arguments = "-E " + QuoteArgument(logPath) + " " + start.Arguments;
                    using (var ssh = Process.Start(start))
                    {
                        if (ssh.WaitForExit(600000))
                        {
                            if (ssh.ExitCode == 0) return null;
                            string log = "";
                            try { log = File.ReadAllText(logPath); }
                            catch (IOException) { }
                            catch (UnauthorizedAccessException) { }
                            if (profile.Direct && ssh.ExitCode != 255)
                                return profile.Mode == "windows" ? "Kiểm tra hệ điều hành và quyền chạy lệnh qua SSH." : "VPS Linux cần có Python 3 để đọc trực tiếp.";
                            return SetupError(ssh.ExitCode, log, profile.Host, install);
                        }
                        try { ssh.Kill(); } catch (InvalidOperationException) { }
                        return "Phiên SSH hết thời gian chờ. Anh có thể mở lại và trả lời yêu cầu xác nhận trong cửa sổ SSH.";
                    }
                }
                finally
                {
                    try { File.Delete(logPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            });
        }

        internal static string SetupError(int exitCode, string log, string host, bool install)
        {
            if (exitCode == MetricsUnavailable)
                return "SSH đã kết nối. Bộ thu thập chưa trả số liệu ở cổng 18765 trên VPS.";
            if (exitCode != 255)
                return install ? "SSH đã kết nối nhưng bước cài bộ thu thập thất bại. Kiểm tra quyền sudo, Python 3 và dịch vụ systemd." :
                    "SSH đã kết nối nhưng VPS chưa chạy được lệnh kiểm tra bộ thu thập.";
            if (Contains(log, "REMOTE HOST IDENTIFICATION HAS CHANGED") || Contains(log, "host key verification failed"))
                return "SSH chưa xác minh được máy chủ. Đối chiếu dấu vân tay máy trước khi kết nối lại.";
            if (Contains(log, "bad permissions") || Contains(log, "unprotected private key file") || Contains(log, "invalid format"))
                return "OpenSSH chưa dùng được tệp khóa. Kiểm tra định dạng tệp và quyền truy cập của khóa riêng.";
            if (Contains(log, "Permission denied"))
                return "VPS từ chối đăng nhập SSH. Kiểm tra tài khoản SSH và tệp khóa tương ứng với VPS.";
            if (IsCloudflareProxyIpv4(host)) return CloudflareHint;
            if (Contains(log, "Could not resolve hostname")) return "Windows không phân giải được tên máy SSH. Kiểm tra lại tên máy hoặc dùng địa chỉ IP.";
            if (Contains(log, "Connection refused")) return "Máy chủ từ chối cổng SSH. Kiểm tra cổng SSH đang dùng trên VPS.";
            if (Contains(log, "timed out") || Contains(log, "No route to host") || Contains(log, "Network is unreachable"))
                return "Không tới được cổng SSH. Kiểm tra IP hoặc tên máy, cổng và tường lửa của VPS.";
            return "OpenSSH chưa thiết lập được phiên. Kiểm tra địa chỉ, cổng và thông báo trong cửa sổ SSH.";
        }

        private static bool Contains(string message, string part) { return message.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; }

        private static ProcessStartInfo StartInfo(OracleSshProfile profile, bool foreground, string remoteCommand = null)
        {
            if (!File.Exists(SshExe)) throw new FileNotFoundException("Cần bật OpenSSH Client trong Windows Optional Features.");
            if (!IsHost(profile.Host) || !IsUser(profile.User) || profile.Port < 1 || profile.Port > 65535 ||
                (!foreground && !profile.Direct && (profile.LocalPort < 1 || profile.LocalPort > 65535))) throw new ArgumentException("Thông tin SSH chưa hợp lệ.");
            if (!string.IsNullOrWhiteSpace(profile.KeyFile) && !File.Exists(profile.KeyFile)) throw new FileNotFoundException("Không tìm thấy tệp khóa SSH đã chọn.");
            var args = new List<string> { "-a", "-x", "-o", "ConnectTimeout=10", "-p", profile.Port.ToString(CultureInfo.InvariantCulture) };
            if (!string.IsNullOrWhiteSpace(profile.KeyFile)) args.AddRange(new[] { "-o", "IdentitiesOnly=yes", "-i", profile.KeyFile });
            if (foreground) args.AddRange(new[] { "-tt", "-o", "StrictHostKeyChecking=ask", "-o", "BatchMode=no" });
            else if (profile.Direct) args.AddRange(new[] { "-T", "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes", "-o", "ServerAliveInterval=20", "-o", "ServerAliveCountMax=3" });
            else args.AddRange(new[] { "-N", "-T", "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes", "-o", "ExitOnForwardFailure=yes",
                "-o", "ServerAliveInterval=20", "-o", "ServerAliveCountMax=3", "-L", "127.0.0.1:" + profile.LocalPort + ":127.0.0.1:" + MetricsPort });
            args.Add(profile.User + "@" + profile.Host);
            if (foreground || profile.Direct) args.Add(remoteCommand);
            return new ProcessStartInfo(SshExe, string.Join(" ", args.Select(QuoteArgument))) { UseShellExecute = false, CreateNoWindow = !foreground, RedirectStandardError = !foreground,
                WindowStyle = foreground ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden };
        }

        internal static string QuoteArgument(string value)
        {
            if (value.Length > 0 && !value.Any(ch => char.IsWhiteSpace(ch) || ch == '"')) return value;
            var quoted = new StringBuilder("\"");
            int slashes = 0;
            foreach (char character in value)
            {
                if (character == '\\') { slashes++; continue; }
                if (character == '"') quoted.Append('\\', slashes + 1);
                quoted.Append('\\', slashes).Append(character);
                slashes = 0;
            }
            return quoted.Append('\\', slashes * 2).Append('"').ToString();
        }

        internal static string RemoteCommand(bool install)
        {
            // The command is built only from bundled files and fixed commands. SSH host and key are separate arguments.
            var script = new StringBuilder("set -eu\n");
            if (install)
            {
                script.AppendLine("as_root() { if [ \"$(id -u)\" = 0 ]; then \"$@\"; else sudo \"$@\"; fi; }");
                script.AppendLine("if ! command -v python3 >/dev/null 2>&1; then");
                script.AppendLine("  if command -v dnf >/dev/null 2>&1; then as_root dnf -y install python3;");
                script.AppendLine("  elif command -v apt-get >/dev/null 2>&1; then as_root apt-get update; as_root apt-get -y install python3;");
                script.AppendLine("  else echo 'Python 3 is required.'; exit 1; fi");
                script.AppendLine("fi");
                script.AppendLine("staging=$(mktemp -d)");
                script.AppendLine("trap 'rm -f \"$staging/oracle_metrics.py\" \"$staging/man-hinh-phu-vps.service\"; rmdir \"$staging\"' EXIT");
                script.AppendLine("printf %s '" + Embedded("OracleMetrics") + "' | base64 -d > \"$staging/oracle_metrics.py\"");
                script.AppendLine("printf %s '" + Embedded("OracleService") + "' | base64 -d > \"$staging/man-hinh-phu-vps.service\"");
                script.AppendLine("as_root install -d -m 0755 /opt/man-hinh-phu");
                script.AppendLine("as_root install -m 0644 \"$staging/oracle_metrics.py\" /opt/man-hinh-phu/oracle_metrics.py");
                script.AppendLine("as_root install -m 0644 \"$staging/man-hinh-phu-vps.service\" /etc/systemd/system/man-hinh-phu-vps.service");
                script.AppendLine("as_root systemctl daemon-reload");
                script.AppendLine("as_root systemctl enable man-hinh-phu-vps.service");
                script.AppendLine("as_root systemctl restart man-hinh-phu-vps.service");
            }
            script.AppendLine("for attempt in 1 2 3 4 5; do");
            script.AppendLine("  if python3 -c 'import json,urllib.request; data=json.load(urllib.request.urlopen(\"http://127.0.0.1:18765/metrics\", timeout=4)); assert \"cpu_percent\" in data' 2>/dev/null; then");
            script.AppendLine("    echo 'VPS metrics ready.'; exit 0;");
            script.AppendLine("  fi");
            script.AppendLine("  sleep 1");
            script.AppendLine("done");
            script.AppendLine("echo 'Metrics service is not responding on 127.0.0.1:18765.' >&2");
            script.AppendLine("exit " + MetricsUnavailable.ToString(CultureInfo.InvariantCulture));
            return "sh -c \"$(printf %s '" + Convert.ToBase64String(Encoding.UTF8.GetBytes(script.ToString().Replace("\r\n", "\n"))) + "' | base64 -d)\"";
        }

        private static string Embedded(string file)
        {
            using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
            using (var copy = new MemoryStream()) { resource.CopyTo(copy); return Convert.ToBase64String(copy.ToArray()); }
        }
    }

    internal sealed class OracleSetupWindow : Window
    {
        private readonly TextBox host, user, key, port;
        private readonly CheckBox install;
        private readonly TextBlock status;
        private const string ConnectPrompt = "Xác minh vân tay trong cửa sổ SSH. Để tự kết nối, dùng khóa SSH hoặc ssh-agent.";
        private readonly Button[] modes = new Button[3];
        private readonly TextBlock modeHint;
        private string mode;
        private readonly Button connect;
        private bool busy;
        public OracleSshProfile Result { get; private set; }

        public OracleSetupWindow(OracleSshProfile previous)
        {
            Title = "Kết nối VPS";
            Icon = Ui.AppIcon;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = 548; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            Ui.ThemeWindow(this);
            host = Field(previous == null ? "" : previous.Host);
            user = Field(previous == null ? "" : previous.User);
            port = Field(previous == null ? "22" : previous.Port.ToString(CultureInfo.InvariantCulture));
            key = Field(previous == null ? "" : previous.KeyFile);
            install = Ui.Switch("Cài hoặc cập nhật dịch vụ trên VPS Linux", false);
            var choices = Ui.Columns(-1, 7, -1, 7, -1);
            var labels = new[] { "Linux", "Windows Server", "Dịch vụ Linux" };
            var values = new[] { "linux", "windows", "service" };
            for (int i = 0; i < modes.Length; i++)
            {
                int index = i;
                modes[i] = Ui.Button(labels[i], () => SelectMode(values[index]), Ui.Blue);
                modes[i].HorizontalAlignment = HorizontalAlignment.Stretch;
                Ui.Put(choices, modes[i], i * 2);
            }
            modeHint = Ui.Wrap("", 13, Ui.Muted);
            status = Ui.Wrap(ConnectPrompt, 13, Ui.Muted);
            host.TextChanged += (sender, args) =>
            {
                if (busy) return;
                bool cloudflare = OracleTunnel.IsCloudflareProxyIpv4(host.Text.Trim());
                SetStatus(cloudflare ? OracleTunnel.CloudflareHint : ConnectPrompt, cloudflare);
            };
            var login = Ui.Columns(-1, 12, 110);
            Ui.Put(login, FieldRow("Tài khoản SSH do nhà cung cấp tạo", user));
            Ui.Put(login, FieldRow("Cổng SSH", port), 2);
            var selectKey = Ui.Button("Chọn tệp…", Browse);
            var keyRow = Ui.Columns(-1, 8, 85);
            Ui.Put(keyRow, key);
            Ui.Put(keyRow, selectKey, 2);
            connect = Ui.Button("Kết nối", Connect, Ui.Blue, filled: true);
            connect.IsDefault = true;
            var cancel = Ui.Button("Đóng", () => Close());
            var buttons = Ui.Horizontal(cancel, Ui.Space(8), connect);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            SelectMode(previous == null ? "linux" : previous.Direct ? previous.Mode : "service");
            Content = Ui.Panel(Ui.Vertical(Ui.Text("Kết nối VPS", 22, Ui.Ink, true), Ui.Space(0, 12),
                choices, Ui.Space(0, 8), modeHint, Ui.Space(0, 14),
                FieldRow("IPv4, IPv6 hoặc tên máy chủ SSH", host), Ui.Space(0, 10), login, Ui.Space(0, 10),
                FieldRow("Khóa SSH riêng · Để trống nếu dùng khóa mặc định hoặc ssh-agent", keyRow), Ui.Space(0, 10), install,
                Ui.Space(0, 8), status, Ui.Space(0, 14), buttons));
            Closing += (sender, args) => { if (busy) args.Cancel = true; };
        }

        private void SelectMode(string value)
        {
            if (busy) return;
            mode = value;
            int selected = mode == "linux" ? 0 : mode == "windows" ? 1 : 2;
            for (int i = 0; i < modes.Length; i++)
            {
                modes[i].Background = i == selected ? Ui.Blue : Ui.Control;
                modes[i].Foreground = i == selected ? Ui.Background : Ui.Ink;
            }
            install.Visibility = selected == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (selected != 2) install.IsChecked = false;
            modeHint.Text = selected == 0 ? "Đọc trực tiếp qua SSH với Python 3 và /proc. Không cần cài dịch vụ hay dùng sudo." :
                selected == 1 ? "Cần OpenSSH Server, PowerShell và quyền đọc CIM trên VPS. Dùng cổng SSH, không dùng cổng Remote Desktop." :
                "Dùng bộ thu thập qua đường hầm SSH. Chỉ bật cài đặt khi cần. Cài đặt cần quyền root hoặc sudo, Python 3 và systemd.";
        }

        private static TextBox Field(string value)
        {
            return new TextBox { Text = value ?? "", Background = Ui.Control, Foreground = Ui.Ink, CaretBrush = Ui.Ink,
                BorderBrush = Ui.Line, FontSize = 14, Padding = new Thickness(7, 5, 7, 5) };
        }

        private static FrameworkElement FieldRow(string label, FrameworkElement input)
        {
            return Ui.Vertical(Ui.Text(label, 13, Ui.Muted), Ui.Space(0, 4), input);
        }

        private void Browse()
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Chọn khóa riêng SSH trên máy", Filter = "Tất cả tệp (*.*)|*.*", CheckFileExists = true };
            if (picker.ShowDialog(this) == true) key.Text = picker.FileName;
        }

        private async void Connect()
        {
            if (busy) return;
            int sshPort;
            string address = host.Text.Trim(), account = user.Text.Trim(), identity = key.Text.Trim();
            if (!OracleTunnel.IsHost(address) || !OracleTunnel.IsUser(account) || !int.TryParse(port.Text, out sshPort) || sshPort < 1 || sshPort > 65535)
            {
                SetStatus("Kiểm tra IP, tài khoản SSH và số cổng trước khi kết nối.", true);
                return;
            }
            busy = true;
            connect.IsEnabled = false;
            foreach (var input in new Control[] { host, user, port, key, install }) input.IsEnabled = false;
            SetStatus("Đang mở phiên SSH. Xem cửa sổ SSH nếu cần xác minh máy chủ hoặc nhập mật khẩu khóa.", false);
            try
            {
                var profile = new OracleSshProfile { Host = address, User = account, KeyFile = identity, Port = sshPort,
                    Mode = mode, LocalPort = mode == "service" ? OracleTunnel.FindLocalPort() : 0 };
                string error = await OracleTunnel.Prepare(profile, !profile.Direct && install.IsChecked == true);
                if (error == null && profile.Direct)
                {
                    SetStatus("Đang kiểm tra số liệu và khả năng tự kết nối qua SSH…", false);
                    using (var test = new OracleTunnel())
                    {
                        try { await test.ReadDirect(profile); }
                        catch (IOException) { error = test.LastError ?? "Chưa đọc được số liệu qua SSH."; }
                    }
                }
                if (error == null) Result = profile;
                else SetStatus(error, true);
            }
            catch (FileNotFoundException error) { SetStatus(error.Message, true); }
            catch (SocketException) { SetStatus("Windows chưa tìm được cổng nội bộ để mở đường hầm.", true); }
            catch (Win32Exception) { SetStatus("Windows chưa chạy được OpenSSH Client.", true); }
            finally
            {
                busy = false; connect.IsEnabled = true;
                foreach (var input in new Control[] { host, user, port, key, install }) input.IsEnabled = true;
            }
            if (Result != null) DialogResult = true;
        }

        private void SetStatus(string message, bool error) { status.Text = message; status.Foreground = error ? Ui.Orange : Ui.Muted; }
    }
}
