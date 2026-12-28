using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using WinClipboard = Windows.ApplicationModel.DataTransfer.Clipboard;

namespace SecondScreen
{
    internal sealed class ClipEntry
    {
        internal ClipboardHistoryItem Source;
        internal string Text, PinFile;
        internal byte[] Picture;
        internal BitmapSource Thumbnail;
        internal DateTimeOffset Time;
        internal bool IsImage { get { return Picture != null; } }
        internal bool IsLink
        {
            get
            {
                Uri url;
                return Text != null && Text.Length < 4096 && Uri.TryCreate(Text.Trim(), UriKind.Absolute, out url)
                    && (url.Scheme == "https" || url.Scheme == "http");
            }
        }
        internal bool Same(ClipEntry other)
        {
            return IsImage ? other.IsImage && Picture.SequenceEqual(other.Picture) : Text == other.Text;
        }
        internal BitmapImage Decode(int size)
        {
            using (var input = new MemoryStream(Picture, false))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.StreamSource = input;
                image.CacheOption = BitmapCacheOption.OnLoad;
                if (size > 0) image.DecodePixelWidth = size;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }
    }

    // Only explicit pins are kept by the app. The Windows history remains the source for recent items.
    internal sealed class ClipboardPins
    {
        internal const int Limit = 12;
        internal const int MaxBytes = 4 * 1024 * 1024;
        private readonly string folder;
        internal ClipboardPins(string path)
        {
            folder = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ManHinhPhu.Native", "Clipboard");
        }
        internal ClipEntry Save(ClipEntry item)
        {
            var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".pin");
            byte[] data = item.IsImage ? item.Picture : Encoding.UTF8.GetBytes(item.Text);
            if (data.Length == 0 || data.Length > MaxBytes) throw new InvalidDataException();
            var payload = new byte[data.Length + 1];
            payload[0] = (byte)(item.IsImage ? 1 : 0);
            Buffer.BlockCopy(data, 0, payload, 1, data.Length);
            try
            {
                var encrypted = ProtectedData.Protect(payload, null, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(folder);
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(encrypted, 0, encrypted.Length);
            }
            finally { Array.Clear(payload, 0, payload.Length); }
            return new ClipEntry { PinFile = path, Time = DateTimeOffset.Now, Text = item.Text, Picture = item.Picture, Thumbnail = item.Thumbnail };
        }
        internal IEnumerable<ClipEntry> Load()
        {
            if (!Directory.Exists(folder)) yield break;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.pin").OrderByDescending(x => x.LastWriteTimeUtc).Take(Limit))
            {
                if (file.Length > MaxBytes + 4096) continue;
                ClipEntry pin;
                try
                {
                    byte[] data = ProtectedData.Unprotect(File.ReadAllBytes(file.FullName), null, DataProtectionScope.CurrentUser);
                    try
                    {
                        if (data.Length < 2 || data[0] > 1) continue;
                        pin = new ClipEntry { Time = file.LastWriteTimeUtc, PinFile = file.FullName };
                        if (data[0] == 0) pin.Text = Encoding.UTF8.GetString(data, 1, data.Length - 1);
                        else
                        {
                            pin.Picture = new byte[data.Length - 1];
                            Buffer.BlockCopy(data, 1, pin.Picture, 0, pin.Picture.Length);
                            pin.Thumbnail = pin.Decode(76);
                        }
                    }
                    finally { Array.Clear(data, 0, data.Length); }
                }
                catch (Exception ex) { if (!ClipboardPanel.Expected(ex)) throw; continue; }
                yield return pin;
            }
        }
    }

