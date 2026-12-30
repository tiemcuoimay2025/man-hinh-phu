using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace SecondScreen
{
    internal static class YouTubeProfile
    {
        // Both views live on the dashboard dispatcher. Keep the existing browsing profile.
        private static Task<CoreWebView2Environment> environment;
        private static string DirectoryPath {
            get {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    NativeHost.Test ? "ManHinhPhu.Native" : "ManHinhPhu", NativeHost.Test ? "QA-WebView2" : "YouTubeBrowseView");
            }
        }
        // A UI hint only. No cookies, credentials or account identifiers are read.
        // QuickMusic can draw the last confirmed label without starting WebView2.
        private static string AccountHint {
            get { return Path.Combine(Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER") ?? DirectoryPath, "mhp-account-present"); }
        }
        private static bool? signedIn;
        internal static bool HasAccount { get { return signedIn ?? File.Exists(AccountHint); } }
        internal static string AccountLabel { get { return HasAccount ? "Tài khoản" : "Đăng nhập"; } }
        internal static void RememberAccount(bool present)
        {
            if (signedIn == present) return;
            signedIn = present;
            try {
                if (present && !File.Exists(AccountHint)) File.WriteAllBytes(AccountHint, new byte[0]);
                if (!present && File.Exists(AccountHint)) File.Delete(AccountHint);
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
        public static Task<CoreWebView2Environment> GetAsync()
        {
            if (environment == null || environment.IsFaulted || environment.IsCanceled)
            {
                // A Notch hotkey is a user action outside the embedded page. Scope playback
                // to this app's YouTube environment. Search and library views remain muted.
                var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required" + (NativeHost.Test ? " --mute-audio" : ""));
                environment = CoreWebView2Environment.CreateAsync(null, DirectoryPath, options);
            }
            return environment;
        }
    }

    internal sealed class YouTubePlayback
    {
        public string Title { get; set; }
        public string VideoId { get; set; }
        public string Artist { get; set; }
        public double Position { get; set; }
        public double Duration { get; set; }
        public int State { get; set; }
        public int Volume { get; set; }
        public bool Muted { get; set; }
        public bool Previous { get; set; }
        public bool Next { get; set; }
        internal bool Playing { get { return State == 1; } }
    }

    internal sealed class YouTubeLink
    {
        private static readonly Regex Video = new Regex("\\A[A-Za-z0-9_-]{11}\\z");
        private static readonly Regex Playlist = new Regex("\\A[A-Za-z0-9_-]{10,128}\\z");
        internal static bool ValidVideoId(string value) { return value != null && Video.IsMatch(value); }
        public string PlayerUrl { get; private set; }
        public string Id { get; private set; }
        public string ListId { get; private set; }
        public int Index { get; private set; }
        public string WatchUrl { get; private set; }

        public static bool IsYouTube(Uri uri)
        {
            return uri != null && uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
                (uri.Host == "youtube.com" || uri.Host.EndsWith(".youtube.com", StringComparison.Ordinal) || uri.Host == "youtu.be" ||
                    uri.Host == "www.youtube-nocookie.com");
        }

        public static YouTubeLink Parse(string text)
        {
            string link = (text ?? "").Trim();
            if (link.Length == 0 || link.Length > 2000) return null;
            if (link.IndexOf("://", StringComparison.Ordinal) < 0) link = "https://" + link;
            Uri uri;
            if (!Uri.TryCreate(link, UriKind.Absolute, out uri) || !IsYouTube(uri)) return null;
            var query = HttpUtility.ParseQueryString(uri.Query);
            string[] path = uri.AbsolutePath.Trim('/').Split('/');
            string video = null, list = query["list"];
            if (uri.Host == "youtu.be" && path.Length == 1) video = path[0];
            else if (path.Length == 1 && path[0] == "watch") video = query["v"];
            else if (path.Length == 2 && (path[0] == "shorts" || path[0] == "embed" || path[0] == "live")) video = path[1];
            else if (path.Length != 1 || path[0] != "playlist") return null;
            if (video == "videoseries") video = null;
            if ((video != null && !Video.IsMatch(video)) || (list != null && !Playlist.IsMatch(list))) return null;
            if (video == null && list == null) return null;

            string listQuery = list == null ? "" : "&list=" + list;
            int index = 0;
            if (list != null && int.TryParse(query["index"], out index) && index > 0 && index <= 10000) listQuery += "&index=" + index;
            const string youtube = "https://www.youtube.com/";
            // YouTube creates Mixes for its watch page. Embed the selected video on its own.
            bool mix = list != null && list.StartsWith("RD", StringComparison.Ordinal);
            return new YouTubeLink {
                Id = video, ListId = mix ? null : list, Index = index > 0 && index <= 10000 ? index - 1 : 0,
                PlayerUrl = video == null ? (mix ? null : youtube + "embed/videoseries?fs=0&autoplay=0" + listQuery) :
                    youtube + "embed/" + video + "?fs=0&autoplay=0" + (mix ? "" : listQuery),
                WatchUrl = video == null ? youtube + "playlist?" + listQuery.Substring(1) : youtube + "watch?v=" + video + listQuery
            };
        }
    }

    internal sealed partial class YouTubePane : Border, IDisposable
    {
        // Stable application identity from dashboard.manifest for desktop embed requests.
        private const string AppOrigin = "https://secondscreen.dashboard";
        private const string PlayerPage = AppOrigin + "/player";
        private readonly Grid playback;
        private Grid dashboardVideoHost;
        private Grid normalHost, libraryHost;
        private Panel notchSurface;
        private FrameworkElement away;
        internal bool InLibrary { get { return libraryHost != null; } }
        internal string StatusText { get { return status.Text; } }
        internal event Action StatusChanged;
        internal event Action VideoHostChanged;
        internal event Action PrepareVideo;
        internal bool VideoLoaded { get { return browser != null && browser.Visibility == Visibility.Visible; } }

        internal void PlaceVideo(Grid host, Panel surface = null)
        {
            normalHost = host;
            notchSurface = surface;
            MoveVideo();
        }

        internal void ShowInLibrary(Grid host)
        {
            if (libraryHost == host || disposed) return;
            libraryHost = host;
            MoveVideo();
            if (VideoHostChanged != null) VideoHostChanged();
            if (host == null && playWhenHidden && !IsVisible && normalHost == null && browser != null && PrepareVideo != null)
                PrepareVideo();
            RefreshControls();
        }

        private void MoveVideo()
        {
            Grid target = libraryHost ?? normalHost ?? dashboardVideoHost;
            away.Visibility = InLibrary ? Visibility.Visible : Visibility.Collapsed;
            if (playback.Parent == target) return;
            ((Grid)playback.Parent).Children.Remove(playback);
            target.Children.Add(playback);
            target.UpdateLayout();
        }
        private readonly FrameworkElement emptyPlayer;
        private readonly TextBlock status;
        private readonly Action<string> remember;
        private readonly Action<string> browseMusic;
        // A dedicated video rectangle can use Edge's child HWND directly. The
        // composition capture surface can go blank while audio keeps playing.
        private WebView2 browser;
        private Task browserInitialization;
        private string playerAddress, watchAddress;
        public FrameworkElement SearchBar { get; private set; }
        public event Action<string> OpenWatch;
        private int request;
        private bool disposed, playWhenHidden;
        private readonly JavaScriptSerializer mediaJson = new JavaScriptSerializer { MaxJsonLength = 4096 };
        public YouTubePlayback Playback { get; private set; }
        public event Action PlaybackChanged;
        internal event Action<string, string> PlaybackIssue;
        public bool HasAudio { get { return Playback != null && Playback.Playing && !Playback.Muted && browser != null &&
            browser.CoreWebView2 != null && browser.CoreWebView2.IsDocumentPlayingAudio; } }

        public YouTubePane(string lastAddress, Action<string> remember, Action<string> browseMusic)
        {
            this.remember = remember;
            this.browseMusic = browseMusic;
            Background = Ui.Card; BorderBrush = Ui.Edge; BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(22); Padding = new Thickness(11, 7, 11, 7);
            watchAddress = lastAddress;

            track = MusicTrack.FromUrl(lastAddress);
            playback = new Grid { Background = Ui.Inset, ClipToBounds = true };
            var start = Ui.Button("", () => browseMusic(null), Ui.Red, "Mở thư viện video YouTube");
            start.Background = Ui.Hero;
            start.Content = Ui.Vertical(Ui.Icon("M9,17 V5 L20,3 V15 M9,17 A3.5,3 0 1 1 8.99,17 M20,15 A3.5,3 0 1 1 19.99,15",Ui.Red,36),
                Ui.Space(0,12), Ui.Text("Tìm video",14,Ui.Ink,true));
            emptyPlayer = start;
            playback.Children.Add(emptyPlayer);
            status = Ui.Text("", 11, Ui.Muted);
            BuildPlayer();
        }


        private async Task InitializeBrowser()
        {
            var view = new WebView2 { Visibility = Visibility.Hidden };
            browser = view;
            // WebView2 releases its controller when the window used for initialization closes.
            // Give it the long-lived Dashboard/Notch window, even if the library is open.
            Panel owner = notchSurface ?? dashboardVideoHost;
            if (InLibrary && PresentationSource.FromVisual(owner) != null)
                owner.Children.Add(view);
            else playback.Children.Add(view);
            // Initialize only when a link is opened, under the current user's local app data.
            var environment = await YouTubeProfile.GetAsync();
            if (disposed || browser != view) return;
            await view.EnsureCoreWebView2Async(environment);
            if (disposed || browser != view) return;
            if (view.Parent != playback)
            {
                ((Panel)view.Parent).Children.Remove(view);
                playback.Children.Add(view);
            }
            var core = view.CoreWebView2;
            core.IsDocumentPlayingAudioChanged += (sender, args) => NotifyPlayback();
            core.PermissionRequested += (sender, args) =>
            {
                if (args.PermissionKind != CoreWebView2PermissionKind.Autoplay || !IsPlayerPage(core.Source)) return;
                Uri origin;
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out origin) || origin.Scheme != "https" || !origin.IsDefaultPort ||
                    (origin.Host != "secondscreen.dashboard" && origin.Host != "www.youtube.com")) return;
                args.SavesInProfile = false;
                args.State = CoreWebView2PermissionState.Allow;
            };
            Ui.ApplyWebTheme(core);
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.AddWebResourceRequestedFilter(PlayerPage + "*", CoreWebView2WebResourceContext.Document, CoreWebView2WebResourceRequestSourceKinds.Document);
            core.WebResourceRequested += (sender, args) =>
            {
                if (!IsPlayerPage(args.Request.Uri)) return;
                var html = new MemoryStream(Encoding.UTF8.GetBytes(PlayerHtml(playerAddress)));
                args.Response = core.Environment.CreateWebResourceResponse(html, 200, "OK", "Content-Type: text/html; charset=utf-8\r\n" +
                    "Cache-Control: no-store\r\nReferrer-Policy: strict-origin-when-cross-origin\r\n" +
                    "Content-Security-Policy: default-src 'none'; frame-src https://www.youtube.com; " +
                    "script-src 'nonce-youtube-player' https://www.youtube.com https://s.ytimg.com; style-src 'unsafe-inline'");
            };
            core.WebMessageReceived += (sender, args) =>
            {
                if (view.Visibility != Visibility.Visible || (!IsVisible && !playWhenHidden) || args.Source != PlayerPage + "?request=" + request) return;
                string message = args.TryGetWebMessageAsString();
                if (message.StartsWith("media:", StringComparison.Ordinal) && message.Length <= 4096)
                {
                    try
                    {
                        var state = mediaJson.Deserialize<YouTubePlayback>(message.Substring(6));
                        if (state == null || (expectedId != null && state.VideoId != expectedId)) return;
                        if (state.Playing) expectedId = null;
                        SetPlayback(state);
                    }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                    return;
                }
                if (message.StartsWith("error:", StringComparison.Ordinal)) { expectedId = null; SetPlayback(null); }
                switch (message)
                {
                    case "ready":
                        if (playerAddress != null && playerAddress.Contains("&autoplay=1")) StartSelectedTrack(request);
                        else SetStatus("Nhấn ▶ để phát.");
                        break;
                    case "blocked": SetStatus("Nhấn ▶ để phát."); break;
                    case "playing": SetStatus(""); break;
                    case "error:100": SetStatus("Video không có sẵn."); break;
                    case "error:101":
                    case "error:150": SetStatus("Chỉ phát trên YouTube. Bấm ↗ để mở."); break;
                    default:
                        if (message.StartsWith("error:", StringComparison.Ordinal)) SetStatus("Chưa phát được trong bảng.");
                        break;
                }
            };
            core.NewWindowRequested += (sender, args) =>
            {
                args.Handled = true;
                if (args.IsUserInitiated) RequestWatch(args.Uri);
            };
            core.NavigationStarting += (sender, args) =>
            {
                if (args.Uri == "about:blank" || IsPlayerPage(args.Uri)) return;
                args.Cancel = true;
                if (args.IsUserInitiated) RequestWatch(args.Uri);
            };
            core.NavigationCompleted += (sender, args) =>
            {
                if (!args.IsSuccess && args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && IsVisible &&
                    view.Visibility == Visibility.Visible && view.Source != null && IsPlayerPage(view.Source.AbsoluteUri))
                { SetPlayback(null); SetStatus("Chưa tải được trình phát. Anh có thể mở video trên YouTube."); }
            };
        }

        private async void StartSelectedTrack(int page)
        {
            // Complete the user's Play action once the API for this document is ready.
            var item = track;
            await Task.Delay(350);
            if (disposed || request != page || item != track || Playback == null || Playback.State != -1 || (!IsVisible && !playWhenHidden) ||
                browser == null || browser.CoreWebView2 == null || browser.CoreWebView2.Source != PlayerPage + "?request=" + page) return;
            try
            {
                await browser.CoreWebView2.ExecuteScriptAsync(
                    "if(usable && observedState===-1 && !document.body.dataset.blocked){snapshot();if(observedState===-1)player.playVideo();setTimeout(snapshot,900)}");
            }
            catch (InvalidOperationException) { return; }
            catch (COMException) { return; }
            await Task.Delay(2500);
            if (!disposed && request == page && item == track && Playback != null && Playback.State == -1)
                SetStatus("Nhấn ▶ để phát.");
        }


        private static bool IsPlayerPage(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Scheme == "https" && uri.Host == "secondscreen.dashboard" &&
                uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.AbsolutePath == "/player";
        }

        private static string PlayerHtml(string address)
        {
            string link = HttpUtility.HtmlAttributeEncode((address ?? "") + "&enablejsapi=1&origin=" + Uri.EscapeDataString(AppOrigin));
            return "<!doctype html><html lang='vi'><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>" +
                "<meta name='referrer' content='strict-origin-when-cross-origin'><title>Nhạc YouTube</title>" +
                "<style>html,body,iframe{margin:0;width:100%;height:100%;border:0;background:#0B0E14}iframe{display:block}</style>" +
                "<body><iframe id='yt-player' title='Trình phát YouTube' referrerpolicy='strict-origin-when-cross-origin' " +
                "allow='autoplay; encrypted-media; picture-in-picture' src='" + link + "'></iframe>" +
                "<script nonce='youtube-player'>let player, usable=false, observedState=-1;const web=window.chrome&&window.chrome.webview;" +
                "function report(state,code){document.body.dataset.playerState=state;if(web)web.postMessage(code===undefined?state:state+':'+code)}" +
                "function snapshot(){if(!usable||!web)return;try{const actual=player.getPlayerState();" +
                "if(observedState===-1&&actual===1){observedState=actual;report('playing')}" +
                "const v=(player.getVideoData&&player.getVideoData())||{}," +
                "url=new URL(player.getVideoUrl()||'https://www.youtube.com'),list=player.getPlaylist()||[],idx=player.getPlaylistIndex();" +
                "web.postMessage('media:'+JSON.stringify({Title:String(v.title||'').slice(0,300),VideoId:v.video_id||url.searchParams.get('v')," +
                "Artist:String(v.author||'').slice(0,120),Duration:player.getDuration()||0,Position:player.getCurrentTime()||0," +
                "State:observedState,Volume:player.getVolume()??100,Muted:player.isMuted(),Previous:idx>0,Next:idx>=0&&idx+1<list.length}));}catch(e){}}" +
                "if(web)web.addEventListener('message',e=>{if(!usable||typeof e.data!=='string')return;const cmd=e.data;" +
                "if(cmd==='toggle'){if(observedState===1)player.pauseVideo();else player.playVideo();}" +
                "else if(cmd==='pause')player.pauseVideo();else if(cmd==='play')player.playVideo();" +
                "else if(/^seek:[0-9]{1,7}$/.test(cmd))player.seekTo(Number(cmd.slice(5)),true);" +
                "else if(cmd.startsWith('load:')){const item=JSON.parse(cmd.slice(5));observedState=-1;" +
                "if(item.list)player.loadPlaylist({listType:'playlist',list:item.list,index:item.index});else player.loadVideoById(item.id);return;}" +
                "else if(cmd==='previous')player.previousVideo();else if(cmd==='next')player.nextVideo();" +
                "else if(cmd==='mute'){if(player.isMuted())player.unMute();else player.mute();}" +
                "else if(/^volume:\\d{1,3}$/.test(cmd)){player.setVolume(Math.min(100,Number(cmd.slice(7))));if(player.isMuted())player.unMute();}" +
                "if(cmd==='snapshot')snapshot();else setTimeout(snapshot,120);});" +
                "function onYouTubeIframeAPIReady(){player=new YT.Player('yt-player',{events:{onReady:function(e){player=e.target;usable=true;report('ready');snapshot() }," +
                "onAutoplayBlocked:function(){document.body.dataset.blocked='1';report('blocked')}," +
                "onError:function(event){usable=false;document.body.dataset.playerError=event.data;report('error',event.data)}," +
                "onStateChange:function(event){observedState=event.data;if(event.data===YT.PlayerState.PLAYING){usable=true;report('playing')}snapshot()}}})}" +
                "</script><script src='https://www.youtube.com/iframe_api' defer></script></body></html>";
        }

        public void Open(string link, bool play = false)
        {
            var item = MusicTrack.FromUrl(link);
            if (item == null) { SetStatus("Dùng link YouTube hợp lệ."); return; }
            if (play) PlayTrack(item);
            else { track = item; watchAddress = item.Url; LoadVideo(false); }
        }

        private void Submit() { if (track != null) PlayTrack(track); else browseMusic(null); }

        private async void LoadVideo(bool play)
        {
            YouTubeLink link = YouTubeLink.Parse(watchAddress);
            if (link == null) { SetStatus("Dán link video hoặc playlist YouTube hợp lệ."); return; }
            watchAddress = link.WatchUrl;
            if (link.PlayerUrl == null)
            {
                Suspend();
                remember(link.WatchUrl);
                SetStatus("Nghe Mix trong cửa sổ YouTube.");
                if (play) RequestWatch(watchAddress);
                return;
            }
            if (!IsVisible && playWhenHidden && (!InLibrary || normalHost == null) && PrepareVideo != null)
            {
                var selected = track;
                await Dispatcher.InvokeAsync(() => {
                    if (!disposed && selected == track && PrepareVideo != null) PrepareVideo();
                }, System.Windows.Threading.DispatcherPriority.Loaded);
                if (disposed || track != selected || (!IsVisible && !playWhenHidden)) return;
            }
            if (PresentationSource.FromVisual(playback) == null) { SetStatus("Mở trình phát YouTube để phát nhạc."); return; }
            Point upperLeft = playback.PointToScreen(new Point(0, 0));
            Point lowerRight = playback.PointToScreen(new Point(playback.ActualWidth, playback.ActualHeight));
            if (playback.ActualWidth < 200 || playback.ActualHeight < 200 || lowerRight.X - upperLeft.X < 200 || lowerRight.Y - upperLeft.Y < 200)
            { SetStatus("Phóng to cửa sổ để hiển thị trình phát YouTube."); return; }
            // Keep the iframe alive for ordinary changes. A watch link with a specific list item
            // but no index still needs YouTube to resolve that item's playlist position.
            bool canReuse = play && Playback != null && browser != null && browser.CoreWebView2 != null &&
                browser.CoreWebView2.Source == PlayerPage + "?request=" + request &&
                (link.ListId == null || link.Id == null || link.WatchUrl.Contains("&index="));
            expectedId = null;
            if (canReuse)
            {
                try
                {
                    expectedId = link.ListId == null ? link.Id : null;
                    browser.CoreWebView2.PostWebMessageAsString("load:" + mediaJson.Serialize(new { id = link.Id, list = link.ListId, index = link.Index }));
                    SetPlayback(null);
                    SetStatus("Đang chuyển bài…");
                    remember(link.WatchUrl);
                    return;
                }
                catch (COMException) { expectedId = null; }
                catch (InvalidOperationException) { expectedId = null; }
            }
            int current = ++request;
            SetPlayback(null);
            SetStatus("Đang tải trình phát YouTube…");
            try
            {
                if (browserInitialization != null && browserInitialization.IsCompleted && (browser == null || browser.CoreWebView2 == null))
                    ResetBrowser();
                if (browserInitialization == null) browserInitialization = InitializeBrowser();
                Task initialization = browserInitialization;
                await initialization;
                if (disposed || current != request || (!IsVisible && !playWhenHidden)) return;
                if (browser == null || browser.CoreWebView2 == null) { ResetBrowser(); SetStatus("Chọn lại video để mở trình phát."); return; }
                emptyPlayer.Visibility = Visibility.Collapsed;
                browser.Visibility = Visibility.Visible;
                playerAddress = play ? link.PlayerUrl.Replace("&autoplay=0", "&autoplay=1") : link.PlayerUrl;
                browser.CoreWebView2.Navigate(PlayerPage + "?request=" + current);
                remember(link.WatchUrl);
            }
            catch (Exception error)
            {
                if (!(error is InvalidOperationException) && !(error is COMException) && !(error is WebView2RuntimeNotFoundException) &&
                    !(error is IOException) && !(error is UnauthorizedAccessException) && !(error is ArgumentException)) throw;
                if (disposed || current != request) return;
                ResetBrowser();
                emptyPlayer.Visibility = Visibility.Visible;
                SetStatus("Chưa mở được trình phát. Thử Xem trong app.");
            }
        }

        internal void OpenYouTube()
        {
            if (YouTubeLink.Parse(watchAddress) == null) { if (LibraryRequested != null) LibraryRequested(); else browseMusic(null); }
            else RequestWatch(watchAddress);
        }

        private void RequestWatch(string text)
        {
            var link = YouTubeLink.Parse(text);
            if (disposed || link == null || OpenWatch == null) return;
            Dispatcher.BeginInvoke(new Action(() => { if (!disposed && OpenWatch != null) OpenWatch(link.WatchUrl); }));
        }

        private void SetStatus(string message)
        {
            status.Text = message; status.ToolTip = message;
            if (StatusChanged != null) StatusChanged();
            if (PlaybackIssue != null && track != null && message.Length > 0 && !message.StartsWith("Đang "))
                PlaybackIssue(track.Id, message);
        }
        private void SetPlayback(YouTubePlayback value)
        {
            Playback = value;
            UpdateTrack(value);
            RefreshControls();
            NotifyPlayback();
        }
        private void NotifyPlayback() { if (PlaybackChanged != null) PlaybackChanged(); }
        public void SendMedia(string command)
        {
            if(NativeHost.Active&&NativeHost.Args[1]!="player"){
                if(command=="next"||command=="previous"||command=="toggle"||command=="pause"||command=="play"||command.StartsWith("volume:",StringComparison.Ordinal))NativeHost.Send(command);
                return;
            }
            if (disposed || HandleTransport(command)) return;
            if (Playback == null || browser == null || browser.CoreWebView2 == null ||
                browser.Source == null || browser.Source.AbsoluteUri != PlayerPage + "?request=" + request) return;
            try { browser.CoreWebView2.PostWebMessageAsString(command); }
            catch (InvalidOperationException) { }
            catch (COMException) { }
        }
        public void SetVolume(int volume) { SendMedia("volume:" + volume.ToString(CultureInfo.InvariantCulture)); }

        public void UpdateTheme() { if (browser != null) Ui.ApplyWebTheme(browser.CoreWebView2); }

        public void KeepPlayingWhenHidden(bool value)
        {
            if (playWhenHidden == value) return;
            playWhenHidden = value;
            if (!value && !IsVisible) Suspend();
        }

        private void Suspend()
        {
            request++;
            advancing = false; expectedId = null;
            SetPlayback(null);
            // The player has actually stopped. Release its renderer instead of retaining a blank page.
            ResetBrowser();
            emptyPlayer.Visibility = Visibility.Visible;
            SetStatus("");
        }

        private void ResetBrowser()
        {
            if (browser != null)
            {
                var parent = browser.Parent as Panel;
                if (parent != null) parent.Children.Remove(browser);
                browser.Dispose();
                browser = null;
            }
            browserInitialization = null;
        }

        public void Dispose()
        {
            disposed = true;
            positionTimer.Stop();
            Shelf.Changed -= ShelfUpdated;
            ResetBrowser();
        }
    }
}
