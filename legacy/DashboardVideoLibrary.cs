using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SecondScreen
{
    internal sealed partial class QuickMusic
    {
        private const string SearchIcon = "M10,3 A7,7 0 1 0 10.01,3 M15,15 L21,21";
        private const string CloseIcon = "M6,6 L18,18 M6,18 L18,6";
        private const string Outside = "M10,5 H4 V20 H19 V14 M13,4 H20 V11 M20,4 L10,14";
        private const string Pin = "M8,3 H16 L15,11 L19,15 H5 L9,11 Z M12,15 V22";
        private YouTubePane player;
        private readonly Grid video = new Grid { Background = Brushes.Black, Visibility = Visibility.Collapsed };
        private readonly Grid posters = Ui.Columns(-1,10,-1,10,-1);
        private readonly Image backdrop = new Image { Stretch = Stretch.UniformToFill };
        private readonly TextBlock greeting = Ui.Text("",25,Brushes.White,true), headline = Ui.Text("",14,Brushes.White);
        private readonly TextBlock title = Ui.Text("",15,Ui.Ink,true), artist = Ui.Text("",11,Ui.Muted);
        private readonly TextBlock elapsed = Ui.Text("0:00",10,Ui.Muted), duration = Ui.Text("0:00",10,Ui.Muted);
        private readonly TextBlock section = Ui.Text("",13,Ui.Ink,true);
        private readonly StackPanel extras = new StackPanel();
        private Button enterVideo, toggle, prev, next, repeat, shuffle, speaker, heart, showRecent, showMost, more, pin, clear, action, similar, saved, saveList;
        private VideoCollection collection;
        private readonly TextBox nameBox = new TextBox { MaxLength=48, FontSize=13, VerticalContentAlignment=VerticalAlignment.Center,
            Foreground=Ui.Ink, CaretBrush=Ui.Ink, BorderThickness=new Thickness(0), Background=Brushes.Transparent };
        private Grid editor;
        private StackPanel pageArrows;
        private Slider progress, volume;
        private bool sync, popular;
        private string coverId;
        private int offset, rotation;
        internal bool Pinned { get; private set; }
        internal event Action AccountRequested;

        private static Button Tool(string glyph, string name, Action click, Brush color, int width = 30)
        {
            var b = DynamicIsland.IconButton(glyph,name,click,color,width);
            b.Background = Brushes.Transparent;
            b.BorderBrush = Brushes.Transparent;
            b.Height = width;
            return b;
        }

        private static Button Link(string label, Action click)
        {
            var b = Small(label, click);
            b.Background = Brushes.Transparent; b.BorderBrush = Brushes.Transparent;
            b.Foreground = Ui.Muted;
            b.Padding = new Thickness(5,1,5,1);
            b.FontSize = 11;
            return b;
        }

        private static Brush Tint(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

        private static FrameworkElement Landscape()
        {
            var sky = new Canvas { Width = 540, Height = 304, ClipToBounds = true,
                Background = new LinearGradientBrush { StartPoint = new Point(.4,0), EndPoint = new Point(.54,1),
                GradientStops = { new GradientStop(Color.FromRgb(25,31,72),0),
                     new GradientStop(Color.FromRgb(99,82,151),.44),
                     new GradientStop(Color.FromRgb(247,151,132),.74),new GradientStop(Color.FromRgb(44,32,75),1) } } };
            Action<string,string> layer = (geometry,color) => sky.Children.Add(new System.Windows.Shapes.Path
                { Data = Geometry.Parse(geometry), Fill = Tint(color) });
            var stars = new Random(43);
            for (int i=0;i<50;i++)
            {
                var dot = Ui.Dot(Brushes.White,i%5==0 ? 1.9 : 1);
                Canvas.SetLeft(dot, stars.Next(540)); Canvas.SetTop(dot, stars.Next(127));
                dot.Opacity = .32 + stars.NextDouble()*.55; sky.Children.Add(dot);
            }
            layer("M351,143 A49,49 0 1 1 449,143 A49,49 0 1 1 351,143","#FFF0CB");
            layer("M0,165 Q110,145 220,189 Q271,210 356,177 Q481,126 540,137 V304 H0Z","#675798");
            layer("M0,146 Q67,152 151,187 T340,200 Q451,195 540,160 V304 H0Z","#413D74");
            layer("M0,183 C97,200 162,224 280,223 S432,209 540,177 V304 H0Z","#242748");
            layer("M0,219 C122,204 232,264 380,249 Q458,244 540,206 V304 H0Z","#15172E");
            return new Viewbox { Child = sky, Stretch = Stretch.UniformToFill };
        }

        private Grid BuildWindow()
        {
            var logo = new Border { Width=30, Height=21, CornerRadius=new CornerRadius(6), Background=Tint("#F23D53"),
                Child = Ui.Icon(MusicControls.Play, Brushes.White, 15), VerticalAlignment=VerticalAlignment.Center };
            var brand = Ui.Horizontal(logo,Ui.Space(9),Ui.Text("YouTube",17,Ui.Ink,true));
            brand.Cursor = Cursors.SizeAll;
            brand.MouseLeftButtonDown += (s,e) => { if(e.LeftButton == MouseButtonState.Pressed) DragMove(); };
            var search = Ui.Columns(22,8,-1,26);
            Ui.Put(search,Ui.Icon(SearchIcon,Ui.Muted,18));
            Ui.Put(search,input,2); Ui.Put(search,hint,2);
            clear = Tool(CloseIcon,"Xóa nội dung tìm kiếm",()=>{ input.Clear(); input.Focus(); },Ui.Muted,24);
            Ui.Put(search,clear,3);
            var home = Small("Trang chủ",()=>{ Close(); browse(""); });
            home.ToolTip = "Mở trang chủ YouTube trong ứng dụng";
            var account = Small(YouTubeProfile.AccountLabel,()=>{
                Close();
                if(AccountRequested!=null)AccountRequested();
                else browse("");
            });
            account.Foreground = Ui.Blue;
            account.ToolTip = "Tài khoản YouTube riêng của ứng dụng";
            var web = Tool(Outside,"Mở nội dung tìm kiếm trên YouTube",OpenWeb,Ui.Muted);
            pin = Tool(Pin, "Ghim cửa sổ khi làm việc khác", () => {
                Pinned = !Pinned;
                YouTubePane.SetIcon(pin,Pin,Pinned ? Ui.Blue : Ui.Muted);
                pin.Background = Pinned ? Ui.Track : Brushes.Transparent;
                pin.ToolTip = Pinned ? "Bỏ ghim cửa sổ" : "Ghim cửa sổ khi làm việc khác";
            },Ui.Muted);
            var top = Ui.Columns(137,-1,12,306);
            Ui.Put(top,brand);
            Ui.Put(top,Ui.Well(search,new Thickness(12,4,8,4)),1);
            var actions=Ui.Horizontal(home,Ui.Space(6),account,Ui.Space(6),web,Ui.Space(4),pin,Ui.Space(4),Tool(CloseIcon,"Đóng (Esc)",Close,Ui.Muted));
            actions.HorizontalAlignment=HorizontalAlignment.Right;
            Ui.Put(top,actions,3);
            saved = Small("Đã lưu",()=>Switch(4));
            saved.ToolTip = "Danh sách phát trên máy";
            var tabs=Ui.Horizontal(queue,Ui.Space(4),recent,Ui.Space(4),favorites,Ui.Space(4),saved);
            action=Link("",GroupAction);
            saveList=Link("Lưu danh sách",StartGroup);
            var heading=Ui.Row(section,Ui.Horizontal(saveList,action));
            var right = Ui.Rows(34,7,1,32,-1);
            Ui.Put(right,tabs); Ui.Put(right,Ui.Rule(),row:2); Ui.Put(right,heading,row:3);
            Ui.Put(right,scroll,row:4);
            editor=Ui.Columns(-1,8,52,30);
            editor.Background=Ui.Inset; editor.Visibility=Visibility.Collapsed;
            AutomationProperties.SetName(nameBox,"Tên danh sách phát");
            Ui.Put(editor,Ui.Well(nameBox,new Thickness(8,2,8,2)));
            Ui.Put(editor,Small("Lưu",SaveQueue),2);
            Ui.Put(editor,Tool(CloseIcon,"Hủy lưu",CancelSave,Ui.Muted,26),3);
            Ui.Put(right,editor,row:3);
            var body = Ui.Columns(-1.42,18,-1);
            Ui.Put(body,BuildStage());
            var side = Ui.Well(right,new Thickness(12,10,8,8));
            side.CornerRadius = new CornerRadius(17);
            Ui.Put(body,side,2);
            var main = Ui.Rows(42,15,-1,5,22);
            Ui.Put(main,top); Ui.Put(main,body,row:2);
            Ui.Put(main,note,row:4);
            return main;
        }

        private FrameworkElement BuildStage()
        {
            var scene = new Grid { ClipToBounds = true };
            scene.SizeChanged += (s,e) => scene.Clip = new RectangleGeometry(new Rect(e.NewSize),16,16);
            scene.Children.Add(Landscape()); scene.Children.Add(backdrop);
            scene.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0,6,8,18),Color.FromArgb(240,7,8,17),90) });
            var overlay = Ui.Vertical(greeting,Ui.Space(0,5),headline,Ui.Space(0,15));
            enterVideo = Ui.Button("Xem tại đây", ShowVideo, Brushes.White, filled:true);
            enterVideo.Foreground = Tint("#10121A"); enterVideo.HorizontalAlignment = HorizontalAlignment.Left;
            enterVideo.Padding = new Thickness(16,7,16,7);
            overlay.Children.Add(enterVideo);
            overlay.VerticalAlignment = VerticalAlignment.Bottom; overlay.Margin = new Thickness(23,0,23,21);
            scene.Children.Add(overlay);
            var hero = new Grid { ClipToBounds = true };
            hero.Children.Add(scene); hero.Children.Add(video);
            heart = Tool(MusicControls.Heart,"Lưu vào Yêu thích",() => {
                if (player!=null && player.CurrentTrack!=null && !shelf.Like(player.CurrentTrack)) note.Text="Danh sách yêu thích đã đầy.";
            },Ui.Red);
            similar = Tool(Ui.SparkIcon,"Tìm video cùng kênh hoặc cùng chủ đề",FindSimilar,Ui.Purple);
            var open = Tool(Outside,"Xem trên YouTube trong ứng dụng",()=>{
                if(player==null || player.CurrentTrack==null) OpenWeb();
                else { Close(); player.OpenYouTube(); }
            },Ui.Muted);
            var caption = Ui.Vertical(title,Ui.Space(0,2),artist);
            caption.VerticalAlignment = VerticalAlignment.Center;
            var sendBack=Tool(Ui.MonitorIcon,"Trả video về Dashboard hoặc Notch",()=>{
                player.ShowInLibrary(null);video.Visibility=Visibility.Collapsed;
            },Ui.Blue);
            sendBack.SetBinding(VisibilityProperty,new System.Windows.Data.Binding("Visibility"){Source=video});
            var info = Ui.Row(caption,Ui.Horizontal(sendBack,similar,heart,open));
            var seekLine = Ui.Columns(44,-1,44);
            duration.HorizontalAlignment = HorizontalAlignment.Right;
            Ui.Put(seekLine,elapsed); Ui.Put(seekLine,duration,2);
            prev=Tool(MusicControls.Prev,"Video trước",()=>Command("previous"),Ui.Ink,33);
            next=Tool(MusicControls.Next,"Video tiếp theo",()=>Command("next"),Ui.Ink,33);
            toggle=Tool(MusicControls.Play,"Phát hoặc tạm dừng",()=>Command("toggle"),Ui.Ink,38);
            toggle.Background = Ui.Ink;
            shuffle=Tool(MusicControls.Shuffle,"Trộn hàng đợi",()=>{if(player!=null)player.ToggleShuffle();},Ui.Muted);
            repeat=Tool(MusicControls.Repeat,"Lặp lại video",()=>{if(player!=null)player.ToggleRepeat();},Ui.Muted);
            speaker=Tool(MusicControls.Speaker,"Bật hoặc tắt tiếng",()=>Command("mute"),Ui.Muted);
            volume=DynamicIsland.MakeSlider(Ui.Blue,69);
            AutomationProperties.SetName(volume,"Âm lượng YouTube");
            volume.ValueChanged+=(s,e)=>{if(!sync && player!=null)player.SetVolume((int)Math.Round(volume.Value));};
            var controls = Ui.Columns(-1,134,-1);
            Ui.Put(controls,Ui.Horizontal(shuffle,Ui.Space(3),repeat));
            var middle=Ui.Horizontal(prev,Ui.Space(10),toggle,Ui.Space(10),next);
            middle.HorizontalAlignment=HorizontalAlignment.Center;
            Ui.Put(controls,middle,1);
            var sound=Ui.Horizontal(speaker,volume); sound.HorizontalAlignment=HorizontalAlignment.Right;
            Ui.Put(controls,sound,2);
            showRecent = Link("Gần đây",()=>Rail(false));
            showMost = Link("Xem nhiều nhất",()=>Rail(true));
            more = Link("Xem tất cả",()=>Switch(popular ? 3 : 0));
            pageArrows=Ui.Horizontal(Tool("M15,5 L8,12 L15,19","Trang trước",()=>MovePage(-1),Ui.Muted,24),
                    Tool("M9,5 L16,12 L9,19","Trang sau",()=>MovePage(1),Ui.Muted,24));
            var rail = Ui.Row(Ui.Horizontal(showRecent,Ui.Space(5),showMost),Ui.Horizontal(more,Ui.Space(5),pageArrows));
            var stage=Ui.Rows(-1,47,17,40,1,34,131);
            Ui.Put(stage,hero);Ui.Put(stage,info,row:1);Ui.Put(stage,seekLine,row:2);Ui.Put(stage,controls,row:3);
            Ui.Put(stage,rail,row:5);Ui.Put(stage,posters,row:6);
            seekHost=seekLine;
            return stage;
        }

        private Grid seekHost;
        internal void BindPlayer(YouTubePane pane)
        {
            player=pane;
            progress=MusicControls.SeekBar(player);
            Ui.Put(seekHost,progress,1);
            player.PlaybackChanged+=SyncPlayer;
            player.StatusChanged+=SyncPlayer;
            Closing+=(s,e)=> {
                player.PlaybackChanged-=SyncPlayer; player.StatusChanged-=SyncPlayer;
                player.ShowInLibrary(null);
            };
            SyncPlayer();
        }

        private void Command(string name)
        {
            if(player==null)return;
            if(name=="toggle" && player.Playback==null && player.CurrentTrack==null && shelf.Queue.Count==0)
            { input.Focus(); return; }
            player.SendMedia(name);
        }

        private void FindSimilar()
        {
            var item=player==null ? null : player.CurrentTrack;
            if(item==null){ input.Focus(); return; }
            string query=string.IsNullOrWhiteSpace(item.Artist) ? item.Label : item.Artist;
            input.Text=query.Substring(0,Math.Min(160,query.Length)); input.Focus(); input.SelectAll();
        }

        private void WatchHere()
        {
            if(player==null || player.InLibrary) return;
            video.Visibility=Visibility.Visible;
            player.ShowInLibrary(video);
            UpdateLayout();
        }

        private void ShowVideo()
        {
            if (player==null || (player.CurrentTrack==null && shelf.Queue.Count==0)) { input.Focus(); input.SelectAll(); return; }
            WatchHere();
            if(player.Playback==null)Command("toggle");
            else if(!player.Playback.Playing)Command("play");
        }

        private void SyncPlayer()
        {
            if(closed || player==null)return;
            var p=player.Playback;
            var item=player.CurrentTrack;
            string id=p!=null && YouTubeLink.ValidVideoId(p.VideoId) ? p.VideoId : item==null ? null : item.Id;
            string label=p!=null && !string.IsNullOrWhiteSpace(p.Title) ? p.Title : item!=null ? item.Label : "YouTube Video";
            string channel=p!=null && !string.IsNullOrWhiteSpace(p.Artist) ? p.Artist : item!=null ? item.Artist : "";
            string status=player.StatusText;
            if(coverId!=id) {
                coverId=id;
                backdrop.Source=YouTubeLink.ValidVideoId(id) ? new System.Windows.Media.Imaging.BitmapImage(
                    new Uri("https://i.ytimg.com/vi/"+id+"/mqdefault.jpg")) : null;
            }
            var hour=DateTime.Now.Hour;
            greeting.Text = hour<11 ? "Chào buổi sáng" : hour<14 ? "Chào buổi trưa" : hour<18 ? "Chào buổi chiều" : "Chào buổi tối";
            headline.Text=item==null ? "Hôm nay bạn muốn xem gì?" : (p!=null && p.Playing ? "Đang phát  ·  " : "Xem tiếp  ·  ")+label;
            enterVideo.Content=item!=null ? "Xem tại đây" : shelf.Queue.Count>0 ? "Phát hàng đợi" : "Tìm video";
            title.Text=label; title.ToolTip=label;
            artist.Text=!string.IsNullOrEmpty(status) ? status : !string.IsNullOrWhiteSpace(channel) ? channel :
                item==null ? "Tìm theo tên video, nghệ sĩ hoặc dán liên kết YouTube" : "YouTube";
            artist.ToolTip=artist.Text;
            heart.IsEnabled=similar.IsEnabled=item!=null;
            prev.IsEnabled=player.CanPrevious; next.IsEnabled=player.CanNext;
            speaker.IsEnabled=volume.IsEnabled=p!=null;
            if(p!=null && !volume.IsMouseCaptureWithin){sync=true;volume.Value=p.Volume;sync=false;}
            MusicControls.Position(progress,p);
            elapsed.Text=MusicControls.Clock(p==null ? 0 : p.Position);
            duration.Text=MusicControls.Clock(p==null ? 0 : p.Duration);
            YouTubePane.SetIcon(toggle,p!=null && p.Playing ? MusicControls.Pause : MusicControls.Play,Ui.Background,21);
            YouTubePane.SetIcon(heart,MusicControls.Heart,shelf.Liked(item) ? Ui.Red : Ui.Muted);
            YouTubePane.SetIcon(shuffle,MusicControls.Shuffle,player.ShuffleEnabled ? Ui.Red : Ui.Muted);
            YouTubePane.SetIcon(repeat,MusicControls.Repeat,player.RepeatEnabled ? Ui.Red : Ui.Muted);
            YouTubePane.SetIcon(speaker,p!=null && p.Muted ? MusicControls.Silent : MusicControls.Speaker,Ui.Muted);
        }

        private void Rail(bool value) { popular=value;offset=0;DrawRail();Ui.AnimateTab(posters,1); }
        private List<MusicTrack> RailItems { get { return popular ? shelf.Frequent : shelf.Recent; } }
        private void MovePage(int direction)
        {
            int pages=(RailItems.Count+2)/3;
            if(pages<=1)return;
            offset=((offset/3+direction+pages)%pages)*3;
            DrawRail();Ui.AnimateTab(posters,direction);
        }

        private void DrawRail()
        {
            posters.Children.Clear();
            showRecent.Foreground=popular?Ui.Muted:Ui.Ink;
            showMost.Foreground=popular?Ui.Ink:Ui.Muted;
            showRecent.FontSize=popular?12:14;showMost.FontSize=popular?14:12;
            var source=RailItems;
            if(offset>=source.Count)offset=0;
            pageArrows.Visibility=source.Count>3 ? Visibility.Visible : Visibility.Collapsed;
            more.Visibility=source.Count>0 ? Visibility.Visible : Visibility.Collapsed;
            showRecent.Content=shelf.Recent.Count==0 ? "Khám phá" : "Gần đây";
            if(source.Count==0 && popular){
                var hintText=Ui.Wrap("Video sẽ được xếp hạng theo lượt phát trên máy này.",12,Ui.Muted);
                hintText.HorizontalAlignment=HorizontalAlignment.Center;
                Ui.Put(posters,hintText); Grid.SetColumnSpan(hintText,5);return;
            }
            string[] themes={"Lofi làm việc","Acoustic Việt","Live concert"};
            string[] colors={"#393C72","#82465B","#245B61"};
            for(int i=0;i<3;i++){
                int k=i+offset;
                var t=k<source.Count ? source[k] : null;
                if (t==null && source.Count>0) break;
                string topic=themes[i];
                var b=Ui.Button("",()=>{if(t!=null) PlayHere(t); else {input.Text=topic;input.Focus();input.SelectAll();}},Ui.Blue,
                    t!=null?t.Label:"Tìm "+topic,stretch:true);
                b.Padding=new Thickness(2);b.BorderBrush=b.Background=Brushes.Transparent;
                var imageBox=new Grid { Height=85,Background=t==null?Tint(colors[i]):Ui.Control,ClipToBounds=true };
                imageBox.SizeChanged+=(s,e)=>imageBox.Clip=new RectangleGeometry(new Rect(e.NewSize),10,10);
                if(t==null)imageBox.Children.Add(Ui.Icon(SearchIcon,Brushes.White,24));
                else {
                    imageBox.Children.Add(Ui.Icon(MusicControls.Play,Ui.Muted,22));
                    imageBox.Children.Add(new Image { Source=MusicTrack.Cover(t.Id), Stretch=Stretch.UniformToFill });
                    string tag=popular ? t.Plays+" lượt" : t.Length;
                    if(!string.IsNullOrWhiteSpace(tag)){
                        var badge=Ui.Pill(Ui.Text(tag,10,Brushes.White,true),Tint("#D00A0A0F"));
                        badge.Padding=new Thickness(6,2,6,2);
                        badge.HorizontalAlignment=HorizontalAlignment.Right;badge.VerticalAlignment=VerticalAlignment.Bottom;
                        badge.Margin=new Thickness(5);imageBox.Children.Add(badge);
                    }
                }
                b.Content=Ui.Vertical(imageBox,Ui.Space(0,5),Ui.Text(t==null?topic:t.Label,12,Ui.Ink,true),
                    Ui.Text(t==null?"Tìm trên YouTube":t.Artist??"YouTube",10,Ui.Muted));
                AutomationProperties.SetName(b,t==null?"Tìm "+topic:"Phát "+t.Label);
                Ui.Put(posters,b,i*2);
            }
        }
    }
}
