using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SecondScreen
{
    internal static class MusicControls
    {
        internal const string Heart = "M12,20 C9,18 2,13 2,8 A5,5 0 0 1 12,7 A5,5 0 0 1 22,8 C22,13 15,18 12,20 Z";
        internal const string Queue = "M3,5 H20 M3,11 H13 M3,17 H10 M16,13 L22,17 L16,21 Z";
        internal const string Play = "M8,4 L20,12 L8,20 Z";
        internal const string Pause = "M9,5 V19 M15,5 V19";
        internal const string Prev = "M7,5 V19 M19,5 L9,12 L19,19 Z";
        internal const string Next = "M17,5 V19 M5,5 L15,12 L5,19 Z";
        internal const string Shuffle = "M3,6 H6 C10,6 14,18 17,18 H21 M18,15 L21,18 L18,21 M3,18 H6 Q8,18 10,15 M14,9 Q16,6 18,6 H21 M18,3 L21,6 L18,9";
        internal const string Repeat = "M3,12 V9 Q3,6 6,6 H20 L17,3 M20,6 L17,9 M21,12 V15 Q21,18 18,18 H4 L7,15 M4,18 L7,21";
        internal const string Speaker = "M4,9 H8 L13,5 V19 L8,15 H4 Z M16,9 Q20,12 16,15 M19,6 Q25,12 19,18";
        internal const string Silent = "M4,9 H8 L13,5 V19 L8,15 H4 Z M17,9 L22,15 M22,9 L17,15";
        internal static string Clock(double seconds)
        {
            if (double.IsInfinity(seconds) || double.IsNaN(seconds) || seconds < 0) return "0:00";
            int n = (int)Math.Min(864000, seconds);
            return (n >= 3600 ? (n / 3600) + ":" + ((n / 60) % 60).ToString("00") : (n / 60).ToString()) + ":" + (n % 60).ToString("00");
        }

        internal static Slider SeekBar(YouTubePane music)
        {
            var seek = DynamicIsland.MakeSlider(Ui.Red);
            System.Windows.Automation.AutomationProperties.SetName(seek, "Tua bài hát");
            seek.ValueChanged += (s, e) =>
            {
                if (seek.Tag == null && seek.IsEnabled)
                    music.SendMedia("seek:" + ((int)seek.Value).ToString(CultureInfo.InvariantCulture));
            };
            return seek;
        }

        internal static void Position(Slider seek, YouTubePlayback state)
        {
            if (seek.IsMouseCaptureWithin) return;
            seek.Tag = true;
            seek.IsEnabled = state != null && state.Duration > 0;
            seek.Maximum = seek.IsEnabled ? state.Duration : 1;
            seek.Value = seek.IsEnabled ? Math.Min(state.Duration, Math.Max(0, state.Position)) : 0;
            seek.ToolTip = Clock(seek.Value) + " / " + Clock(seek.IsEnabled ? seek.Maximum : 0);
            seek.Tag = null;
        }
    }

    internal sealed partial class YouTubePane
    {
        internal readonly MusicShelf Shelf = new MusicShelf();
        internal event Action<bool> QueueRequested;
        internal event Action LibraryRequested;
        internal FrameworkElement ShortcutHint { get; private set; }
        private readonly Stack<MusicTrack> previousTracks = new Stack<MusicTrack>();
        private readonly Random random = new Random();
        private readonly DispatcherTimer positionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private MusicTrack track;
        private string startedId, expectedId;
        private bool repeat, shuffle, advancing, syncing, hasPlayed;
        private Button playButton, backButton, nextButton, shuffleButton, repeatButton, heartButton, muteButton, queueButton;
        private TextBlock titleText, artistText, timeText, durationText, queueHint;
        private Slider seek, loudness;
        private readonly StackPanel suggestions = new StackPanel();
        private bool showSuggestions;

        internal bool CanPrevious { get { return previousTracks.Count != 0 || (Playback != null && Playback.Previous); } }
        internal bool CanNext { get { return Shelf.Queue.Count != 0 || (Playback != null && Playback.Next); } }
        internal MusicTrack CurrentTrack { get { return track; } }
        internal bool ShuffleEnabled { get { return shuffle; } }
        internal bool RepeatEnabled { get { return repeat; } }
        internal void ToggleShuffle() { shuffle = !shuffle; RefreshControls(); NotifyPlayback(); }
        internal void ToggleRepeat() { repeat = !repeat; RefreshControls(); NotifyPlayback(); }
        internal void ShowQueue(bool fromNotch = false) { if (QueueRequested != null) QueueRequested(fromNotch); }
        internal void LoadLibrary()
        {
            Shelf.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ManHinhPhu.Native", "music.json"));
            if (Shelf.Recent.Count != 0) track = Shelf.Recent[0];
            if (track != null) watchAddress = track.Url;
            RefreshControls();
        }

        private static Button Icon(string path, string caption, Action click, Brush color, int width = 30)
        {
            var button = DynamicIsland.IconButton(path, caption, click, color, width);
            button.Background = Brushes.Transparent;
            button.BorderBrush = Brushes.Transparent;
            return button;
        }

        private void BuildPlayer()
        {
            var quick = Ui.Button("", () => browseMusic(null), Ui.Muted, "Tìm bài hát, ca sĩ hoặc dán link YouTube", stretch:true);
            quick.Padding = new Thickness(12, 2, 8, 2);
            quick.Background = Ui.Card; quick.BorderBrush = Ui.Edge;
            ShortcutHint = Ui.Pill(Ui.Text("Ctrl + Alt + N", 11, Ui.Muted, true));
            quick.Content = Ui.Row(Ui.Horizontal(Ui.Icon("M10,3 A7,7 0 1 0 10.01,3 M15,15 L21,21", Ui.Red, 19),
                Ui.Space(9), Ui.Text("Tìm video, nghệ sĩ hoặc dán link", 13, Ui.Muted)), ShortcutHint);
            SearchBar = quick;

            titleText = Ui.Text("Nhạc YouTube", 16, Ui.Ink, true);
            titleText.TextWrapping = TextWrapping.Wrap;
            titleText.MaxHeight = 66;
            artistText = Ui.Text("", 12, Ui.Muted);
            queueHint = Ui.Text("", 11, Ui.Muted);
            timeText = Ui.Text("0:00", 11, Ui.Muted);
            durationText = Ui.Text("0:00", 11, Ui.Muted);
            durationText.HorizontalAlignment = HorizontalAlignment.Right;
            seek = MusicControls.SeekBar(this);
            loudness = DynamicIsland.MakeSlider(Ui.Blue, 76);
            loudness.ValueChanged += (s,e) => { if (!syncing) SetVolume((int)Math.Round(loudness.Value)); };
            System.Windows.Automation.AutomationProperties.SetName(loudness,"Âm lượng YouTube");
            heartButton = Icon(MusicControls.Heart, "Yêu thích trên máy", () =>
            {
                if (track != null && !Shelf.Like(track)) SetStatus("Mục yêu thích đã đầy.");
            }, Ui.Muted);
            var web = Icon("M10,5 H4 V20 H19 V14 M13,4 H20 V11 M20,4 L10,14", "Xem trong app", OpenYouTube, Ui.Blue);
            var logo = Ui.Horizontal(Ui.Icon("M9,6 L18,12 L9,18 Z", Ui.Red, 18), Ui.Space(3), Ui.Text("YouTube", 12, Ui.Red, true));
            var info = Ui.Rows(30, -1, 34, 23, 0, 32);
            Ui.Put(info, Ui.Row(logo, Ui.Horizontal(heartButton,web)));
            var caption = Ui.Vertical(titleText,Ui.Space(0,4),artistText);
            caption.VerticalAlignment = VerticalAlignment.Center;
            Ui.Put(info,caption,row:1);
            status.TextWrapping = TextWrapping.Wrap;
            status.MaxHeight = 34;
            Ui.Put(info,status,row:2);
            Ui.Put(info,queueHint,row:3);
            queueButton = Ui.Button("Hàng đợi",() => ShowQueue(),Ui.Blue);
            var library = Ui.Button("Thư viện", () => { if (LibraryRequested != null) LibraryRequested(); }, Ui.Muted, "Mở YouTube và tài khoản");
            foreach (var button in new[] { queueButton, library }) { button.FontSize = 11; button.Padding = new Thickness(5,3,5,3); button.Height = 28; }
            var links = Ui.Columns(-1,6,-1);
            Ui.Put(links,queueButton); Ui.Put(links,library,2);
            Ui.Put(info,suggestions,row:4);
            Ui.Put(info,links,row:5);
            var main = dashboardVideoHost = Ui.Columns(-2.25, 15, -1);
            main.ColumnDefinitions[0].MinWidth = 202;
            main.ColumnDefinitions[2].MinWidth = 174;
            main.RowDefinitions.Add(new RowDefinition());
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
            away = Ui.Text("Đang xem trong cửa sổ YouTube", 13, Ui.Muted, true);
            away.HorizontalAlignment = HorizontalAlignment.Center;
            away.Visibility = Visibility.Collapsed;
            Ui.Put(main,away);
            Ui.Put(main,playback); Ui.Put(main,info,2);
            main.SizeChanged += (s,e) =>
            {
                // Keep the same WebView alive when switching to a full-width video.
                bool stacked = main.ActualHeight >= 575 && main.ActualWidth >= 600;
                main.ColumnDefinitions[2].MinWidth = stacked ? 0 : 174;
                main.ColumnDefinitions[2].Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
                main.ColumnDefinitions[1].Width = new GridLength(stacked ? 0 : 15);
                main.RowDefinitions[1].Height = new GridLength(stacked ? Math.Max(155, main.ActualHeight - main.ActualWidth * 9 / 16) : 0);
                Grid.SetRow(info, stacked ? 1 : 0);
                Grid.SetColumn(info, stacked ? 0 : 2);
                info.Margin = new Thickness(0, stacked ? 6 : 0, 0, 0);
                bool room = !stacked && main.ActualHeight >= 268;
                info.RowDefinitions[4].Height = new GridLength(room ? 66 : 0);
                if (showSuggestions != room) { showSuggestions = room; UpdateSuggestions(); RefreshControls(); }
            };

            playButton = Icon(MusicControls.Play, "Phát hoặc tạm dừng", () => SendMedia("toggle"), Ui.Ink, 36);
            playButton.Height = 34; playButton.Background = Ui.Red;
            backButton = Icon(MusicControls.Prev, "Bài trước", () => SendMedia("previous"), Ui.Ink);
            nextButton = Icon(MusicControls.Next, "Bài tiếp theo", () => SendMedia("next"), Ui.Ink);
            muteButton = Icon(MusicControls.Speaker, "Bật hoặc tắt tiếng", () => SendMedia("mute"),Ui.Blue);
            shuffleButton = Icon(MusicControls.Shuffle, "Phát ngẫu nhiên trong hàng đợi", ToggleShuffle, Ui.Muted);
            repeatButton = Icon(MusicControls.Repeat, "Lặp lại bài hiện tại", ToggleRepeat, Ui.Muted);
            var controls = Ui.Columns(-1, -1.2, -1);
            Ui.Put(controls, Ui.Horizontal(shuffleButton,Ui.Space(6),repeatButton));
            var transport = Ui.Horizontal(backButton,Ui.Space(9),playButton,Ui.Space(9),nextButton);
            transport.HorizontalAlignment = HorizontalAlignment.Center;
            Ui.Put(controls,transport,1);
            var volume = Ui.Horizontal(muteButton,Ui.Space(3),loudness);
            volume.HorizontalAlignment = HorizontalAlignment.Right;
            Ui.Put(controls, volume,2);
            var progress = Ui.Columns(46,-1,46);
            Ui.Put(progress, timeText); Ui.Put(progress,seek,1); Ui.Put(progress,durationText,2);
            var panel = Ui.Rows(-1, 3, 20, 35);
            Ui.Put(panel,main); Ui.Put(panel,progress,row:2); Ui.Put(panel,controls,row:3);
            Child = panel;
            Shelf.Changed += ShelfUpdated;
            positionTimer.Tick += (s,e) => SendMedia("snapshot");
            IsVisibleChanged += (s,e) => { if (!IsVisible && !playWhenHidden) Suspend(); RefreshControls(); };
            RefreshControls();
        }

        private void ShelfUpdated()
        {
            UpdateSuggestions();
            RefreshControls();
            if (PlaybackChanged != null) PlaybackChanged();
        }

        private void UpdateSuggestions()
        {
            suggestions.Children.Clear();
            if (!showSuggestions) return;
            bool queued = Shelf.Queue.Count > 0;
            var tracks = queued ? Shelf.Queue : Shelf.Recent.Where(t => track == null || t.Url != track.Url).ToList();
            if (tracks.Count == 0)
            {
                suggestions.Children.Add(Ui.Wrap("Tìm bài rồi nhấn Ctrl + Enter để thêm vào hàng đợi.", 12, Ui.Muted));
                return;
            }
            foreach (var song in tracks.Take(2))
            {
                var item = song;
                var button = Ui.Button("", () => {
                    if (!queued) PlayTrack(item);
                    else { int index = Shelf.Queue.IndexOf(item); if (index >= 0) PlayTrack(Shelf.Take(index)); }
                }, Ui.Blue, item.Label, stretch:true);
                button.Padding = new Thickness(6, 3, 6, 3);
                button.Margin = new Thickness(0, 0, 0, 4);
                button.Content = Ui.Row(Ui.Text(item.Label, 12, Ui.Ink), Ui.Icon(MusicControls.Play, Ui.Blue, 14));
                System.Windows.Automation.AutomationProperties.SetName(button, "Phát " + item.Label);
                suggestions.Children.Add(button);
            }
        }

        private bool updatesPaused;
        internal void PauseUpdates(bool pause)
        {
            updatesPaused = pause;
            if (pause) positionTimer.Stop();
            else { RefreshControls(); if (Playback != null) SendMedia("snapshot"); }
        }

        private void RefreshControls()
        {
            var p = Playback;
            bool active = p != null && p.Playing;
            if (!updatesPaused && active && (IsVisible || InLibrary) && !disposed) { if (!positionTimer.IsEnabled) positionTimer.Start(); }
            else positionTimer.Stop();
            titleText.Text = p != null && !string.IsNullOrWhiteSpace(p.Title) ? p.Title :
                track != null && !string.IsNullOrWhiteSpace(track.Title) ? track.Title : "Nhạc YouTube";
            titleText.ToolTip = titleText.Text;
            artistText.Text = p != null && !string.IsNullOrEmpty(p.Artist) ? p.Artist : track != null ? track.Artist ?? "" : "Chọn bài để bắt đầu";
            queueHint.Text = showSuggestions ? (Shelf.Queue.Count != 0 ? "Tiếp theo" :
                Shelf.Recent.Any(t => track == null || t.Url != track.Url) ? "Nghe gần đây" : "Hàng đợi trống") :
                Shelf.Queue.Count == 0 ? "Hàng đợi trống" : "Tiếp theo  ·  " + Shelf.Queue[0].Label;
            queueHint.ToolTip = queueHint.Text;
            queueButton.Content = Shelf.Queue.Count == 0 ? "Hàng đợi" : "Hàng đợi  " + Shelf.Queue.Count;
            heartButton.IsEnabled = track != null;
            backButton.IsEnabled = CanPrevious; nextButton.IsEnabled = CanNext;
            muteButton.IsEnabled = loudness.IsEnabled = p != null;
            if (p != null && !loudness.IsMouseCaptureWithin)
            { syncing = true; loudness.Value = p.Volume; syncing = false; }
            MusicControls.Position(seek,p);
            timeText.Text = MusicControls.Clock(p == null ? 0 : p.Position);
            durationText.Text = MusicControls.Clock(p == null ? 0 : p.Duration);
            SetIcon(playButton,active ? MusicControls.Pause : MusicControls.Play,Ui.Background,19);
            SetIcon(muteButton,p != null && p.Muted ? MusicControls.Silent : MusicControls.Speaker,Ui.Blue);
            SetIcon(heartButton,MusicControls.Heart,Shelf.Liked(track) ? Ui.Red : Ui.Muted);
            SetIcon(shuffleButton,MusicControls.Shuffle,shuffle ? Ui.Red : Ui.Muted);
            SetIcon(repeatButton,MusicControls.Repeat,repeat ? Ui.Red : Ui.Muted);
        }

        internal static void SetIcon(Button button,string icon,Brush brush,int size = 16)
        {
            var existing = button.Content as FrameworkElement;
            if (existing != null && existing.Tag as string == icon && button.Foreground == brush) return;
            var glyph = Ui.Icon(icon,brush,size);
            glyph.Tag = icon; button.Content = glyph; button.Foreground = brush;
        }

        internal string SaveCurrentFavorite()
        {
            var p = Playback;
            if (p == null || !YouTubeLink.ValidVideoId(p.VideoId)) return "Chưa có bài YouTube để lưu.";
            var current = new MusicTrack { Url = "https://www.youtube.com/watch?v=" + p.VideoId,
                Title = p.Title, Artist = p.Artist, Length = MusicControls.Clock(p.Duration) };
            if (Shelf.Liked(current)) return "Bài này đã có trong Yêu thích trên máy.";
            if (!Shelf.Like(current)) return "Mục Yêu thích đã đầy.";
            return Shelf.SaveFailed ? "Chưa lưu được thư viện trên máy." : "Đã thêm vào Yêu thích trên máy.";
        }

        internal void PlayTrack(MusicTrack item)
        {
            if (item == null || disposed) return;
            if (hasPlayed && track != null && track.Url != item.Url)
            {
                if (previousTracks.Count >= 100) previousTracks.Clear();
                previousTracks.Push(track);
            }
            hasPlayed = false; startedId = null; advancing = false;
            track = item; watchAddress = item.Url;
            LoadVideo(true);
        }

        private void UpdateTrack(YouTubePlayback p)
        {
            if (p == null || !YouTubeLink.ValidVideoId(p.VideoId)) return;
            if (p.Playing && (startedId != p.VideoId || (track != null && string.IsNullOrEmpty(track.Title) && !string.IsNullOrEmpty(p.Title))))
            {
                bool newPlay = startedId != p.VideoId;
                startedId = p.VideoId;
                hasPlayed = true;
                track = new MusicTrack { Url = watchAddress, Title = string.IsNullOrWhiteSpace(p.Title) ? (track == null ? "" : track.Title) : p.Title,
                    Artist = string.IsNullOrWhiteSpace(p.Artist) ? (track == null ? "" : track.Artist) : p.Artist, Length = MusicControls.Clock(p.Duration) };
                Shelf.Played(track, newPlay);
            }
            if (p.State != 0 || !hasPlayed || advancing || (!repeat && Shelf.Queue.Count == 0)) return;
            advancing = true;
            string ended = p.VideoId;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (disposed || !advancing || startedId != ended) return;
                advancing = false;
                if (repeat) { SendMedia("seek:0"); SendMedia("play"); }
                else if (Shelf.Queue.Count > 0) SendMedia("next");
            }));
        }

        private bool HandleTransport(string command)
        {
            if (command == "next" && Shelf.Queue.Count > 0)
            { PlayTrack(Shelf.Take(shuffle ? random.Next(Shelf.Queue.Count) : 0)); return true; }
            if (command == "previous" && !(Playback != null && Playback.Previous) && previousTracks.Count > 0)
            {
                if (track != null) Shelf.Add(track,true);
                hasPlayed = false;
                PlayTrack(previousTracks.Pop()); return true;
            }
            if (command == "toggle" && Playback == null)
            {
                if (track != null) PlayTrack(track);
                else if (Shelf.Queue.Count > 0) SendMedia("next");
                else browseMusic(null);
                return true;
            }
            return false;
        }
    }
}
