// Build with legacy/build.ps1 -VideoFrameTest. Only the test entry point is used.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

namespace SecondScreen
{
    internal sealed partial class QuickMusic
    {
        internal void TestWatch() { WatchHere(); }
    }

    internal sealed partial class YouTubePane
    {
        [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent,IntPtr child);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        internal async Task CheckFrame(Window owner, string stage)
        {
            await Task.Delay(950);
            if (!browser.IsVisible || !IsWindowVisible(browser.Handle) ||
                !IsChild(new WindowInteropHelper(owner).Handle,browser.Handle) || Window.GetWindow(browser) != owner ||
                browser.ActualWidth < 200 || browser.ActualHeight < 200)
                throw new Exception("Player detached at " + stage);
            using (var stream = new MemoryStream())
            {
                await browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
                stream.Position = 0;
                using (var bitmap = new System.Drawing.Bitmap(stream))
                {
                    var colors = new HashSet<int>();
                    for (int y=bitmap.Height/5;y<bitmap.Height*4/5;y+=9)
                        for (int x=bitmap.Width/5;x<bitmap.Width*4/5;x+=9)
                            colors.Add(bitmap.GetPixel(x,y).ToArgb());
                    if (colors.Count < 24) throw new Exception("Blank frame at " + stage);
                    VideoFrames.Report(stage + " " + bitmap.Width + "x" + bitmap.Height + " center colors=" + colors.Count);
                }
            }
        }
    }

    internal static class VideoFrames
    {
        static readonly string Log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "frames.log");
        public static void Report(string text) { File.AppendAllText(Log,text+Environment.NewLine); }
        static void Show(Window view)
        {
            view.ShowInTaskbar=false;view.ShowActivated=false;view.WindowStartupLocation=WindowStartupLocation.Manual;
            view.Left=-15000;view.Top=-15000;
            view.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;
            view.Show();view.UpdateLayout();
        }
        static async Task WaitForPlayback(YouTubePane pane,double position)
        {
            var timer=Stopwatch.StartNew();
            while(timer.Elapsed.TotalSeconds<25){
                await Task.Delay(320);
                if(pane.Playback!=null && pane.Playback.Playing && pane.Playback.Position>position)return;
                pane.SendMedia("snapshot");
            }
            throw new Exception("Playback timeout "+pane.StatusText);
        }
        static async Task Check()
        {
            using(var pane=new YouTubePane(null,url=>{},term=>{})){
                pane.KeepPlayingWhenHidden(true);
                var view=new Window{Content=pane,WindowStyle=WindowStyle.None,Width=1016,Height=480};
                Show(view);
                pane.Open("https://www.youtube.com/watch?v=qGRU3sRbaYw",true);
                await WaitForPlayback(pane,1);
                await pane.CheckFrame(view,"dashboard");
                double start=pane.Playback.Position;
                view.Hide();
                await WaitForPlayback(pane,start+2);
                Report("background playback +2s");
                view.Show();view.UpdateLayout();
                await pane.CheckFrame(view,"restored");
                var quick=new QuickMusic(pane.Shelf,null,q=>{});
                quick.BindPlayer(pane);
                Show(quick);quick.TestWatch();
                await pane.CheckFrame(quick,"library");
                quick.Close();
                await pane.CheckFrame(view,"returned");
                view.WindowState=WindowState.Minimized;
                await WaitForPlayback(pane,pane.Playback.Position+2);
                view.WindowState=WindowState.Normal;
                view.Width=760;view.Height=360;view.UpdateLayout();
                await pane.CheckFrame(view,"after minimize and resize");
                view.Close();
            }
        }
        [STAThread] static int Main()
        {
            File.WriteAllText(Log,"");
            NativeHost.Test=true;
            var app=NativeHost.App=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.DispatcherUnhandledException+=(s,e)=>{e.Handled=true;Report(e.Exception.ToString());app.Shutdown(1);};
            app.Startup+=async(s,e)=>{
                try { await Check();Report("PASS");app.Shutdown(0); }
                catch(Exception error){Report(error.ToString());app.Shutdown(1);}
            };
            return app.Run();
        }
    }
}
