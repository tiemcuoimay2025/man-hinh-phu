using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SecondScreen
{
    internal sealed partial class QuickMusic : Window
    {
        private readonly TextBox input;
        private readonly TextBlock hint, note, empty;
        private readonly Button recent, favorites, queue;
        private readonly StackPanel list = new StackPanel();
        private readonly ScrollViewer scroll;
        private readonly MusicShelf shelf;
        private readonly Action<MusicTrack> play;
        private readonly Action<string> browse;
        private readonly DispatcherTimer debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly Grid root;
        private MusicLookup lookup;
        private List<MusicTrack> items = new List<MusicTrack>();
        private int tab, index, generation;
        private bool closed, searching, updating;
        private int pending = -1;
        private string Term { get { return input.Text.Trim(); } }

        public QuickMusic(MusicShelf shelf, Action<MusicTrack> play, Action<string> browse)
        {
            this.shelf = shelf;
            this.play = play;
            this.browse = browse;
            Title = "YouTube Video";
            Width = 984; Height = 674; UseLayoutRounding = true; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Ui.ThemeWindow(this);
            // "Xem tại đây" hosts the same child HWND as the dashboard player.
            Background = Ui.Card;
            Resources[typeof(ScrollBar)] = SettingsWindow.CreateScrollStyle();
            input = new TextBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(1),
                MaxLength = 2000, Foreground = Ui.Ink, CaretBrush = Ui.Ink, FontFamily = Ui.AppFont, FontSize = 14,
                VerticalContentAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(input, "Tìm video, nghệ sĩ hoặc dán liên kết YouTube");
            hint = Ui.Text("Tìm video, nghệ sĩ hoặc dán liên kết YouTube", 13, Ui.Muted);
            hint.Margin = new Thickness(3,0,0,0); hint.IsHitTestVisible = false;
            recent = Small("Gần đây", () => Switch(0));
            favorites = Small("Yêu thích", () => Switch(1));
            queue = Small("Hàng đợi", () => Switch(2));
            empty = Ui.Wrap("", 14, Ui.Muted);
            empty.TextAlignment = TextAlignment.Center;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(8,16,8,20);
            scroll = new ScrollViewer { Content = Ui.Vertical(list,empty,extras), Foreground = Ui.Muted,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            note = Ui.Text("", 11, Ui.Muted);
            root = new Grid();
            var shell=BuildWindow();
            root.Children.Add(shell);
            var frame = new Border { Background = Ui.Card, CornerRadius = new CornerRadius(22), BorderBrush = Ui.Edge,
                BorderThickness = new Thickness(1), Padding = new Thickness(18,15,18,7), Child = root, Width = 984, Height = 674 };
            Content = new Viewbox { Child = frame, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            debounce.Tick += (s, e) => { debounce.Stop(); Find(); };
            input.TextChanged += (s, e) => { if (!updating) Changed(); };
            PreviewKeyDown += HandleKey;
            Closed += (s, e) => { closed = true; generation++; debounce.Stop(); shelf.Changed -= ShelfChanged; if (lookup != null) lookup.Dispose(); };
            shelf.Changed += ShelfChanged;
            Loaded += (s,e) => { input.Focus(); Ui.AnimateTab(root, 1); };
        }

        private static Button Small(string text, Action action)
        {
            var button = Ui.Button(text, action);
            button.Padding = new Thickness(10, 3, 10, 3); button.FontSize = 12; button.Height = 29;
            return button;
        }

        public void Begin(string term, bool showQueue)
        {
            editor.Visibility = Visibility.Collapsed;
            collection = null;
            tab = showQueue || shelf.Queue.Count != 0 || shelf.Recent.Count == 0 ? 2 : 0;
            DrawRail(); SyncPlayer();
            updating = true; input.Text = term ?? ""; updating = false;
            Changed();
            input.Focus(); input.SelectAll();
        }

        private void Switch(int value)
        {
            collection=null;
            tab = value;
            updating = true; input.Clear(); updating = false;
            Changed(); input.Focus(); Ui.AnimateTab(scroll,1);
        }

        private void Tabs()
        {
            queue.Content = "Hàng đợi" + (shelf.Queue.Count == 0 ? "" : "  " + shelf.Queue.Count);
            var buttons = new[] { recent, favorites, queue, saved };
            for (int i = 0; i < buttons.Length; i++)
            {
                bool selected = Term.Length == 0 && (i == 3 ? tab == 4 : i == tab);
                buttons[i].Background = selected ? Ui.Ink : Ui.Control;
                buttons[i].Foreground = selected ? Ui.Background : Ui.Muted;
            }
        }

        private void ShelfChanged()
        {
            if (closed || updating) return;
            double previousOffset = scroll.VerticalOffset;
            int selected = index;
            if (Term.Length == 0) { ShowLocal(); if (items.Count > 0) Select(Math.Min(selected,items.Count-1),false); scroll.ScrollToVerticalOffset(previousOffset); }
            else Tabs();
            DrawRail(); SyncPlayer();
        }

        private void Changed()
        {
            editor.Visibility = Visibility.Collapsed;
            generation++; pending = -1; debounce.Stop();
            if (lookup != null) lookup.Cancel();
            hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = Term.Length == 0 ? Visibility.Hidden : Visibility.Visible;
            searching = false;
            Tabs();
            if (Term.Length == 0) {
                if (lookup != null) { root.Children.RemoveAt(0); lookup.Dispose(); lookup=null; }
                ShowLocal(); return;
            }
            var direct = MusicTrack.FromUrl(Term);
            if (direct != null)
            {
                var known = shelf.Recent.Concat(shelf.Favorites).FirstOrDefault(t => t.Url == direct.Url);
                Render(new[] { known ?? direct }, ""); return;
            }
            if (Term.Contains("://") || Term.Length > 180)
            { Render(new MusicTrack[0], "Nhập tên bài ngắn hơn hoặc dán link YouTube hợp lệ."); return; }
            searching = true;
            Render(new MusicTrack[0], "Đang tìm trên YouTube…");
            debounce.Start();
        }

        private async void Find()
        {
            if (closed || !searching) return;
            int id = generation;
            if (lookup == null)
            {
                lookup = new MusicLookup();
                root.Children.Insert(0, new Border { Opacity = 0, IsHitTestVisible = false, Child = lookup.View });
            }
            var matches = await lookup.Find(Term);
            if (closed || id != generation) return;
            searching = false;
            Render(matches ?? new List<MusicTrack>(), "Chưa lấy được kết quả. Thử từ khóa khác hoặc mở YouTube ở trên.");
            int action = pending; pending = -1;
            if (action >= 0 && items.Count > 0) Choose(0, action);
        }

        private void ShowLocal()
        {
            Tabs();
            Render(tab == 4 ? (collection == null ? new List<MusicTrack>() : collection.Videos) :
                tab == 2 ? shelf.Queue : tab == 1 ? shelf.Favorites : tab == 3 ? shelf.Frequent : shelf.Recent,
                tab == 4 ? "Thêm video vào Hàng đợi rồi chọn Lưu danh sách." :
                tab == 2 ? "Bấm dấu + cạnh video để thêm vào hàng đợi." :
                tab == 1 ? "Bấm trái tim để lưu bài hát hoặc playlist yêu thích trên máy." :
                "Gõ tên bài rồi nhấn Enter để phát.\nCác bài vừa nghe sẽ xuất hiện ở đây.");
        }

        private bool InQueue { get { return tab == 2 && Term.Length == 0; } }

        private void Render(IEnumerable<MusicTrack> source, string message)
        {
            items = source.ToList(); index = 0; list.Children.Clear();
            scroll.ScrollToTop();
            empty.Text = message;
            extras.Children.Clear();
            section.Text = (Term.Length>0 ? "Kết quả tìm kiếm" : tab==4 ? (collection==null ? "Danh sách trên máy" : collection.Name) : InQueue ? "Tiếp theo" : tab==1 ? "Đã thích" : tab==3 ? "Xem nhiều nhất" : "Đã xem gần đây")
                + (items.Count>0 ? "  ·  "+items.Count : "");
            section.ToolTip=section.Text;
            saveList.Visibility=items.Count>0 ? Visibility.Visible : Visibility.Collapsed;
            saveList.Content=InQueue ? "Lưu danh sách" : "Phát tất cả";
            action.Visibility=items.Count==0 ? Visibility.Hidden : Visibility.Visible;
            action.Content=InQueue ? "Xóa hết" : "Thêm tất cả";
            action.ToolTip=InQueue ? "Xóa các video đang chờ" : "Thêm vào cuối hàng đợi";
            if (InQueue) Suggestions();
            empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (tab==4 && Term.Length==0 && collection==null) DrawCollections();
            note.Text = "Bấm để xem tại đây     ·     Enter  phát và đóng     ·     Shift + Enter  phát kế     ·     Ctrl + Enter  thêm vào hàng đợi     ·     Esc  đóng";
            for (int i = 0; i < items.Count; i++)
            {
                int pos = i; var item = items[i];
                var row = Ui.Columns(76, 9, -1, 0, 28, 28, 28);
                var art = new Image { Width = 76, Height = 43, Stretch = Stretch.UniformToFill, Source = MusicTrack.Cover(item.Id),
                    Clip = new RectangleGeometry(new Rect(0,0,76,43),7,7) };
                Ui.Put(row, new Border { Background = Ui.Track, CornerRadius = new CornerRadius(7), Height = 43,
                    Child = new Grid { Children = { Ui.Icon("M7,5 L19,12 L7,19 Z", Ui.Muted), art } } });
                var caption = Ui.Text(item.Label, 12, Ui.Ink, true);
                caption.ToolTip = item.Label;
                string channel = string.IsNullOrEmpty(item.Artist) ? (item.Id == null ? "Playlist YouTube" : "YouTube") : item.Artist;
                string stamp = tab==3 && Term.Length==0 ? item.Plays+" lượt" : item.Length;
                var labels = Ui.Vertical(caption, Ui.Space(0,3), Ui.Text((string.IsNullOrEmpty(stamp) ? "" : stamp+"  ·  ")+channel, 10.5,Ui.Muted));
                labels.VerticalAlignment = VerticalAlignment.Center;
                labels.Margin = new Thickness(0,0,5,0);
                Ui.Put(row, labels, 2); Ui.Put(row, Ui.Space(0), 3);
                var heart = Tool(MusicControls.Heart, "Yêu thích trên máy", () => ToggleFavorite(pos), Ui.Muted, 28);
                PaintHeart(heart, item);
                Ui.Put(row, heart, 4);
                Ui.Put(row, Tool("M5,6 L13,12 L5,18 Z M17,6 V18", InQueue ? "Đưa lên đầu" : "Phát tiếp theo",
                    () => Choose(pos, 1), Ui.Blue, 28), 5);
                Ui.Put(row, Tool(InQueue ? "M6,6 L18,18 M6,18 L18,6" : "M5,12 H19 M12,5 V19",
                    InQueue ? "Bỏ khỏi hàng đợi" : "Thêm vào hàng đợi", () => Choose(pos, 2), Ui.Muted, 28), 6);
                var frame = new Border { Height = 59, Child = row, Background = Brushes.Transparent, Padding = new Thickness(7,4,5,4),
                    CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand };
                frame.MouseMove += (s,e) => { if (index != pos) Select(pos, false); };
                frame.MouseLeftButtonUp += (s,e) => { if (frame.IsMouseOver) { e.Handled = true; PlayHere(InQueue ? shelf.Take(pos) : item); } };
                list.Children.Add(frame);
            }
            if (items.Count > 0) Select(0, false);
        }

        private void PaintHeart(Button button, MusicTrack item)
        {
            button.Content = Ui.Icon(MusicControls.Heart, shelf.Liked(item) ? Ui.Red : Ui.Muted, 15);
        }

        private void ToggleFavorite(int pos)
        {
            var item = items[pos];
            bool removeRow = Term.Length == 0 && tab == 1;
            if (!shelf.Like(item)) { note.Text = "Danh sách yêu thích đã đầy."; return; }
            if (!removeRow && pos < list.Children.Count)
                PaintHeart((Button)((Grid)((Border)list.Children[pos]).Child).Children[3], item);
            note.Text = shelf.Liked(item) ? "Đã lưu vào Yêu thích trên máy." : "Đã bỏ khỏi Yêu thích.";
        }

        private void Select(int value, bool reveal)
        {
            if (items.Count == 0) return;
            ((Border)list.Children[index]).Background = Brushes.Transparent;
            index = (value + items.Count) % items.Count;
            var selected = (Border)list.Children[index];
            selected.Background = Ui.Track;
            if (reveal) selected.BringIntoView();
        }

        private void HandleKey(object sender, KeyEventArgs e)
        {
            if (editor.Visibility==Visibility.Visible && (e.Key==Key.Escape || e.Key==Key.Enter)) {
                e.Handled=true;
                if (e.Key==Key.Enter) SaveQueue(); else CancelSave();
                return;
            }
            if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { input.Focus(); input.SelectAll(); e.Handled=true; return; }
            if (!input.IsKeyboardFocusWithin && e.OriginalSource != input) return;
            if (e.Key == Key.Down || e.Key == Key.Up)
            { e.Handled = true; Select(index + (e.Key == Key.Down ? 1 : -1), true); return; }
            if (e.Key == Key.Delete && InQueue && items.Count != 0) { e.Handled = true; Choose(index,2); return; }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (e.IsRepeat || (InQueue && (Keyboard.Modifiers & ModifierKeys.Control) != 0)) return;
            int mode = (Keyboard.Modifiers & ModifierKeys.Control) != 0 ? 2 : (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1 : 0;
            if (searching)
            {
                pending = mode;
                if (debounce.IsEnabled) { debounce.Stop(); Find(); }
                return;
            }
            Choose(index,mode);
        }

        private void Choose(int pos, int mode)
        {
            if (closed || pos < 0 || pos >= items.Count) return;
            var track = items[pos];
            if (mode == 0)
            {
                bool dequeue = InQueue;
                Close();
                if (dequeue) shelf.Take(pos);
                play(track);
                return;
            }
            if (InQueue)
            {
                if (mode == 1) shelf.MoveFirst(pos);
                else { shelf.Take(pos); if (items.Count > 0) Select(Math.Min(pos,items.Count-1), true); }
            }
            else
            {
                if (!shelf.Add(track, mode == 1)) note.Text = "Hàng đợi đã đủ 100 bài.";
                else note.Text = (mode == 1 ? "Sẽ phát tiếp  ·  " : "Đã thêm vào hàng đợi  ·  ") + track.Label;
            }
            if (shelf.SaveFailed) note.Text = "Chưa lưu được danh sách trên máy.";
            input.Focus();
        }

        private void PlayHere(MusicTrack item)
        {
            if (closed || item == null) return;
            WatchHere();
            play(item);
            input.Focus();
        }

        private void CancelSave()
        {
            editor.Visibility=Visibility.Collapsed;
            note.Text="Hủy lưu danh sách.";
            input.Focus();
        }

        private void SaveQueue()
        {
            string error=shelf.SaveCollection(nameBox.Text);
            if(error.Length>0){ note.Text=error; nameBox.Focus(); return; }
            Switch(4);
            note.Text="Đã lưu danh sách trên máy. Bấm vào tên để xem các video.";
        }

        private void StartGroup()
        {
            if(InQueue)
            {
                editor.Visibility=Visibility.Visible; nameBox.Clear(); nameBox.Focus();
                note.Text="Nhập tên danh sách rồi nhấn Enter để lưu hàng đợi trên máy.";
                return;
            }
            if(items.Count==0)return;
            var first=items[0];
            if(!shelf.QueueNextGroup(items)){note.Text="Hàng đợi không đủ chỗ. Bỏ bớt video rồi thử lại.";return;}
            Switch(2);
            PlayHere(first);
        }

        private void DrawCollections()
        {
            if (shelf.Collections.Count==0) return;
            empty.Visibility=Visibility.Collapsed;
            foreach(var group in shelf.Collections)
            {
                var row=Ui.Columns(-1,78);
                var open=Ui.Button("",()=>{collection=group; ShowLocal(); input.Focus(); Ui.AnimateTab(scroll,1);},Ui.Blue,group.Name,stretch:true);
                open.Background=open.BorderBrush=Brushes.Transparent;
                var tile=Ui.Columns(55,10,-1);
                Ui.Put(tile,new Image { Source=MusicTrack.Cover(group.Videos[0].Id), Width=55, Height=32,Stretch=Stretch.UniformToFill });
                Ui.Put(tile,Ui.Vertical(Ui.Text(group.Name,13,Ui.Ink,true),Ui.Text(group.Videos.Count+" video",11,Ui.Muted)),2);
                open.Content=tile;
                Button remove=null;
                remove=Link("Xóa",()=>{
                    if((string)remove.Content=="Xác nhận") shelf.DeleteCollection(group);
                    else { remove.Content="Xác nhận"; remove.Foreground=Ui.Red; }
                });
                Ui.Put(row,open); Ui.Put(row,remove,1);
                extras.Children.Add(row);
            }
        }

        private void GroupAction()
        {
            if (InQueue)
            {
                if ((string)action.Content != "Xác nhận xóa") { action.Content="Xác nhận xóa"; return; }
                shelf.ClearQueue(); return;
            }
            int before=shelf.Queue.Count;
            shelf.AppendGroup(items);
            note.Text="Đã thêm "+(shelf.Queue.Count-before)+" video vào hàng đợi. Các video đã có được giữ nguyên.";
        }

        private void Suggestions()
        {
            string current=player==null || player.CurrentTrack==null ? null : player.CurrentTrack.Url;
            var picks=shelf.Frequent.Concat(shelf.Favorites).Concat(shelf.Recent)
                .Where(t=>t.Url!=current && !shelf.Queue.Any(q=>q.Url==t.Url))
                .GroupBy(t=>t.Url).Select(g=>g.First()).ToList();
            var channels=shelf.Recent.Concat(shelf.Favorites).Select(t=>t.Artist).Where(a=>!string.IsNullOrWhiteSpace(a))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            if(picks.Count==0 && shelf.Queue.Count>0 && channels.Count==0)return;
            var renew=Link("Đổi gợi ý",()=>{ rotation+=picks.Count>4 ? 4 : 1; extras.Children.Clear(); Suggestions(); Ui.AnimateTab(extras,1); });
            renew.Visibility=picks.Count>1 ? Visibility.Visible : Visibility.Hidden;
            extras.Children.Add(Ui.Space(0,9));extras.Children.Add(Ui.Rule());extras.Children.Add(Ui.Space(0,9));
            if(picks.Count!=0) extras.Children.Add(Ui.Row(Ui.Horizontal(Ui.Icon(Ui.SparkIcon,Ui.Purple,15),Ui.Space(6),Ui.Text("Gợi ý từ thư viện",12,Ui.Ink,true)),renew));
            for(int j=0;j<Math.Min(4,picks.Count);j++)
            {
                var item=picks[(j+rotation)%picks.Count];
                var row=Ui.Columns(-1,34);
                var playIt=Ui.Button("",()=>PlayHere(item),Ui.Blue,item.Label,stretch:true);
                playIt.Padding=new Thickness(5); playIt.BorderBrush=playIt.Background=Brushes.Transparent;
                var label=Ui.Columns(66,9,-1);
                Ui.Put(label,new Image { Source=MusicTrack.Cover(item.Id),Width=66,Height=37,Stretch=Stretch.UniformToFill,
                    Clip=new RectangleGeometry(new Rect(0,0,66,37),6,6) });
                Ui.Put(label,Ui.Vertical(Ui.Text(item.Label,12,Ui.Ink,true),Ui.Text(item.Artist??"YouTube",11,Ui.Muted)),2);
                playIt.Content=label; Ui.Put(row,playIt);
                Ui.Put(row,Tool("M5,12 H19 M12,5 V19","Thêm vào hàng đợi",()=>{ if(!shelf.Add(item,false))note.Text="Hàng đợi đã đầy."; },Ui.Blue),1);
                extras.Children.Add(row);
            }
            if(channels.Count==0 && shelf.Recent.Count==0)
                channels.AddRange(new[]{"Nhạc Việt mới","Piano thư giãn","Du lịch Việt Nam 4K"});
            if(channels.Count==0)return;
            extras.Children.Add(Ui.Space(0,15));
            extras.Children.Add(Ui.Horizontal(Ui.Icon(SearchIcon,Ui.Blue,15),Ui.Space(6),
                Ui.Text(shelf.Recent.Count==0 ? "Khám phá trên YouTube" : "Tìm thêm video theo kênh",12,Ui.Ink,true)));
            extras.Children.Add(Ui.Space(0,7));
            foreach(var channel in channels)
            {
                var find=Ui.Button("",()=>{input.Text=channel;input.Focus();input.SelectAll();},Ui.Blue,"Tìm trên YouTube",stretch:true);
                find.Content=Ui.Row(Ui.Text(channel,12,Ui.Ink),Ui.Icon("M5,12 H19 M13,6 L19,12 L13,18",Ui.Muted,14));
                find.Margin=new Thickness(0,3,5,3);
                extras.Children.Add(find);
            }
        }

        private void OpenWeb()
        {
            string term = Term;
            Close();
            browse(term);
        }
    }
}