    internal sealed class ClipboardPanel : StackPanel
    {
        internal const string Icon = "M8,5 H5 Q4,5 4,7 V20 Q4,22 6,22 H18 Q20,22 20,20 V7 Q20,5 18,5 H16 M8,3 H16 V7 H8 Z M8,12 H16 M8,16 H14";
        private const string Pin = "M8,3 H16 M9,3 V10 L5,14 V15 H19 V14 L15,10 V3 M12,15 V22";
        private const string Trash = "M4,6 H20 M9,6 V3 H15 V6 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17";
        private const string Link = "M10,13 A5,5 0 0 1 10,6 L13,3 A5,5 0 0 1 20,10 L17,13 M14,11 A5,5 0 0 1 14,18 L11,21 A5,5 0 0 1 4,14 L7,11";
        private readonly List<ClipEntry> recent = new List<ClipEntry>(), pins = new List<ClipEntry>();
        private readonly ClipboardPins store;
        private readonly StackPanel rows = Ui.Vertical();
        private readonly TextBox query;
        private readonly TextBlock status, placeholder;
        private readonly Button recentTab, pinTab, clear, retry;
        private readonly ScrollViewer scroll;
        private readonly Action layout;
        private readonly Grid confirm;
        private readonly TextBlock question;
        private Action pending;
        private bool active, pinned, subscribed, WindowsOff;
        private int generation;
        private ClipEntry first;
        private int cursor = -1;
        private DateTime copiedUntil;
        internal ClipboardPanel(Action resize, string pinFolder = null)
        {
            layout = resize;
            store = new ClipboardPins(pinFolder);
            Resources[typeof(ScrollBar)] = SettingsWindow.CreateScrollStyle();
            query = new TextBox { Background=Brushes.Transparent, BorderThickness=new Thickness(0), Foreground=Ui.Ink,
                CaretBrush=Ui.Ink, FontFamily=Ui.AppFont, FontSize=NotchType.Body, Padding=new Thickness(0), MaxLength=140,
                VerticalContentAlignment=VerticalAlignment.Center, IsUndoEnabled=false };
            AutomationProperties.SetName(query, "Tìm trong Clipboard");
            placeholder = Ui.Text("Tìm văn bản, liên kết hoặc ảnh", NotchType.Label, Ui.Muted);
            placeholder.Margin = new Thickness(2,0,0,0);
            placeholder.IsHitTestVisible = false;
            var input = Ui.Columns(18,7,-1,5,26);
            Ui.Put(input, Ui.Icon("M10,4 A6,6 0 1 1 9.99,4 M15,15 L21,21",Ui.Muted,16));
            Ui.Put(input, query, 2); Ui.Put(input, placeholder, 2);
            retry = DynamicIsland.IconButton("M20,10 A8,8 0 1 0 19,16 M20,4 V10 H14","Làm mới Clipboard", () => Reload(), Ui.Blue,26);
            retry.Height = 24;
            Ui.Put(input,retry,4);
            Children.Add(Ui.Well(input, new Thickness(10,4,5,4)));
            recentTab = Small("Gần đây", () => Switch(false), Ui.Blue);
            pinTab = Small("Đã ghim", () => Switch(true), Ui.Blue);
            clear = Small("Xóa lịch sử", () => Confirm("Xóa lịch sử Windows (Win + V)?", ClearRecent), Ui.Red);
            clear.ToolTip = "Xóa lịch sử Windows, giữ các mục đã ghim";
            var tabs = Ui.Row(Ui.Horizontal(recentTab,Ui.Space(5),pinTab),clear);
            tabs.Margin = new Thickness(0,8,0,7);
            Children.Add(tabs);
            question = Ui.Text("",NotchType.Label,Ui.Ink,true);
            confirm = Ui.Columns(-1,5,64,5,50);
            Ui.Put(confirm,question);
            Ui.Put(confirm,Small("Hủy",Cancel,Ui.Muted),2);
            Ui.Put(confirm,Small("Xóa",() => { var action = pending; Cancel(); if (action != null) action(); },Ui.Red),4);
            confirm.Margin = new Thickness(3,0,0,7);
            confirm.Visibility = Visibility.Collapsed;
            Children.Add(confirm);
            scroll = new ScrollViewer { Content=rows, MaxHeight=243, MinHeight=98, Foreground=Ui.Muted, Focusable=false,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            Children.Add(scroll);
            status = Ui.Text("",NotchType.Caption,Ui.Muted);
            status.Margin = new Thickness(4,5,4,1);
            Children.Add(status);
            query.TextChanged += (s,e) => {
                placeholder.Visibility = query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (active) { Cancel(); Draw(true); }
            };
            query.PreviewKeyDown += (s,e) => {
                if (first == null || pending != null) return;
                if (e.Key == Key.Down || e.Key == Key.Up)
                {
                    e.Handled = true;
                    if (cursor >= 0) ((Border)rows.Children[cursor]).BorderBrush = Ui.Line;
                    cursor = Math.Max(0, Math.Min(rows.Children.Count - 1, cursor + (e.Key == Key.Down ? 1 : -1)));
                    var card = (Border)rows.Children[cursor];
                    card.BorderBrush = Ui.Blue;
                    card.BringIntoView();
                }
                else if (e.Key == Key.Enter)
                {
                    e.Handled=true;
                    Copy(cursor < 0 ? first : (ClipEntry)((Border)rows.Children[cursor]).Tag);
                }
            };
        }

        private static Button Small(string title,Action click,Brush color)
        {
            var b = Ui.Button(title,click,color);
            b.FontSize = NotchType.Label; b.Padding = new Thickness(13,3,13,3); b.Height = 27;
            return b;
        }

        internal static bool Expected(Exception e)
        {
            return e is ExternalException || e is IOException || e is UnauthorizedAccessException ||
                e is InvalidOperationException || e is ArgumentException || e is NotSupportedException ||
                e is CryptographicException || e is FormatException || e is OperationCanceledException ||
                e is InvalidDataException || e is System.Security.SecurityException;
        }

        internal void Open()
        {
            if (active) return;
            active = true;
            pinned = false;
            copiedUntil = DateTime.MinValue;
            Dispatcher.BeginInvoke(new Action(() => { if (active && IsVisible) query.Focus(); }), System.Windows.Threading.DispatcherPriority.Input);
            try { pins.AddRange(store.Load()); }
            catch (Exception e) { if (!Expected(e)) throw; }
            try { WinClipboard.HistoryChanged += HistoryChanged; subscribed = true; }
            catch (Exception e) { if (!Expected(e)) throw; }
            Reload();
        }

        internal void ClosePanel()
        {
            if (!active) return;
            active = false;
            generation++;
            if (subscribed)
            {
                try { WinClipboard.HistoryChanged -= HistoryChanged; }
                catch (Exception e) { if (!Expected(e)) throw; }
                subscribed = false;
            }
            Cancel();
            query.Clear();
            recent.Clear(); pins.Clear(); rows.Children.Clear(); first = null; cursor = -1;
            status.Text = "";
        }

        internal bool Dismiss()
        {
            if (pending != null) { Cancel(); layout(); return true; }
            if (query.Text.Length > 0) { query.Clear(); return true; }
            return false;
        }

        private void HistoryChanged(object sender, object args)
        {
            Dispatcher.BeginInvoke(new Action(() => { if (active && !pinned && pending == null) Reload(); }));
        }

        private async void Reload()
        {
            if (!active) return;
            int version = ++generation;
            Cancel();
            WindowsOff = false;
            retry.IsEnabled = false;
            if (recent.Count == 0) Message("Đang đọc lịch sử Windows…", Ui.Muted);
            try
            {
                if (!WinClipboard.IsHistoryEnabled()) { WindowsOff = true; recent.Clear(); Draw(true); return; }
                var history = await WinClipboard.GetHistoryItemsAsync();
                if (version != generation) return;
                if (history.Status != ClipboardHistoryItemsResultStatus.Success)
                { WindowsOff = true; recent.Clear(); Draw(true); return; }
                var items = new List<ClipEntry>();
                foreach (var source in history.Items.Take(25))
                {
                    if (generation != version) return;
                    try
                    {
                        var item = new ClipEntry { Time=source.Timestamp, Source=source };
                        if (source.Content.Contains(StandardDataFormats.Text))
                            item.Text = await source.Content.GetTextAsync();
                        if (generation != version) return;
                        if (string.IsNullOrWhiteSpace(item.Text) && source.Content.Contains(StandardDataFormats.Bitmap))
                        {
                            var reference = await source.Content.GetBitmapAsync();
                            using (var bytes = await reference.OpenReadAsync())
                            {
                                if (bytes.Size == 0 || bytes.Size > ClipboardPins.MaxBytes) continue;
                                using (var reader = new Windows.Storage.Streams.DataReader(bytes))
                                {
                                    uint size = (uint)bytes.Size;
                                    if (await reader.LoadAsync(size) != size) continue;
                                    item.Picture = new byte[size]; reader.ReadBytes(item.Picture);
                                }
                            }
                            item.Thumbnail = item.Decode(76);
                        }
                        if (item.IsImage || !string.IsNullOrWhiteSpace(item.Text)) items.Add(item);
                    }
                    catch (Exception e) { if (!Expected(e)) throw; }
                }
                if (version != generation) return;
                recent.Clear(); recent.AddRange(items);
                if (pending == null)
                {
                    Draw(false);
                    if (DateTime.UtcNow < copiedUntil) Message("Đã sao chép  ·  Nhấn Ctrl + V để dán", Ui.Green);
                }
            }
            catch (Exception e)
            {
                if (!Expected(e)) throw;
                if (version == generation) { recent.Clear(); Draw(true); Message("Windows chưa trả lịch sử. Bấm làm mới để thử lại.",Ui.Orange); }
            }
            finally { if (version == generation) { retry.IsEnabled=true; layout(); } }
        }

        private void Switch(bool showPins)
        {
            pinned = showPins;
            Cancel();
            Draw(true);
            if (!pinned) Reload();
        }

        private void Message(string value,Brush color)
        {
            status.Text=value; status.Foreground=color;
        }

        private void Draw(bool reset)
        {
            recentTab.Content="Gần đây  " + recent.Count;
            pinTab.Content="Đã ghim  " + pins.Count;
            recentTab.Background=pinned ? Ui.Control : Ui.Blue;
            recentTab.Foreground=pinned ? Ui.Muted : Ui.Background;
            pinTab.Background=pinned ? Ui.Blue : Ui.Control;
            pinTab.Foreground=pinned ? Ui.Background : Ui.Muted;
            string term=query.Text.Trim();
            clear.Visibility=!pinned && recent.Count > 0 && term.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            rows.Children.Clear(); first=null; cursor=-1;
            foreach (var entry in pinned ? pins : recent)
            {
                string kind=entry.IsImage ? "Ảnh" : entry.IsLink ? "Liên kết" : "Văn bản";
                if (term.Length != 0 && kind.IndexOf(term,StringComparison.CurrentCultureIgnoreCase)<0 &&
                    (entry.Text ?? "").IndexOf(term,StringComparison.CurrentCultureIgnoreCase)<0) continue;
                if (first == null) first=entry;
                rows.Children.Add(Card(entry,kind));
            }
            if (first == null)
            {
                var empty=Ui.Text(term.Length > 0 ? "Không tìm thấy kết quả" : pinned ? "Bấm ghim bên cạnh mục muốn giữ" :
                    WindowsOff ? "Bật lịch sử Clipboard để xem các mục đã chép" : "Sao chép văn bản hoặc ảnh để bắt đầu", NotchType.Body,Ui.Muted,true);
                empty.HorizontalAlignment=HorizontalAlignment.Center;
                empty.Margin=new Thickness(0,24,0,9);
                rows.Children.Add(empty);
                if (WindowsOff && !pinned)
                {
                    var settings=Small("Mở cài đặt Windows",OpenSettings,Ui.Blue);
                    settings.HorizontalAlignment=HorizontalAlignment.Center; rows.Children.Add(settings);
                }
            }
            Message(pinned ? "Ghim riêng trên máy · Mã hóa theo tài khoản Windows" : "Chọn một mục để sao chép  ·  Ctrl + V để dán",Ui.Muted);
            if (reset) scroll.ScrollToTop();
            layout();
        }

        private FrameworkElement Card(ClipEntry item, string kind)
        {
            var row=Ui.Columns(-1,5,26,5,26);
            var content=Ui.Columns(36,9,-1);
            var accent=item.IsImage ? Ui.Purple : item.IsLink ? Ui.Green : Ui.Blue;
            FrameworkElement glyph=item.IsImage ? (FrameworkElement)new Image { Source=item.Thumbnail,Stretch=Stretch.Uniform } :
                Ui.Icon(item.IsLink ? Link : "M5,5 H19 M12,5 V20 M8,20 H16",accent,18);
            Ui.Put(content,new Border { Width=36,Height=36,CornerRadius=new CornerRadius(9),Background=Ui.Control,Child=glyph });
            string preview=item.IsImage ? "Ảnh đã sao chép" : item.Text.Substring(0,Math.Min(item.Text.Length,180)).Replace('\r',' ').Replace('\n',' ').Replace('\t',' ').Trim();
            var title=Ui.Text(preview,NotchType.Body,Ui.Ink,true);
            var date=item.Time.LocalDateTime;
            string stamp=date.ToString(date.Date == DateTime.Today ? "HH:mm" : "dd/MM  HH:mm");
            Ui.Put(content,Ui.Vertical(title,Ui.Space(0,2),Ui.Text(kind+"   ·   "+stamp,NotchType.Caption,Ui.Muted)),2);
            var copy=Ui.Button("",()=>Copy(item),Ui.Blue,"Sao chép lại",stretch:true);
            copy.Padding=new Thickness(2); copy.Background=Brushes.Transparent; copy.BorderBrush=Brushes.Transparent;
            copy.Content=content; AutomationProperties.SetName(copy,"Sao chép " + kind);
            Ui.Put(row,copy);
            var match=pins.FirstOrDefault(item.Same);
            var pin=DynamicIsland.IconButton(Pin,match == null ? "Ghim trên Notch" : "Bỏ ghim trên Notch",
                ()=>TogglePin(item,match),match == null ? Ui.Muted : Ui.Yellow,26);
            var del=DynamicIsland.IconButton(Trash,pinned ? "Xóa bản ghim" : "Xóa khỏi lịch sử Windows",
                ()=>Confirm(pinned ? "Xóa bản ghim trên Notch?" : "Xóa mục này khỏi Win + V?",()=>Delete(item)),Ui.Muted,26);
            Ui.Put(row,pin,2); Ui.Put(row,del,4);
            var card=Ui.Well(row,new Thickness(6,5,8,5));
            card.Tag=item;
            card.Margin=new Thickness(0,0,1,6);
            return card;
        }

        private void Copy(ClipEntry item)
        {
            try
            {
                if (item.Source != null)
                {
                    if (WinClipboard.SetHistoryItemAsContent(item.Source) != SetHistoryItemAsContentStatus.Success)
                    { Message("Không thể sao chép. Thử làm mới danh sách.",Ui.Orange); return; }
                }
                else if (item.IsImage) System.Windows.Clipboard.SetImage(item.Decode(0));
                else System.Windows.Clipboard.SetText(item.Text);
                copiedUntil=DateTime.UtcNow.AddSeconds(2);
                Message("Đã sao chép  ·  Nhấn Ctrl + V để dán",Ui.Green);
            }
            catch (Exception e) { if (!Expected(e)) throw; Message("Clipboard đang bận. Thử lại sau.",Ui.Orange); }
        }

        private void TogglePin(ClipEntry item,ClipEntry match)
        {
            Cancel();
            try
            {
                if (match != null) { File.Delete(match.PinFile); pins.Remove(match); }
                else
                {
                    if (pins.Count >= ClipboardPins.Limit) { Message("Đã đủ 12 mục. Bỏ ghim một mục để thêm.",Ui.Orange); return; }
                    pins.Insert(0,store.Save(item));
                }
                Draw(false);
                Message(match == null ? "Đã ghim và mã hóa trên máy này" : "Đã bỏ ghim trên Notch",Ui.Green);
            }
            catch (Exception e) { if (!Expected(e)) throw; Message("Không thể cập nhật mục ghim.",Ui.Orange); }
        }

        private void Confirm(string label,Action action)
        {
            pending=action; question.Text=label;
            confirm.Visibility=Visibility.Visible;
            layout();
        }

        private void Cancel()
        {
            pending=null; confirm.Visibility=Visibility.Collapsed;
        }

        private void Delete(ClipEntry item)
        {
            if (item.PinFile != null) { TogglePin(item,item); return; }
            try
            {
                if (!WinClipboard.DeleteItemFromHistory(item.Source)) { Message("Windows chưa xóa được mục này.",Ui.Orange); return; }
                Reload();
            }
            catch (Exception e) { if (!Expected(e)) throw; Message("Chưa xóa được mục này.",Ui.Orange); }
        }

        private void ClearRecent()
        {
            try
            {
                if (!WinClipboard.ClearHistory()) { Message("Windows chưa xóa được lịch sử.",Ui.Orange); return; }
                Reload();
            }
            catch (Exception e) { if (!Expected(e)) throw; Message("Chưa xóa được lịch sử.",Ui.Orange); }
        }

        private void OpenSettings()
        {
            try { using (Process.Start(new ProcessStartInfo("ms-settings:clipboard") { UseShellExecute=true })) { } }
            catch (System.ComponentModel.Win32Exception) { Message("Mở Cài đặt Windows → Hệ thống → Clipboard.",Ui.Orange); }
        }
    }
}
