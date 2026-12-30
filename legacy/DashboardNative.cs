using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;

namespace SecondScreen
{
    // On-demand compatibility hosts. Never run the WPF dashboard message loop or its tray.
    internal static class NativeHost
    {
        internal static bool Active,Test;
        internal static Process Owner;
        internal static Application App;
        internal static string[] Args;
        static TextWriter pipe;
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int id);
        [DllImport("kernel32.dll")] static extern bool SetStdHandle(int id, IntPtr handle);
        static ClaudeCliResult ReadClaudeQuota()
        {
            // The Rust launcher redirects all three handles. Keep those pipes out
            // of the interactive pseudoconsole or Claude selects --print mode.
            var input=GetStdHandle(-10);var output=GetStdHandle(-11);var error=GetStdHandle(-12);
            try {
                SetStdHandle(-10,IntPtr.Zero);SetStdHandle(-11,IntPtr.Zero);SetStdHandle(-12,IntPtr.Zero);
                return ClaudeCli.Read();
            } finally {
                SetStdHandle(-10,input);SetStdHandle(-11,output);SetStdHandle(-12,error);
            }
        }
        internal static void Send(string s) {
            try { if(pipe!=null){pipe.WriteLine(s);pipe.Flush();} } catch(IOException) {}
        }
        internal static void Result(object value) { Send(Json.Serialize(value)); }
        internal static string MediaCommand(GeminiReply reply) {
            switch(reply.Action){
                case "next_music":return "next";
                case "previous_music":return "previous";
                case "restart_music":return "restart";
                case "resume_music":return "play";
                case "favorite_music":return "like";
                case "pause_music":return "pause";
                case "music_volume":return "volume:"+reply.Volume;
                case "start_pomodoro":return "timer";
            }return null;
        }
        internal static void Run(string[] args)
        {
            Active=true;Args=args;Test=args.Contains("--test");
            pipe=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
            var cmd=args[1];
            try{
                Owner=Process.GetProcessById(int.Parse(args[2]));
                var config=Settings.Load();
                if(cmd=="direct"){
                    if(config.Oracle==null||!config.Oracle.Direct||config.Oracle.MetricsUrl!=config.VpsUrl)return;
                    using(var tunnel=new OracleTunnel()){
                        var v=tunnel.ReadDirect(config.Oracle).GetAwaiter().GetResult();
                        Result(new {cpu_percent=v.Cpu,vcpu=v.Vcpu,ram_used_gib=v.MemoryUsed,ram_total_gib=v.MemoryTotal,
                            disk_used_gib=v.DiskUsed,disk_total_gib=v.DiskTotal,rx_bytes_per_second=v.Down,tx_bytes_per_second=v.Up,services=v.Services,uptime_days=v.UptimeDays});
                    }return;
                }
                if(cmd=="refresh"){
                    UsageSnapshot a=null,g=null;
                    ClaudeCliResult claude=null;
                    if(config.On(Feature.Claude)&&config.ClaudeCliEnabled){
                        claude=ReadClaudeQuota();
                        a=claude.Snapshot;
                        Usage.SaveClaude(a);
                    }
                    if(config.On(Feature.Antigravity))g=Usage.Antigravity().Snapshot;
                    Result(new{Claude=Usage.ClaudeData(a),ClaudeStatus=claude==null?null:claude.Status,
                        GeminiFive=Left(g,false),GeminiWeek=Left(g,true)});return;
                }

                App=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                Ui.SetTheme(config.UseLightTheme);Owner.EnableRaisingEvents=true;
                Owner.Exited+=(s,e)=>App.Dispatcher.BeginInvoke(new Action(()=>App.Shutdown()));
                if(Owner.HasExited)return;
                App.Startup+=(s,e)=>{
                    try{
                        if(cmd=="player") {new VideoHost(config).Start(args);return;}
                        if(cmd=="advanced"||cmd=="claude"||cmd=="guide"||cmd=="location"||cmd=="vps"){
                            Dialog(cmd,config);App.Shutdown();return;
                        }
                        var host=new Dashboard(config);
                        host.RunPanel(cmd,args.Skip(3).Where(x=>x!="--test").ToArray());
                    }catch(Exception ex){Fail(ex);App.Shutdown(1);}
                };
                App.DispatcherUnhandledException+=(s,e)=>{Fail(e.Exception);e.Handled=true;App.Shutdown(1);};
                App.Run();
            }catch(Exception ex){Fail(ex);}
        }
        static void Fail(Exception ex){
            try{using(var log=new StreamWriter(Console.OpenStandardError(),new UTF8Encoding(false)))log.WriteLine(ex.GetType().Name+" "+ex.StackTrace);}catch{}
            if(!Test && App!=null)MessageBox.Show("Không mở được tiện ích. Anh thử đóng rồi mở lại từ Notch.","Màn hình phụ",MessageBoxButton.OK,MessageBoxImage.Warning);
            Environment.ExitCode=1;
        }
        static double? Left(UsageSnapshot s,bool week){if(s==null)return null;var q=week?s.Week:s.Five;return q==null?null:q.Remaining;}
        static void Dialog(string cmd,Settings settings)
        {
            Window window;Action save;
            if(cmd=="location"){
                var form=new WeatherLocationWindow(settings.Location);window=form;save=()=>{settings.Location=form.Result;};
            }else if(cmd=="vps"){
                var form=new OracleSetupWindow(settings.Oracle);window=form;save=()=>{settings.Oracle=form.Result;settings.VpsUrl=form.Result.MetricsUrl;};
            }else{
                var form=new SettingsWindow(settings,false,cmd=="guide");window=form;
                if(cmd=="claude")form.ContentRendered+=(s,e)=>form.ShowClaudeSettings();
                if(cmd=="guide"&&!Test)form.ContentRendered+=(s,e)=>Settings.MarkWelcomed();
                int old=settings.FocusMinutes;
                save=()=>{
                    if(settings.Timer!=null&&!settings.Timer.OnBreak&&settings.Timer.EndUtcTicks==0&&settings.Timer.Seconds==old*60)settings.Timer.Seconds=settings.FocusMinutes*60;
                    if(form.SearchAfterSave)Send("video");
                };
            }
            window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            if(Test)Offscreen(window);
            if(window.ShowDialog()==true&&!Test){
                save();
                var latest=Settings.Load();
                settings.YouTubeUrl=latest.YouTubeUrl;
                if(latest.Timer!=null&&latest.Timer.EndUtcTicks>0)settings.Timer=latest.Timer;
                settings.Save();
            }
        }
        internal static void Offscreen(Window window){
            window.ShowInTaskbar=false;window.ShowActivated=false;window.WindowStartupLocation=WindowStartupLocation.Manual;
            window.Left=-15000;window.Top=-15000;
            window.ContentRendered+=(s,e)=>{
                var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(550)};
                t.Tick+=(o,ev)=>{t.Stop();Send("ready");window.Close();};t.Start();
            };
        }
    }

    internal sealed partial class Dashboard
    {
        // The Slint dashboard is already alive. Build only what the six utility
        // panels need; skip the WPF dashboard controls, sensors and music library.
        internal Dashboard(Settings config)
        {
            settings=config;
            ShowInTaskbar=false;ShowActivated=false;
            screenCaption=new TextBlock();
            Action search=()=>NativeHost.Send("video");
            music=new YouTubePane("",link=>{},term=>search());
            island=new DynamicIsland(music,search,()=>NativeHost.Send("timer"),()=>NativeHost.Send("skip"));
            island.ThemeRequested+=()=>{
                settings.UseLightTheme=!Ui.IsLight;
                Ui.SetTheme(settings.UseLightTheme);
                island.ApplyTheme();NativeHost.Send("theme");
            };
            windowsNotices=new WindowsNotices(island.AddWindowsNotice,island.SetWindowsNoticeStatus,
                ()=>settings.NotchNotificationsClearedUtcTicks);
            island.WindowsHistoryCleared+=()=>{
                NativeHost.Send("history-cleared");
                settings.NotchNotificationsClearedUtcTicks=DateTime.UtcNow.Ticks;
                if(!NativeHost.Test)SaveSettings();
            };
            voiceTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(35)};
            voiceTimer.Tick+=(s,e)=>WatchVoiceRelease();
        }
        internal void RunPanel(string cmd,string[] paths)
        {
            exitRequested=true;
            NativeHost.App.SessionEnding+=(sender,e)=>{if(island.ScreenRecording)island.StopScreenRecording();};

            island.ConfigureTools(settings,()=>{if(!NativeHost.Test)SaveSettings();});
            island.ConfigureGemini(()=>GeminiKey.Read(settings.GeminiKeyProtected),RunGeminiAction,
                ()=>{var w=new SettingsWindow(settings,true,false);if(w.ShowDialog()==true)settings.Save();},
                "Ctrl+Alt+G",settings.GeminiReadVoiceReplies);
            var session=new InlinePanel(island,StartVoiceShortcut,()=>UpdateWindowsNotices(true));
            if(cmd=="panel")session.Connect(paths);
            else if(NativeHost.Test)session.Smoke(cmd);
            else throw new InvalidOperationException("Missing native Notch owner");
        }
    }

    // Only the functional controls are hosted here. Slint owns the outer shape,
    // title, navigation, pointer boundary and monitor selection for every page.
    internal sealed class InlinePanel
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int L,T,R,B; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);

        readonly DynamicIsland island;
        readonly Action voice,notices;
        readonly Window view;
        readonly ScrollViewer body;
        IntPtr anchor,handle;
        int serial,reported=-1,top=107;
        string active="",label="";
        bool shown,measuring,noticesStarted,queued;
        readonly RectangleGeometry reveal=new RectangleGeometry();
        readonly DispatcherTimer idle=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        internal InlinePanel(DynamicIsland source,Action voiceShortcut,Action showNotices)
        {
            island=source;voice=voiceShortcut;notices=showNotices;
            body=new ScrollViewer{Content=island.TakePanel(),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=495,MinHeight=86,
                Background=Brushes.Transparent,Focusable=false};
            view=new Window{Title="MHP · Panel",Content=body,Width=458,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=-15000,Top=0,ShowInTaskbar=false,
                ShowActivated=false,WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,
                FontFamily=Ui.AppFont,Background=Brushes.Transparent,Opacity=0};
            view.SizeChanged+=(s,e)=>Measure();
            view.MouseLeave+=(s,e)=>{if(shown)Send("leave");};
            view.MouseEnter+=(s,e)=>{if(shown)Send("enter");};
            view.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;Send("fold");}};
            view.Closing+=(s,e)=>{if(active!=""){e.Cancel=true;Send("fold");}};
            island.InlineChanged=()=>{
                if(queued)return;
                queued=true;
                view.Dispatcher.BeginInvoke(new Action(()=>{queued=false;Measure();}),DispatcherPriority.Loaded);
            };
            island.InlineFold=()=>Send("fold");
            island.InlineCapture=selecting=>{if(shown){view.Opacity=selecting?0:1;Send(selecting?"capture":"restore");}};
            idle.Tick+=(s,e)=>{if(!island.NativeBusy){idle.Stop();Send("idle");}};
        }
        void Send(string s){if(anchor!=IntPtr.Zero)NativeHost.Send("panel:"+serial+":"+s);}
        internal void Connect(string[] args)
        {
            long raw;uint pid;
            if(args.Length!=1||!long.TryParse(args[0],out raw))throw new InvalidDataException();
            anchor=new IntPtr(raw);
            if(GetWindowThreadProcessId(anchor,out pid)==0||pid!=NativeHost.Owner.Id)throw new InvalidDataException();
            var helper=new WindowInteropHelper(view);helper.Owner=anchor;handle=helper.EnsureHandle();
            Task.Run(()=>{
                try{
                    using(var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8)){
                        string line;
                        while((line=input.ReadLine())!=null){
                            var message=line;
                            view.Dispatcher.BeginInvoke(new Action(()=>Command(message)));
                        }
                    }
                }catch(IOException){}
                if(!view.Dispatcher.HasShutdownStarted)view.Dispatcher.BeginInvoke(new Action(()=>{active="";NativeHost.App.Shutdown();}));
            });
        }
        internal void Smoke(string cmd)
        {
            Open(cmd,new string[0]);
            var test=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
            test.Tick+=(s,e)=>{test.Stop();if(view.ActualHeight>0 && island.HasInlinePage)NativeHost.Send("ready");active="";NativeHost.App.Shutdown();};
            test.Start();
        }
        void Command(string line)
        {
            var fields=line.Split('\t');int id;
            if(fields.Length<2||!int.TryParse(fields[0],out id))return;
            if(fields[1]=="open"&&fields.Length>=4){
                int y;
                if(!int.TryParse(fields[2],out y)||y<40||y>160)return;
                top=y;serial=id;Open(fields[3],fields.Skip(4).ToArray());return;
            }
            if(fields[1]=="warm"){
                if(active==""){serial=id;idle.Stop();idle.Interval=TimeSpan.FromSeconds(5);idle.Start();}
                return;
            }
            if(fields[1]=="hide"){
                serial=id;active="";shown=false;view.Opacity=0;
                island.CloseInline();view.Hide();idle.Stop();idle.Interval=TimeSpan.FromSeconds(5);idle.Start();return;
            }
            if(id!=serial||active=="")return;
            switch(fields[1]){
                case "telegram":
                    long stamp;
                    if(active=="notices" && fields.Length==3 && long.TryParse(fields[2],out stamp)
                       && stamp>0 && stamp<=DateTime.MaxValue.Ticks){
                        if(NativeHost.Test)island.SetWindowsNoticesEnabled(true);
                        island.AddTelegramPopup(stamp);
                    }
                    break;
                case "place":Place();Measure();break;
                case "show":
                    int available;
                    if(fields.Length<3||!int.TryParse(fields[2],out available))available=reported;
                    // Show the first rows immediately and reveal the lower rows with the shell.
                    reveal.BeginAnimation(RectangleGeometry.RectProperty,null);
                    body.Clip=null;
                    if(available<reported){
                        var end=new System.Windows.Rect(0,0,458,reported);
                        reveal.Rect=end;
                        body.Clip=reveal;
                        var clip=new System.Windows.Media.Animation.RectAnimation(
                            new System.Windows.Rect(0,0,458,Math.Max(0,available)),end,TimeSpan.FromMilliseconds(120)){
                            DecelerationRatio=0.9,FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop};
                        clip.Completed+=(s,e)=>{if(id==serial)body.Clip=null;};
                        reveal.BeginAnimation(RectangleGeometry.RectProperty,clip);
                    }
                    shown=true;view.Opacity=1;
                    if(active=="gemini"&&!NativeHost.Test){view.Activate();island.FocusInline();}
                    Send("shown");break;
                case "leave":if(!view.IsMouseOver&&!island.InlineEngaged)Send("outside");break;
            }
        }
        void Open(string name,string[] files)
        {
            idle.Stop();active=name;shown=false;reported=-1;view.Opacity=0;
            if(name=="notices"&&!noticesStarted&&!NativeHost.Test){noticesStarted=true;notices();}
            island.OpenInline(name,files);body.ScrollToTop();
            if(!view.IsVisible)view.Show();
            if(name=="voice"&&!NativeHost.Test)voice();
            Place();Measure();
        }
        void Place()
        {
            Rect r;
            if(anchor==IntPtr.Zero||!GetWindowRect(anchor,out r))return;
            double scale=GetDpiForWindow(anchor)/96.0;
            int width=(int)Math.Round(458*scale),y=r.T+(int)Math.Round(top*scale);
            var area=Screen.FromHandle(anchor).Bounds;
            body.MaxHeight=Math.Max(100,Math.Min(590,(area.Bottom-y)/scale-42));
            int x=r.L+(r.R-r.L-width)/2;
            Rect current;
            if(!GetWindowRect(handle,out current)||current.L!=x||current.T!=y)
                SetWindowPos(handle,IntPtr.Zero,x,y,width,0,0x0015);
        }
        void Measure()
        {
            if(measuring||active==""||!view.IsVisible)return;
            measuring=true;
            try{
                view.UpdateLayout();Place();
                int height=(int)Math.Ceiling(view.ActualHeight);
                if(height<1)return;
                string page=island.InlineName;
                if(reported!=height||label!=page){
                    reported=height;label=page;Send("size:"+page+":"+height);
                }
            }finally{measuring=false;}
        }
    }

    internal sealed partial class DynamicIsland
    {
        internal Action InlineChanged,InlineFold;
        internal Action<bool> InlineCapture;
        internal bool NativeBusy { get {return ScreenRecording||DropActive||VoiceRecording||dropPanel.Interacting;} }
        internal bool InlineEngaged { get {return pageHost.IsMouseCaptureWithin||dropPanel.Interacting||dragHere||
            (page==IslandPage.Gemini&&geminiPanel.IsEngaged)||VoiceRecording;} }
        internal bool HasInlinePage {get{return page!=IslandPage.Activity&&pageHost.IsVisible;}}
        internal string InlineName {get{return page.ToString();}}
        internal Grid TakePanel(){
            StopSpring();
            ((Panel)pageHost.Parent).Children.Remove(pageHost);
            geminiPanel.RegionSelectionChanged+=v=>{if(InlineCapture!=null)InlineCapture(v);};
            notchTools.CaptureOverlayChanged+=v=>{if(InlineCapture!=null)InlineCapture(v);};
            return pageHost;
        }
        internal void FocusInline(){if(page==IslandPage.Gemini)geminiPanel.FocusInput();}
        internal void OpenInline(string name,string[] files){
            opened=true;closeTimer.Stop();geminiIdleTimer.Stop();
            switch(name){
                case "voice":case "gemini":SelectPage(IslandPage.Gemini);break;
                case "controls":SelectPage(IslandPage.Controls);break;
                case "notices":SelectPage(IslandPage.Notifications);break;
                case "tools":SelectPage(IslandPage.Tools);break;
                case "clipboard":SelectPage(IslandPage.Clipboard);break;
                case "drop":SelectPage(IslandPage.Drop);if(files.Length>0)dropPanel.Choose(files);break;
                default:throw new InvalidDataException("Unknown page");
            }
            Fit();
        }
        internal void CloseInline(){
            opened=false;closeTimer.Stop();geminiIdleTimer.Stop();clipboardPanel.ClosePanel();
            geminiPanel.CancelVoice();mediaTimer.Stop();
        }
    }
}
