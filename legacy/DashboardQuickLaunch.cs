using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace SecondScreen
{
    internal sealed class QuickLaunchEditor : Window
    {
        private static readonly string[] Keys = { "explorer", "browser", "chatgpt", "code", "settings" };
        private static readonly string[] Labels = { "Explorer", "Trình duyệt", "ChatGPT", "VS Code", "Cài đặt" };

        public static IEnumerable<KeyValuePair<string, string>> Presets
        {
            get { return Keys.Select((key, index) => new KeyValuePair<string, string>(key, Labels[index])); }
        }

        public QuickLaunchEditor(Settings settings)
        {
            Title = "Tùy chỉnh mở nhanh";
            Width = 430;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Icon = Ui.AppIcon;
            Ui.ThemeWindow(this);

            var toggles = new Dictionary<string, CheckBox>();
            var list = Ui.Vertical();
            foreach (var entry in Presets)
            {
                var toggle = Ui.Switch(entry.Value, !(settings.QuickLaunchHidden ?? new string[0]).Contains(entry.Key));
                toggle.Margin = new Thickness(0, 0, 0, 8);
                toggles.Add(entry.Key, toggle);
                list.Children.Add(toggle);
            }
            var name = Input("Tên lối tắt", settings.QuickLaunchName, 24);
            var target = Input("Đường dẫn hoặc URL", settings.QuickLaunchTarget, 512);
            var browse = Ui.Button("Chọn tệp", () =>
            {
                var dialog = new OpenFileDialog { Filter = "Ứng dụng và lối tắt|*.exe;*.lnk|Tất cả tệp|*.*" };
                if (dialog.ShowDialog(this) == true)
                {
                    target.Text = dialog.FileName;
                    if (name.Text.Trim().Length == 0)
                    {
                        string label = Path.GetFileNameWithoutExtension(dialog.FileName);
                        name.Text = label.Substring(0, Math.Min(label.Length, name.MaxLength));
                    }
                }
            }, Ui.Blue);
            var error = Ui.Wrap("", 12, Ui.Red);
            var save = Ui.Button("Xong", () =>
            {
                string label = name.Text.Trim(), destination = target.Text.Trim();
                if (destination.Length != 0 && (label.Length == 0 || !AllowedTarget(destination)))
                {
                    error.Text = "Nhập tên và chọn một tệp, thư mục hoặc địa chỉ web hợp lệ.";
                    return;
                }
                settings.QuickLaunchHidden = toggles.Where(item => item.Value.IsChecked != true).Select(item => item.Key).ToArray();
                settings.QuickLaunchName = destination.Length == 0 ? null : label;
                settings.QuickLaunchTarget = destination.Length == 0 ? null : destination;
                DialogResult = true;
            }, Ui.Blue, filled: true);
            save.IsDefault = true;
            var cancel = Ui.Button("Hủy", () => DialogResult = false);
            cancel.IsCancel = true;
            Content = new Border { Padding = new Thickness(18), Child = Ui.Vertical(
                list, Ui.Space(0, 6), Ui.Text("Lối tắt riêng", 13, Ui.Ink, true), Ui.Space(0, 5),
                Ui.Text("Tên", 11, Ui.Muted), name, Ui.Space(0, 5),
                Ui.Text("Đường dẫn hoặc URL", 11, Ui.Muted), Ui.Row(target, Ui.Horizontal(Ui.Space(6), browse)),
                error, Ui.Space(0, 8), Ui.Row(Ui.Space(0), Ui.Horizontal(cancel, Ui.Space(6), save))) };
        }

        private static TextBox Input(string label, string value, int limit)
        {
            var box = new TextBox { Text = value ?? "", MaxLength = limit, Padding = new Thickness(6),
                Background = Ui.Inset, Foreground = Ui.Ink, BorderBrush = Ui.Line, CaretBrush = Ui.Ink };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            return box;
        }

        private static bool AllowedTarget(string target)
        {
            Uri uri;
            if (Uri.TryCreate(target, UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)) return true;
            return Path.IsPathRooted(target) && (File.Exists(target) || Directory.Exists(target));
        }

        public static void Open(string key, string custom)
        {
            string target;
            switch (key)
            {
                case "explorer": target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"); break;
                case "browser": target = "https://www.google.com/"; break;
                case "chatgpt": target = "https://chatgpt.com/"; break;
                case "settings": target = "ms-settings:"; break;
                case "code":
                    target = new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                        .Select(folder => Path.Combine(Environment.GetFolderPath(folder),
                            folder == Environment.SpecialFolder.LocalApplicationData ? @"Programs\Microsoft VS Code\Code.exe" : @"Microsoft VS Code\Code.exe"))
                        .FirstOrDefault(File.Exists) ?? "vscode://";
                    break;
                default:
                    if (string.IsNullOrWhiteSpace(custom) || !AllowedTarget(custom)) throw new FileNotFoundException();
                    target = custom;
                    break;
            }
            using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })) { }
        }
    }
}
