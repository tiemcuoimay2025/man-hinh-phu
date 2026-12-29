using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;

namespace SecondScreen
{
    // The child owns all controllers, dialogs and COM references for exactly one playback session.
    internal sealed class VideoHost
    {
        [StructLayout(LayoutKind.Sequential)]struct Rect{public int l,t,r,b;}
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Rect r);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int height,uint flags);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        readonly Settings config;
        readonly Window view;
        readonly YouTubePane music;
        QuickMusic library;
        YouTubeSearchWindow web;
        bool closing,large,started,hidden;
        IntPtr board;
        readonly DispatcherTimer follow=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(700)};
        Rect previous;
        public VideoHost(Settings c)
        {
            config=c;
            music=new YouTubePane(NativeHost.Test?null:c.YouTubeUrl,url=>{
                if(NativeHost.Test)return;
                var current=Settings.Load();current.YouTubeUrl=url;current.Save();
            },q=>Search(q,false));
            if(!NativeHost.Test)music.LoadLibrary();
            music.KeepPlayingWhenHidden(true);
            music.QueueRequested+=from=>Search(null,true);
            music.LibraryRequested+=()=>Browser(null,null,true);
            music.OpenWatch+=url=>Browser(null,url,false);
            music.PlaybackChanged+=()=>{if(!closing)NativeHost.Result(music.Playback);};
            music.PlaybackIssue+=(id,why)=>{if(NativeHost.Test) NativeHost.Result(new{State=-100,Position=0});};
            var bar=Ui.Columns(-1,7,74,7,37);
            Ui.Put(bar,music.SearchBar);
            Ui.Put(bar,Ui.Button("Ẩn",Hide,Ui.Blue,"Tiếp tục phát nền"),2);
            Ui.Put(bar,Ui.Button("×",Stop,Ui.Red,"Dừng và đóng YouTube"),4);
            var content=Ui.Rows(37,5,-1);Ui.Put(content,bar);Ui.Put(content,music,row:2);
            view=new Window{Title="YouTube Video · Màn hình phụ",ShowInTaskbar=false,ShowActivated=false,Icon=Ui.AppIcon,
                WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Width=820,Height=480,Background=Ui.Background,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=-15000,Top=-15000,Content=content};
            view.Closed+=(s,e)=>Stop();
            view.StateChanged+=(s,e)=>{if(view.WindowState==WindowState.Minimized)follow.Stop();else if(!NativeHost.Test&&!hidden)follow.Start();};
            view.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Hide();}};
            follow.Tick+=(s,e)=>Place(false);
            NativeHost.App.Exit+=(s,e)=>{if(!closing){closing=true;music.Dispose();}};
        }
        internal void Start(string[] args)
        {
            large=args.Contains("--large");
            long raw;uint owner;
            if(args.Length>=5&&long.TryParse(args[4],out raw)&&GetWindowThreadProcessId(new IntPtr(raw),out owner)!=0&&owner==NativeHost.Owner.Id)board=new IntPtr(raw);
            if(!NativeHost.Test&&board!=IntPtr.Zero&&IsWindowVisible(board))new WindowInteropHelper(view).Owner=board;
            var action=args.Length>3?args[3]:"video";
            if(action!="library")Show();
            else hidden=true;
            view.Dispatcher.BeginInvoke(new Action(()=>Command(action)),DispatcherPriority.Loaded);
            Task.Run(()=>{
                try{
                    using(var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8)){
                        string line;
                        while((line=input.ReadLine())!=null){
                            var command=line;view.Dispatcher.BeginInvoke(new Action(()=>Command(command)));
                            if(line=="stop")return;
                        }
                    }
                }catch(IOException){}catch(InvalidOperationException){}
                if(!closing&&!view.Dispatcher.HasShutdownStarted)view.Dispatcher.BeginInvoke(new Action(Stop));
            });
        }
        void Show()
        {
            if(closing)return;
            hidden=false;
            if(!view.IsVisible)view.Show();
            if(view.WindowState==WindowState.Minimized)view.WindowState=WindowState.Normal;
            Place(true);view.UpdateLayout();
            if(!NativeHost.Test&&board!=IntPtr.Zero)follow.Start();
        }
        void Hide(){hidden=true;follow.Stop();view.Hide();}
        void Place(bool force)
        {
            if(NativeHost.Test||closing||hidden)return;
            Rect r;
            bool dock=board!=IntPtr.Zero&&IsWindowVisible(board)&&GetWindowRect(board,out r);
            if(!dock){
                var area=Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
                r=new Rect{l=area.Left,t=area.Top,r=area.Right,b=area.Bottom};
            }else if(!GetWindowRect(board,out r))return;
            if(!force&&r.l==previous.l&&r.t==previous.t&&r.r==previous.r&&r.b==previous.b)return;
            previous=r;
            int w=r.r-r.l,h=r.b-r.t;
            double u=Math.Min(w/810.0,h/1440.0);
            int top=73+((config.On(Feature.Clock)||config.On(Feature.Weather)||config.On(Feature.Timer))?296:0)+(config.On(Feature.Computer)?284:0)+
                ((config.On(Feature.Ai)||config.On(Feature.Vps))&&!large?338:0);
            int px=(int)(762*u),py=(int)(Math.Min(756,1399-top)*u);
            int x=r.l+(w-px)/2,y=r.t+(h-(int)(1440*u))/2+(int)(top*u);
            double dpi=VisualTreeHelper.GetDpi(view).DpiScaleX;
            if(!dock||px<625*dpi||py<328*dpi){px=Math.Min(930,(int)(Screen.FromHandle(board).WorkingArea.Width*0.92));py=(int)(px*0.57);x=r.l+(w-px)/2;y=r.t+(h-py)/2;}
            SetWindowPos(new WindowInteropHelper(view).Handle,IntPtr.Zero,x,y,px,py,0x0014);
        }
        void Stop(){
            if(closing)return;closing=true;follow.Stop();
            if(library!=null)library.Close();if(web!=null)web.Close();
            music.Dispose();NativeHost.App.Shutdown();
        }
        void AfterSearch(){
            if(closing)return;
            view.Dispatcher.BeginInvoke(new Action(()=>{
                if(!closing&&!started&&web==null&&library==null&&music.Playback==null&&!music.VideoLoaded)Stop();
            }),DispatcherPriority.ContextIdle);
        }
        void Search(string term,bool queue)
        {
            if(closing||NativeHost.Test)return;
            if(!config.On(Feature.MusicSearch)){Show();return;}
            if(library==null){
                var dlg=new QuickMusic(music.Shelf,item=>{
                    if(closing)return;
                    started=true;Show();music.PlayTrack(item);
                },q=>Browser(q,null,false));
                dlg.AccountRequested+=()=>Browser(null,null,false,true);
                dlg.BindPlayer(music);library=dlg;
                dlg.Closed+=(s,e)=>{library=null;AfterSearch();};
                dlg.Deactivated+=(s,e)=>dlg.Dispatcher.BeginInvoke(new Action(()=>{
                    if(library==dlg&&!dlg.Pinned&&!dlg.IsActive&&dlg.IsVisible&&!closing)dlg.Close();
                }),DispatcherPriority.ContextIdle);
                dlg.Topmost=true;dlg.Show();
                var rect=Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
                double scale=Math.Min(VisualTreeHelper.GetDpi(dlg).DpiScaleX,Math.Min((rect.Width-12)/984.0,(rect.Height-12)/674.0));
                int ww=(int)(984*scale),hh=(int)(674*scale);
                SetWindowPos(new WindowInteropHelper(dlg).Handle,IntPtr.Zero,rect.Left+(rect.Width-ww)/2,rect.Top+(rect.Height-hh)/3,ww,hh,0x0014);
            }
            library.Activate();library.Begin(term,queue);
        }
        void Browser(string term,string url,bool personal,bool account=false){
            if(NativeHost.Test||closing)return;
            bool created=web==null;
            if(web==null){
                web=new YouTubeSearchWindow(term??"",link=>{started=true;Show();music.Open(link,true);});
                web.Closed+=(s,e)=>{web=null;AfterSearch();};web.Show();
            }
            if(url!=null){music.SendMedia("pause");web.Watch(url);}
            else if(account)web.ShowAccount();
            else if(personal)web.ShowLibrary();
            else if(!created)web.Find(term??"");
            if(web.WindowState==WindowState.Minimized)web.WindowState=WindowState.Normal;
            web.Activate();
        }
        void Command(string cmd){
            if(closing)return;
            if(cmd=="stop"){Stop();return;}
            if(cmd=="cycle"&&NativeHost.Test){
                started=true;music.Open("https://www.youtube.com/watch?v=qGRU3sRbaYw",true);
                // Use the same public playback events when the view is minimized.
                var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(600)};
                t.Tick+=(s,e)=>{if(!closing)music.SendMedia("snapshot");};t.Start();return;
            }
            if(cmd=="minimize"){view.WindowState=WindowState.Minimized;return;}
            if(cmd=="library"){Browser(null,null,true);return;}
            if(cmd=="video"||cmd=="queue"){if(hidden){Show();if(cmd=="video"&&music.Playback!=null)return;}Search(null,cmd=="queue");return;}
            if(cmd=="large"||cmd=="small"){large=cmd=="large";Place(true);return;}
            if(cmd.StartsWith("play-id:",StringComparison.Ordinal)&&YouTubeLink.ValidVideoId(cmd.Substring(8))){
                started=true;Show();music.Open("https://www.youtube.com/watch?v="+cmd.Substring(8),true);return;
            }
            if(cmd=="toggle"&&music.Playback==null&&music.CurrentTrack==null){Search(null,false);return;}
            if(cmd=="like"){music.SaveCurrentFavorite();return;}
            if(cmd=="repeat"){music.ToggleRepeat();return;}
            if(cmd=="shuffle"){music.ToggleShuffle();return;}
            if(cmd=="restart"){music.SendMedia("seek:0");music.SendMedia("play");return;}
            if(cmd=="louder"||cmd=="quieter"){
                if(music.Playback!=null)music.SetVolume(Math.Max(0,Math.Min(100,music.Playback.Volume+(cmd=="louder"?5:-5))));return;
            }
            if(cmd=="mute"){music.SendMedia("mute");return;}
            if(cmd.StartsWith("seek:",StringComparison.Ordinal)){
                int seconds;
                if(int.TryParse(cmd.Substring(5),out seconds)&&seconds>=0&&seconds<10000000)music.SendMedia(cmd);
                return;
            }
            if(cmd=="toggle"||cmd=="play")started=true;
            if(cmd=="toggle"||cmd=="play"||cmd=="pause"||cmd=="next"||cmd=="previous"||cmd.StartsWith("volume:",StringComparison.Ordinal))music.SendMedia(cmd);
        }
    }
}
