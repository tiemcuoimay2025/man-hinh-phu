using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SecondScreen
{
    internal sealed class WeatherLocationWindow : Window
    {
        private readonly TextBox query, name, latitude, longitude;
        private readonly ListBox locations;
        private readonly FrameworkElement searchForm, coordinateForm;
        private readonly TextBlock status;
        private readonly Button search, save, switchMode;
        private bool searching, manual, closed;
        public WeatherLocation Result { get; private set; }

        public WeatherLocationWindow(WeatherLocation current)
        {
            Title = "Ghim vị trí thời tiết";
            Icon = Ui.AppIcon;
            Width = 500; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Ui.ThemeWindow(this);

            query = Input("", 100);
            search = Ui.Button("Tìm", Search, Ui.Blue);
            var searchRow = Ui.Columns(-1, 8, 66);
            Ui.Put(searchRow, query);
            Ui.Put(searchRow, search, 2);
            locations = new ListBox { Height = 174, DisplayMemberPath = "Label", Foreground = Ui.Ink, Background = Ui.Control,
                BorderBrush = Ui.Line, BorderThickness = new Thickness(1), FontSize = 14 };
            ScrollViewer.SetHorizontalScrollBarVisibility(locations, ScrollBarVisibility.Disabled);
            var items = new Style(typeof(ListBoxItem));
            items.Setters.Add(new Setter(ListBoxItem.PaddingProperty, new Thickness(8, 5, 8, 5)));
            locations.ItemContainerStyle = items;
            locations.SelectionChanged += (sender, args) => { if (!manual) save.IsEnabled = locations.SelectedItem != null; };
            locations.MouseDoubleClick += (sender, args) => { if (locations.SelectedItem != null) Save(); };
            query.PreviewKeyDown += (sender, args) => { if (args.Key == Key.Enter) { args.Handled = true; Search(); } };
            query.TextChanged += (sender, args) =>
            {
                locations.ItemsSource = null;
                status.Text = "";
            };
            searchForm = Ui.Vertical(Field("Tên thành phố, quận hoặc huyện", searchRow), Ui.Space(0, 8), locations);

            name = Input(current.Name, 70);
            latitude = Input(Ui.Format(current.Latitude, "0.#####"), 25);
            longitude = Input(Ui.Format(current.Longitude, "0.#####"), 25);
            var coords = Ui.Columns(-1, 12, -1);
            Ui.Put(coords, Field("Vĩ độ", latitude));
            Ui.Put(coords, Field("Kinh độ", longitude), 2);
            coordinateForm = Ui.Vertical(Field("Tên hiển thị", name), Ui.Space(0, 10), coords);
            coordinateForm.Visibility = Visibility.Collapsed;

            status = Ui.Wrap("", 13, Ui.Muted);
            switchMode = Ui.Button("Nhập tọa độ", ChangeMode);
            switchMode.HorizontalAlignment = HorizontalAlignment.Left;
            save = Ui.Button("Ghim vị trí", Save, Ui.Blue, filled: true);
            save.IsDefault = true;
            save.IsEnabled = false;
            var cancel = Ui.Button("Hủy", () => DialogResult = false);
            cancel.IsCancel = true;
            var pin = Ui.Pill(Ui.Vertical(Ui.Text("Đang ghim", 12, Ui.Muted),
                Ui.Text(current.Name + "  ·  " + current.Coordinates, 15, Ui.Ink, true)));
            var controls = Ui.Row(switchMode, Ui.Horizontal(cancel, Ui.Space(8), save));
            Content = Ui.Panel(Ui.Vertical(Ui.Text("Ghim vị trí thời tiết", 22, Ui.Ink, true), Ui.Space(0, 12), pin, Ui.Space(0, 14),
                searchForm, coordinateForm, Ui.Space(0, 8), status, Ui.Space(0, 12), controls));
            Loaded += (sender, args) => Keyboard.Focus(query);
            Closed += (sender, args) => closed = true;
        }

        private static TextBox Input(string value, int max)
        {
            return new TextBox { Text = value ?? "", MaxLength = max, Background = Ui.Control, Foreground = Ui.Ink,
                CaretBrush = Ui.Ink, BorderBrush = Ui.Line, Padding = new Thickness(8, 5, 8, 5), MinHeight = 31, FontSize = 14 };
        }

        private static FrameworkElement Field(string label, FrameworkElement input)
        {
            return Ui.Vertical(Ui.Text(label, 13, Ui.Muted), Ui.Space(0, 4), input);
        }

        private async void Search()
        {
            if (searching) return;
            string text = query.Text.Trim();
            if (text.Length < 2) { SetStatus("Nhập ít nhất hai ký tự để tìm địa điểm.", true); return; }
            searching = true;
            search.IsEnabled = false;
            locations.ItemsSource = null;
            SetStatus("Đang tìm địa điểm…");
            try
            {
                WeatherLocation[] found = await Data.SearchWeatherLocations(text);
                if (closed || manual || text != query.Text.Trim()) return;
                locations.ItemsSource = found;
                SetStatus(found.Length == 0 ? "Chưa tìm thấy. Thử tên khác hoặc nhập tọa độ." : "Chọn kết quả cần ghim.");
            }
            catch (Exception error)
            {
                if (!Data.IsRemoteError(error)) throw;
                if (!closed && !manual && text == query.Text.Trim()) SetStatus("Chưa kết nối được dịch vụ tìm địa điểm. Anh có thể nhập tọa độ.", true);
            }
            finally { searching = false; search.IsEnabled = true; }
        }

        private void ChangeMode()
        {
            manual = !manual;
            searchForm.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
            coordinateForm.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
            switchMode.Content = manual ? "Tìm theo tên" : "Nhập tọa độ";
            save.IsEnabled = manual || locations.SelectedItem != null;
            status.Text = "";
            Keyboard.Focus(manual ? name : query);
        }

        private void Save()
        {
            if (manual)
            {
                double? lat = Data.Number(latitude.Text.Trim().Replace(',', '.'));
                double? lon = Data.Number(longitude.Text.Trim().Replace(',', '.'));
                string label = name.Text.Trim();
                if (label.Length == 0 || !(lat >= -90 && lat <= 90) || !(lon >= -180 && lon <= 180))
                { SetStatus("Nhập tên vị trí, vĩ độ từ −90 đến 90 và kinh độ từ −180 đến 180.", true); return; }
                Result = new WeatherLocation { Name = label, Latitude = lat.Value, Longitude = lon.Value };
            }
            else Result = locations.SelectedItem as WeatherLocation;
            if (Result != null) DialogResult = true;
        }

        private void SetStatus(string message, bool error = false) { status.Text = message; status.Foreground = error ? Ui.Orange : Ui.Muted; }
    }
}
