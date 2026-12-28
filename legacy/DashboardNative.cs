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
                    if(config.On(Feature.Claude)&&config.ClaudeCliEnabled)a=ClaudeCli.Read().Snapshot;
                    if(config.On(Feature.Antigravity))g=Usage.Antigravity().Snapshot;
                    Result(new{ClaudeFive=Left(a,false),ClaudeWeek=Left(a,true),GeminiFive=Left(g,false),GeminiWeek=Left(g,true)});return;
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
                        var host=new Dashboard(null,false,false,null);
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
        internal void RunPanel(string cmd,string[] paths)
        {
            // Reuse the existing control tree for specialist panels without showing Dashboard.
            exitRequested=true;
            // Do not let closing the application interrupt the encoder's final write.
            NativeHost.App.SessionEnding+=(sender,e)=>{if(island.ScreenRecording)island.StopScreenRecording();};
            dashboardRoot.Children.Remove(island);
            island.LayoutTransform=Transform.Identity;
            islandWindow=new IslandWindow(island,()=>island.Collapse(true));
            var screen=Screen.AllScreens.FirstOrDefault(x=>x.DeviceName==settings.NotchDisplay) ??
                Screen.AllScreens.FirstOrDefault(x=>!x.Primary) ?? Screen.PrimaryScreen;
            if(!NativeHost.Test)islandWindow.ContentRendered+=(o,e)=>NativeHost.Send("panel-visible");
            if(NativeHost.Test){
                islandWindow.Left=-15000;islandWindow.Top=-15000;islandWindow.ShowActivated=false;
                islandWindow.Topmost=false;islandWindow.Show();
            }else islandWindow.MoveTo(screen);
            island.ConfigureTools(settings,()=>{if(!NativeHost.Test) SaveSettings();});
            island.ConfigureGemini(()=>GeminiKey.Read(settings.GeminiKeyProtected),RunGeminiAction,
                ()=>{var w=new SettingsWindow(settings,true,false);if(w.ShowDialog()==true)settings.Save();},
                "Ctrl+Alt+G",settings.GeminiReadVoiceReplies);
            if(!NativeHost.Test && settings.NotchWindowsNotifications) UpdateWindowsNotices(cmd=="notices");
            island.Expand();
            if(cmd=="voice")StartVoiceShortcut();
            else if(cmd=="gemini")island.OpenGemini(!NativeHost.Test);
            else if(cmd=="clipboard"&&!NativeHost.Test)island.ToggleClipboard();
            else if(cmd=="tools")island.ToggleTools();
            else if(cmd=="controls")island.ToggleControlCenter();
            else if(cmd=="drop"||cmd=="notices")island.NativePage(cmd,paths);
            if(!NativeHost.Test){
                // The Slint home remains on-screen until the selected tab is ready to paint.
                island.SnapNativePage();

            }
            var wait=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
            int rounds=0;
            wait.Tick+=(o,e)=>{
                rounds++;
                if(NativeHost.Test&&rounds==3){NativeHost.Send("ready");island.Collapse(true);}
                if(rounds<3||island.IsExpanded||island.NativeBusy||island.NativeMoving)return;
                wait.Stop();NativeHost.App.Shutdown();
            };wait.Start();
        }
    }
    internal sealed partial class DynamicIsland
    {
        internal bool NativeMoving { get { return rendering; } }
        internal void SnapNativePage(){
            Fit();StopSpring();widthSpring.Snap(widthSpring.Target);heightSpring.Snap(heightSpring.Target);
            ApplySize();UpdateLayout();
        }
        internal bool NativeBusy { get {return ScreenRecording||DropActive||VoiceRecording||dropPanel.Interacting;} }
        internal void NativePage(string name,string[] items){
            if(name=="drop"){ShowDrop();if(items!=null&&items.Length>0)dropPanel.Choose(items);}
            else if(name=="notices"){SelectPage(IslandPage.Notifications);Fit();}
        }
    }
}
