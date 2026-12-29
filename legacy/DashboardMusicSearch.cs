using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace SecondScreen
{
    internal sealed class YouTubeSearchWindow : Window
    {
        private readonly TextBox query;
        private readonly Button playHere, login;
        private readonly TextBlock status;
        private readonly WebView2CompositionControl results;
        private readonly Action<string> selected;
        private bool closed, selecting, browsing, watching, ready;
        private string pendingAddress;
        private const string Home = "https://www.youtube.com/";
        private const string SignIn = Home + "signin?next=%2F";

        // Report only whether to offer sign-in. Never read account details or cookies.
        private const string LoginStateScript = @"
            (() => {
                if (window !== window.top || !['www.youtube.com','music.youtube.com','m.youtube.com','youtube.com'].includes(location.hostname)
                    || location.pathname.startsWith('/signin') || location.pathname.startsWith('/account')) return;
                let header, last, scheduled = false;
                const observer = new MutationObserver(schedule);
                function schedule() {
                    if (scheduled) return;
                    scheduled = true;
                    requestAnimationFrame(refresh);
                }
                function refresh() {
                    scheduled = false;
                    const next = document.querySelector('ytd-masthead, ytmusic-nav-bar, ytm-mobile-topbar-renderer');
                    if (next !== header) {
                        observer.disconnect();
                        header = next;
                        if (header) observer.observe(header, {childList:true, subtree:true});
                    }
                    const avatar = header?.querySelector('#avatar-btn, ytd-topbar-menu-button-renderer #avatar, ytmusic-settings-button #avatar');
                    const signIn = header?.querySelector('a[href*=""accounts.google.com/""], a[href^=""/signin""]');
                    const loggedIn = window.ytcfg?.get?.('LOGGED_IN');
                    const state = avatar || loggedIn === true ? 'youtube:account' :
                        signIn || loggedIn === false ? 'youtube:guest' : null;
                    if (!state || state === last) return;
                    last = state;
                    window.chrome.webview.postMessage(state);
                }
                document.addEventListener('DOMContentLoaded', refresh, {once:true});
                document.addEventListener('yt-navigate-finish', schedule);
                window.addEventListener('pageshow', () => { last = undefined; refresh(); });
            })();";

        // Search results are HTML inside WebView2, independent of the WPF ScrollViewer.
        private const string ScrollStyle = @"
            (() => {
                if (window !== window.top || !['www.youtube.com','music.youtube.com'].includes(location.hostname)
                    || location.pathname.startsWith('/signin') || location.pathname.startsWith('/account')) return;
                const install = () => {
                    const style = document.createElement('style');
                    style.id = 'dashboard-scroll';
                    style.textContent = `
                        html, html * { scrollbar-width: auto !important; scrollbar-color: auto !important; }
                        html::-webkit-scrollbar, html *::-webkit-scrollbar { width: 12px !important; height: 12px !important; }
                        ::-webkit-scrollbar-track, ::-webkit-scrollbar-corner { background: transparent !important; }
                        ::-webkit-scrollbar-button { display: none !important; }
                        html::-webkit-scrollbar-thumb, html *::-webkit-scrollbar-thumb {
                            background: rgba(77,92,114,.48) !important; background-clip: padding-box !important;
                            border: 3px solid transparent !important; border-radius: 10px !important;
                        }
                        @media (prefers-color-scheme: dark) {
                            html::-webkit-scrollbar-thumb, html *::-webkit-scrollbar-thumb { background-color: rgba(164,168,178,.5) !important; }
                        }
                        html::-webkit-scrollbar-thumb:hover, html *::-webkit-scrollbar-thumb:hover { background-color: #888e9a !important; }
                    `;
                    document.head.appendChild(style);
                };
                if (document.head) install();
                else document.addEventListener('DOMContentLoaded', install, { once: true });
            })();";

        public string SearchTerm { get { return query.Text.Trim(); } }
        internal bool Watching { get { return watching; } }

        public YouTubeSearchWindow(string initialQuery, Action<string> selected)
        {
            this.selected = selected;
            Title = "Tìm nhạc YouTube";
            Icon = Ui.AppIcon;
            Width = 760; Height = 660; MinWidth = 460; MinHeight = 410;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            Ui.ThemeWindow(this);

            query = new TextBox { Text = initialQuery ?? "", MaxLength = 2000, Background = Ui.Control, Foreground = Ui.Ink,
                CaretBrush = Ui.Ink, BorderBrush = Ui.Line, Padding = new Thickness(9, 6, 9, 6), MinHeight = 33, FontSize = 15,
                ToolTip = "Tên bài hát, ca sĩ hoặc link YouTube" };
            System.Windows.Automation.AutomationProperties.SetName(query, "Tên bài hát hoặc ca sĩ");
            query.KeyDown += (sender, args) => { if (args.Key == Key.Enter) { args.Handled = true; NavigateSearch(); } };
            var hint = Ui.Text("Tên bài hát, ca sĩ hoặc link YouTube", 13, Ui.Muted);
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(11, 0, 6, 0);
            hint.Visibility = query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            query.TextChanged += (sender, args) => hint.Visibility = query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var find = Ui.Button("Tìm", NavigateSearch, Ui.Red, filled: true);
            playHere = Ui.Button("Phát trên bảng", PlayCurrent, Ui.Blue);
            playHere.IsEnabled = false;
            var back = Ui.Button("‹", () => { if (ready && results.CoreWebView2.CanGoBack) results.CoreWebView2.GoBack(); }, tooltip: "Trang trước");
            var tools = Ui.Columns(36, 7, -1, 7, 63, 8, 116);
            Ui.Put(tools, back);
            Ui.Put(tools, query, 2);
            Ui.Put(tools, hint, 2);
            Ui.Put(tools, find, 4);
            Ui.Put(tools, playHere, 6);

            results = new WebView2CompositionControl();
            UpdateTheme();
            status = Ui.Text("Đang mở tìm kiếm YouTube…", 13, Ui.Muted);
            var home = Ui.Button("Trang chủ", () => Find(""));
            var library = Ui.Button("Thư viện", ShowLibrary);
            login = Ui.Button(YouTubeProfile.AccountLabel, ShowAccount, Ui.Blue, "Tài khoản YouTube riêng của ứng dụng");
            var navigation = Ui.Row(Ui.Horizontal(home, Ui.Space(7), library), login);
            var layout = Ui.Rows(34, 9, 33, 9, -1, 7, 20);
            layout.Margin = new Thickness(13);
            Ui.Put(layout, tools);
            Ui.Put(layout, navigation, row: 2);
            Ui.Put(layout, new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Child = results }, row: 4);
            Ui.Put(layout, status, row: 6);
            Content = layout;
            Loaded += (sender, args) => Initialize();
            Closed += (sender, args) => { closed = true; results.Dispose(); };
            PreviewKeyDown += (sender, args) => { if (args.Key == Key.Escape) { args.Handled = true; Close(); } };
        }

        public static string SearchAddress(string term)
        {
            return string.IsNullOrWhiteSpace(term) ? "https://www.youtube.com/" :
                "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(term.Trim());
        }

        public void Find(string term)
        {
            query.Text = term;
            NavigateSearch();
        }

        public void FocusQuery()
        {
            Keyboard.Focus(query);
            query.SelectAll();
        }

        private async void Initialize()
        {
            FocusQuery();
            try
            {
                var environment = await YouTubeProfile.GetAsync();
                if (closed) return;
                await results.EnsureCoreWebView2Async(environment);
                if (closed) return;
                var core = results.CoreWebView2;
                Ui.ApplyWebTheme(core);
                core.IsMuted = true;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                try { await core.AddScriptToExecuteOnDocumentCreatedAsync(ScrollStyle + LoginStateScript); }
                catch (COMException) { /* Search remains usable on older WebView2 runtimes. */ }
                if (closed) return;
                core.WebMessageReceived += (sender, args) =>
                {
                    if (closed || selecting || args.Source != core.Source || !Allowed(args.Source)) return;
                    string host = new Uri(args.Source).Host;
                    if (host != "www.youtube.com" && host != "music.youtube.com" && host != "m.youtube.com" && host != "youtube.com") return;
                    switch (args.WebMessageAsJson)
                    {
                        case "\"youtube:guest\"": YouTubeProfile.RememberAccount(false); break;
                        case "\"youtube:account\"": YouTubeProfile.RememberAccount(true); break;
                        default: return;
                    }
                    login.Content = YouTubeProfile.AccountLabel;
                };
                core.NavigationStarting += (sender, args) =>
                {
                    if (!Allowed(args.Uri))
                    {
                        args.Cancel = true;
                        SetStatus("Liên kết này nằm ngoài YouTube và trang đăng nhập Google.");
                        return;
                    }
                    var link = YouTubeLink.Parse(args.Uri);
                    if (watching || !args.IsUserInitiated || link == null) return;
                    args.Cancel = true;
                    Choose(link);
                };
                core.NewWindowRequested += (sender, args) =>
                {
                    args.Handled = true;
                    if (!args.IsUserInitiated || !Allowed(args.Uri)) return;
                    var link = YouTubeLink.Parse(args.Uri);
                    if (!watching && link != null) Choose(link);
                    else Navigate(args.Uri, watching);
                };
                core.SourceChanged += (sender, args) =>
                {
                    UpdateSelection(!args.IsNewDocument);
                };
                core.NavigationCompleted += (sender, args) =>
                {
                    if (closed || selecting) return;
                    if (args.IsSuccess) UpdateSelection();
                    else if (args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                        SetStatus("Chưa tải được trang. Bấm Trang chủ hoặc thử tìm lại.");
                };
                ready = true;
                Navigate(pendingAddress ?? SearchAddress(SearchTerm), watching);
            }
            catch (Exception error)
            {
                if (!(error is IOException) && !(error is COMException) && !(error is InvalidOperationException) &&
                    !(error is UnauthorizedAccessException) && !(error is WebView2RuntimeNotFoundException)) throw;
                if (!closed) SetStatus("Chưa mở được YouTube. Đóng cửa sổ và thử lại.");
            }
        }

        private static bool Allowed(string address)
        {
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !uri.IsDefaultPort || uri.UserInfo.Length != 0) return false;
            switch (uri.Host)
            {
                case "youtube.com": case "www.youtube.com": case "music.youtube.com": case "m.youtube.com":
                case "youtu.be": case "accounts.youtube.com": case "consent.youtube.com":
                case "accounts.google.com": case "consent.google.com": return true;
                default: return false;
            }
        }

        private void UpdateSelection(bool sameDocument = false)
        {
            if (closed || selecting) return;
            var core = results.CoreWebView2;
            string source = core.Source;
            bool fromBrowse = browsing;
            browsing = false;
            playHere.IsEnabled = false;
            if (!Allowed(source)) return;
            var uri = new Uri(source);
            login.IsEnabled = true;
            if (uri.Host == "accounts.google.com" || uri.Host == "accounts.youtube.com" ||
                uri.Host == "consent.google.com" || uri.Host == "consent.youtube.com" || uri.AbsolutePath.StartsWith("/signin"))
            {
                login.IsEnabled = false;
                SetStatus(uri.Host + "  ·  Nếu Google từ chối đăng nhập, bấm Trang chủ để dùng tiếp.");
                return;
            }
            var link = YouTubeLink.Parse(source);
            browsing = link == null;
            if (!watching && sameDocument && fromBrowse && link != null) { Choose(link); return; }
            playHere.IsEnabled = link != null && link.PlayerUrl != null;
            SetStatus(watching ? "Đang xem trên YouTube trong app. Bấm Tìm để quay lại tìm nhạc." :
                link == null ? "Chọn video hoặc playlist để phát trên bảng." : "Bấm Phát trên bảng để chuyển bài vào khung phát.");
        }

        internal void ShowLibrary() { query.Clear(); Navigate(Home + "feed/you"); }
        internal void ShowAccount()
        {
            results.Focus();
            Navigate(YouTubeProfile.HasAccount ? Home + "account" : SignIn);
        }

        public void Watch(string address)
        {
            var link = YouTubeLink.Parse(address);
            if (link != null) Navigate(link.WatchUrl, true);
        }

        private void NavigateSearch()
        {
            var link = YouTubeLink.Parse(SearchTerm);
            if (link != null) { Choose(link); return; }
            if (SearchTerm.Contains("://")) { SetStatus("Dùng link video hoặc playlist từ YouTube."); return; }
            Navigate(SearchAddress(SearchTerm));
        }

        private void Navigate(string address, bool watch = false)
        {
            if (closed || selecting || !Allowed(address)) return;
            watching = watch;
            browsing = false;
            playHere.IsEnabled = false;
            SetStatus("Đang mở YouTube…");
            if (!ready) { pendingAddress = address; return; }
            pendingAddress = null;
            var core = results.CoreWebView2;
            core.IsMuted = !watch;
            core.Navigate(address);
        }

        private void PlayCurrent()
        {
            var link = YouTubeLink.Parse(results.CoreWebView2 == null ? null : results.CoreWebView2.Source);
            if (link != null) Choose(link);
        }

        private void Choose(YouTubeLink link)
        {
            if (closed || selecting) return;
            selecting = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (closed) return;
                Close();
                selected(link.WatchUrl);
            }), DispatcherPriority.ContextIdle);
        }


        private void SetStatus(string message) { status.Text = message; status.ToolTip = message; }

        public void UpdateTheme()
        {
            var color = Ui.Inset.Color;
            results.DefaultBackgroundColor = System.Drawing.Color.FromArgb(color.R, color.G, color.B);
            Ui.ApplyWebTheme(results.CoreWebView2);
        }
    }
}
