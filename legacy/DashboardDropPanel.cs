using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SecondScreen
{
    internal sealed partial class DynamicIsland
    {
        private DropPanel dropPanel;
        private Button dropTool;
        private double dropHeightFloor;
        private bool dragHere;
        private DispatcherTimer dragCleanup;
        private bool DropActive { get { return dropPanel!=null && dropPanel.Active; } }
        // The launch button is at the bottom of Tools. Shrinking past it would
        // synthesize MouseLeave even though the pointer hasn't moved.
        private void OpenDropFromTools()
        {
            dropHeightFloor=ActualHeight;
            ShowDrop();
        }
        private void ReleaseDropHeight(double pointerY)
        {
            if(!opened || page!=IslandPage.Drop || dropHeightFloor==0) return;
            double natural=ExpandedHeight(detail.DesiredSize.Height);
            if(natural>=dropHeightFloor || pointerY>natural-22) return;
            dropHeightFloor=0;
            Fit();
        }
        private void ShowDrop()
        {
            if(!AllowDrop || disposed) return;
            closeTimer.Stop(); suppressHover=false;
            if(!opened) Expand();
            if(page!=IslandPage.Drop) SelectPage(IslandPage.Drop);
            Fit();
        }
        private void InitializeDrop()
        {
            dropPanel=new DropPanel(Fit,ShowDrop,text=>Publish("notch-drop","Notch Drop",text,2)) { Visibility=Visibility.Collapsed };
            dropTool=Ui.Button("",OpenDropFromTools,Ui.Blue,"Gửi và nhận tệp trong mạng LAN",false,true);
            dropPanel.PreviewMouseDown+=(sender,args)=>dropHeightFloor=ActualHeight;
            MouseMove+=(sender,args)=>{
                if(dropHeightFloor>0) ReleaseDropHeight(args.GetPosition(this).Y);
            };
            dropTool.Content=Ui.Row(Ui.Horizontal(Ui.Icon(DropPanel.Symbol,Ui.Green,19),Ui.Space(10),Ui.Text("Notch Drop",13,Ui.Ink,true)),
                Ui.Horizontal(Ui.Text("Gửi và nhận tệp",11,Ui.Muted),Ui.Space(9),Ui.Icon("M9,5 L16,12 L9,19",Ui.Muted,14)));
            dropTool.Margin=new Thickness(0,9,0,0); dropTool.Height=45;
            System.Windows.Automation.AutomationProperties.SetName(dropTool,"Notch Drop · Gửi và nhận tệp");
            notchTools.Children.Add(dropTool);
            AllowDrop=true;
            dragCleanup=CreateTimer(180,()=>{
                if(System.Windows.Forms.Control.MouseButtons==System.Windows.Forms.MouseButtons.None)
                { EndDrag(); if(!IsMouseOver) closeTimer.Start(); }
            });
            PreviewDragEnter+=DragFiles; PreviewDragOver+=DragFiles;
            PreviewDragLeave+=(o,e)=>{
                if(!dragHere) return;
                Point pos=e.GetPosition(this);
                if(pos.X>=0 && pos.Y>=0 && pos.X<=ActualWidth && pos.Y<=ActualHeight) return;
                EndDrag(); closeTimer.Start();
            };
            PreviewDrop+=(o,e)=>{
                if(!AllowDrop || !e.Data.GetDataPresent(DataFormats.FileDrop,false)) return;
                e.Handled=true; e.Effects=DragDropEffects.None; EndDrag();
                if(DropActive || (e.AllowedEffects&DragDropEffects.Copy)==0) return;
                try
                {
                    string[] paths=e.Data.GetData(DataFormats.FileDrop,false) as string[];
                    ShowDrop();
                    if(dropPanel.Choose(paths)) e.Effects=DragDropEffects.Copy;
                }
                catch(Exception) { Publish("notch-drop","Notch Drop","Không đọc được tệp đã thả.",2); }
            };
        }
        private void DragFiles(object sender,DragEventArgs e)
        {
            if(!AllowDrop || !e.Data.GetDataPresent(DataFormats.FileDrop,false)) return;
            e.Handled=true; e.Effects=DropActive?DragDropEffects.None:e.AllowedEffects&DragDropEffects.Copy;
            if(dragHere || DropActive || e.Effects==DragDropEffects.None) return;
            dragHere=true; dragCleanup.Start(); ShowDrop(); BorderBrush=Ui.Green; dropPanel.Hover(true);
        }
        private void EndDrag()
        {
            if(!dragHere) return;
            dragHere=false; dragCleanup.Stop(); dropPanel.Hover(false); ApplyTheme();
        }
    }

    internal sealed class DropPanel : StackPanel
    {
        internal const string Symbol="M3,9 L8,4 L13,9 M8,4 V18 M11,15 L16,20 L21,15 M16,20 V6";
        private readonly Action fit,show;
        private readonly Action<string> notify;
        private readonly StackPanel content=Ui.Vertical(), devices=Ui.Vertical(), question=Ui.Vertical();
        private readonly TextBlock status=Ui.Wrap("",11,Ui.Muted), summary=Ui.Text("",12,Ui.Ink,true), hint=Ui.Text("",11,Ui.Muted);
        private readonly Button pick, stop;
        private readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(300) };
        private FileInfo[] files=new FileInfo[0];
        private DropSession session;
        private TaskCompletionSource<bool> decision;
        private bool picking,loading,checking,hover;
        private int generation,ticks;
        private readonly List<LocalPeer> peers=new List<LocalPeer>();
        private LocalPeer selected;
        private TextBox address;
        private PasswordBox pin;
        private string previous="";
        internal bool HasFiles { get { return files.Length!=0; } }
        internal bool Active { get { return loading || session!=null; } }
        internal bool Interacting { get { return picking || decision!=null || IsKeyboardFocusWithin && (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is PasswordBox); } }
        internal string Compact { get; private set; }
        static DropPanel()
        {
            AppDomain.CurrentDomain.AssemblyResolve+=(sender,args)=>{
                if(new AssemblyName(args.Name).Name!="QRCoder") return null;
                using(var stream=typeof(DropPanel).Assembly.GetManifestResourceStream("NotchQr"))
                using(var memory=new MemoryStream()) { stream.CopyTo(memory); return Assembly.Load(memory.ToArray()); }
            };
        }
        internal DropPanel(Action resize,Action open,Action<string> alert)
        {
            fit=resize; show=open; notify=alert;
            Resources[typeof(ScrollBar)]=SettingsWindow.CreateScrollStyle();
            pick=Small("Chọn tệp",Pick,Ui.Blue); stop=Small("Dừng",Reset,Ui.Red);
            var box=Ui.Row(Ui.Vertical(summary,Ui.Space(0,3),hint),Ui.Horizontal(pick,Ui.Space(6),stop));
            Children.Add(Ui.Well(box,new Thickness(12,10,10,10)));
            Children.Add(Ui.Space(0,10)); Children.Add(question); Children.Add(content);
            status.Margin=new Thickness(3,9,3,3); Children.Add(status);
            timer.Tick+=(s,e)=>Tick();
            Menu();
        }
        private static Button Small(string label,Action click,Brush color)
        {
            var button=Ui.Button(label,click,color); button.FontSize=11.5; button.MinHeight=31; return button;
        }
        private void Status(string text,Brush color=null)
        {
            status.Text=text; status.Foreground=color??Ui.Muted; fit();
        }
        private void Header()
        {
            summary.Text=hover?"Thả tệp vào Notch":!HasFiles?"Kéo tệp từ Explorer vào đây":files.Length==1?files[0].Name:files.Length+" tệp đã chọn";
            summary.ToolTip=HasFiles?string.Join("\n",files.Select(f=>f.Name)):null;
            summary.Foreground=hover?Ui.Green:Ui.Ink;
            hint.Text=HasFiles?DropSession.Size(files.Sum(f=>f.Length))+"  ·  Chỉ chia sẻ tệp đã chọn":"Không chọn tệp để mở chế độ nhận";
            pick.Visibility=Active?Visibility.Collapsed:Visibility.Visible;
            stop.Visibility=Active||HasFiles?Visibility.Visible:Visibility.Collapsed;
            stop.Content=Active?"Dừng":"Bỏ chọn";
        }
        internal void Hover(bool active) { hover=active; Header(); }
        private void Menu()
        {
            Header(); content.Children.Clear(); content.Visibility=Visibility.Visible; content.IsEnabled=true;
            question.Children.Clear(); peers.Clear(); devices.Children.Clear(); selected=null;
            var row=Ui.Columns(-1,8,-1,8,-1);
            Ui.Put(row,Method("LocalSend","Ứng dụng · HTTPS",Symbol,Ui.Green,()=>Begin(true,false)));
            Ui.Put(row,Method("Web Drop","Trình duyệt · Hai chiều",Ui.MonitorIcon,Ui.Blue,()=>Begin(false,false)),2);
            var qr=Method("QR Drop","Quét để tải","M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H17 V17 H21 V21 M14,20 H16 M21,13 V14",Ui.Purple,()=>Begin(false,true));
            qr.IsEnabled=HasFiles; qr.Opacity=HasFiles?1:.52; Ui.Put(row,qr,4);
            content.Children.Add(row);
            status.Text="Cùng mạng LAN  ·  Web và QR chỉ dùng trên mạng tin cậy."; status.Foreground=Ui.Muted;
        }
        private static Button Method(string name,string sub,string icon,Brush color,Action click)
        {
            var b=Ui.Button("",click,color); b.Padding=new Thickness(3,12,3,12);
            var items=Ui.Vertical(Ui.Icon(icon,color,21),Ui.Space(0,7),Ui.Text(name,12,Ui.Ink,true),Ui.Space(0,3),Ui.Text(sub,10.5,Ui.Muted));
            foreach(FrameworkElement element in items.Children) element.HorizontalAlignment=HorizontalAlignment.Center;
            b.Content=items; System.Windows.Automation.AutomationProperties.SetName(b,name); return b;
        }
        private void Pick()
        {
            picking=true;
            try
            {
                var picker=new Microsoft.Win32.OpenFileDialog { Multiselect=true,Title="Chọn tệp cho Notch Drop",CheckFileExists=true };
                if(picker.ShowDialog(Window.GetWindow(this))==true) Choose(picker.FileNames);
            }
            catch(Exception) { Status("Không mở được cửa sổ chọn tệp.",Ui.Yellow); }
            finally { picking=false; show(); }
        }
        internal bool Choose(string[] paths)
        {
            if(Active) return false;
            try
            {
                if(paths==null || paths.Length==0 || paths.Length>100) throw new IOException();
                var batch=paths.Distinct(StringComparer.OrdinalIgnoreCase).Select(p=>new FileInfo(p)).ToArray();
                if(batch.Any(f=>f.FullName.StartsWith(@"\\") || !f.Exists || (f.Attributes&FileAttributes.ReparsePoint)!=0)) throw new IOException();
                files=batch; Menu(); fit(); return true;
            }
            catch(Exception) { files=new FileInfo[0]; Menu(); Status("Chọn 1–100 tệp trên máy. Hãy nén thư mục thành ZIP trước.",Ui.Yellow); return false; }
        }
        internal void Reset() { End("",true); }
        private void End(string message,bool clear)
        {
            generation++; timer.Stop(); NetworkChange.NetworkAddressChanged-=Changed;
            if(decision!=null) decision.TrySetResult(false);
            decision=null; loading=false; checking=false;
            var old=session; session=null;
            if(old!=null) old.Dispose();
            if(clear) files=new FileInfo[0];
            Compact=previous=""; Menu();
            if(message!="") { Status(message,clear?Ui.Green:Ui.Yellow); notify(message); }
            fit();
        }
        private void Changed(object sender,EventArgs args)
        {
            var which=session; Dispatcher.BeginInvoke(new Action(()=>{ if(which!=null && which==session) End("Mạng đã đổi. Phiên chia sẻ đã đóng.",false); }));
        }
        private async void Begin(bool local,bool qr)
        {
            if(Active || qr&&!HasFiles) return;
            int id=++generation; loading=true; Compact="Kết nối"; Header(); content.Children.Clear();
            Status("Đang kiểm tra kết nối LAN…");
            try
            {
                var network=await Task.Run(()=>DropNetwork.Current());
                if(id!=generation) return;
                if(network==null) { End("Chưa tìm thấy kết nối LAN IPv4. Kiểm tra Wi-Fi hoặc Ethernet.",false); return; }
                if(!network.CanWeb && !local)
                {
                    End("",false);
                    var settings=Small("Xem cài đặt mạng",()=>{
                        try { Process.Start(new ProcessStartInfo("ms-settings:network-status"){UseShellExecute=true}); }
                        catch(Exception) { Status("Vào Cài đặt Windows → Mạng và Internet.",Ui.Yellow); }
                    },Ui.Blue);
                    settings.Margin=new Thickness(0,9,0,0);
                    content.Children.Add(settings);
                    Status(network.Label+" · Web và QR dùng HTTP chưa mã hóa nên đã bị chặn. Dùng LocalSend hoặc kiểm tra loại mạng nếu đây là mạng nhà.",Ui.Yellow); return;
                }
                if(!network.CanWeb)
                {
                    Status(network.Label+" · Thiết bị lạ có thể thấy tên Notch. Kiểm tra IP người nhận trước khi gửi qua HTTPS.",Ui.Yellow);
                    content.Children.Add(Small("Tiếp tục với LocalSend",()=>{ content.Children.Clear(); Start(network,true,false,id); },Ui.Green));
                    fit(); return;
                }
                Start(network,local,qr,id);
            }
            catch(Exception) { if(id==generation) End("Không đọc được thông tin mạng.",false); }
        }
        private async void Start(DropNetwork network,bool local,bool qr,int id)
        {
            if(id!=generation) return;
            var target=new DropSession(network,files,local,qr);
            session=target;
            Action<Action> dispatch=a=>Dispatcher.BeginInvoke(new Action(()=>{ if(session==target) a(); }));
            target.Notice=text=>dispatch(()=>{ Status(text,Ui.Green); notify(text); });
            target.Completed=text=>dispatch(()=>End(text,text.StartsWith("Đã ")));
            target.Found=peer=>dispatch(()=>AddPeer(peer));
            target.Approve=text=>Confirm(target,text);
            NetworkChange.NetworkAddressChanged+=Changed;
            Status("Đang mở phiên chia sẻ…");
            try
            {
                await Task.Run(()=>{
                    if(!network.Same(DropNetwork.Current())) throw new IOException();
                    target.Start();
                });
                if(session!=target) return;
                loading=false; ticks=0;
                if(local) ShowLocal(); else ShowWeb();
                timer.Start(); Tick(); fit();
            }
            catch(Exception ex)
            {
                if(session==target) End("Không mở được phiên. Kiểm tra mạng và tường lửa ("+ex.GetType().Name+").",false);
            }
        }
        private bool Confirm(DropSession target,string text)
        {
            var answer=new TaskCompletionSource<bool>();
            Dispatcher.BeginInvoke(new Action(()=>{
                if(session!=target || decision!=null) { answer.TrySetResult(false); return; }
                decision=answer; content.Visibility=Visibility.Collapsed;
                var message=new ScrollViewer { MaxHeight=112,Content=Ui.Wrap(text,12,Ui.Ink),VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
                question.Children.Add(Ui.Well(Ui.Vertical(message,Ui.Space(0,9),
                    Ui.Horizontal(Small("Từ chối",()=>answer.TrySetResult(false),Ui.Red),Ui.Space(8),Small("Cho phép",()=>answer.TrySetResult(true),Ui.Green))),new Thickness(12)));
                show(); notify("Có yêu cầu từ thiết bị khác"); fit();
            }));
            if(!answer.Task.Wait(45000)) answer.TrySetResult(false);
            Dispatcher.BeginInvoke(new Action(()=>{
                if(decision!=answer) return;
                decision=null; question.Children.Clear(); content.Visibility=Visibility.Visible; fit();
            }));
            return answer.Task.Result && !target.Stop.IsCancellationRequested;
        }
        private void ShowWeb()
        {
            var target=session;
            var row=Ui.Columns(160,14,-1);
            var img=new Image { Source=Code(target.QrLink), Width=156, Height=156, Stretch=Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.NearestNeighbor);
            Ui.Put(row,img);
            var box=Ui.Vertical(Ui.Text(target.QrOnly?"QR Drop":"Web Drop",14,Ui.Ink,true),Ui.Space(0,5));
            if(target.QrOnly) box.Children.Add(Ui.Wrap("Quét mã bằng camera rồi xác nhận yêu cầu trên Notch. Mỗi tệp tải một lần.",12,Ui.Muted));
            else
            {
                box.Children.Add(Ui.Text(target.Link,12,Ui.Blue,true));
                box.Children.Add(Ui.Text("Mã kết nối   "+target.Pin,15,Ui.Ink,true));
                box.Children.Add(Ui.Space(0,9));
                box.Children.Add(Small("Sao chép địa chỉ",()=>{ try { Clipboard.SetText(target.Link); Status("Đã sao chép địa chỉ. Gửi mã riêng cho người nhận."); } catch(Exception) { Status("Clipboard đang bận."); } },Ui.Blue));
            }
            box.Children.Add(Ui.Space(0,6)); box.Children.Add(Ui.Text("HTTP · Không mã hóa",11,Ui.Yellow));
            box.VerticalAlignment=VerticalAlignment.Center; Ui.Put(row,box,2); content.Children.Add(row);
            Status("Chờ một thiết bị kết nối. Chỉ chấp nhận IP anh nhận ra.");
        }
        private static BitmapImage Code(string url)
        {
            using(var generator=new QRCoder.QRCodeGenerator())
            using(var data=generator.CreateQrCode(url,QRCoder.QRCodeGenerator.ECCLevel.M))
            using(var png=new QRCoder.PngByteQRCode(data))
            using(var mem=new MemoryStream(png.GetGraphic(8)))
            {
                var image=new BitmapImage(); image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad; image.StreamSource=mem; image.EndInit(); image.Freeze(); return image;
            }
        }
        private void ShowLocal()
        {
            selected=null; content.Children.Clear();
            if(HasFiles)
            {
                content.Children.Add(Ui.Row(Ui.Text("Thiết bị ở gần  ·  HTTPS",12,Ui.Ink,true),Small("Tìm lại",()=>{ peers.Clear(); devices.Children.Clear(); session.Announce(); },Ui.Blue)));
                var oldParent=devices.Parent as ScrollViewer;
                if(oldParent!=null) oldParent.Content=null;
                content.Children.Add(new ScrollViewer { Content=devices,MaxHeight=138,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
                address=new TextBox { Background=Ui.Inset,Foreground=Ui.Ink,CaretBrush=Ui.Ink,BorderThickness=new Thickness(0),FontSize=12,FontFamily=Ui.AppFont,MaxLength=21,VerticalContentAlignment=VerticalAlignment.Center };
                address.KeyDown+=(s,e)=>{ if(e.Key==Key.Enter) Lookup(); };
                var row=Ui.Columns(76,-1,8,86);
                Ui.Put(row,Ui.Text("IP máy nhận",11,Ui.Muted)); Ui.Put(row,Ui.Well(address,new Thickness(9,5,9,5)),1);
                Ui.Put(row,Small("Kết nối",Lookup,Ui.Blue),3); row.Margin=new Thickness(0,9,0,0); content.Children.Add(row);
                Status("Mở LocalSend trên máy nhận, bật HTTPS và chọn thiết bị. Có thể nhập IP nếu không tìm thấy.");
            }
            else
            {
                content.Children.Add(Ui.Well(Ui.Vertical(Ui.Text(session.Alias,16,Ui.Green,true),Ui.Space(0,4),
                    Ui.Wrap("Chọn tên này trên LocalSend của máy gửi. Xác nhận tệp tại đây để lưu vào Downloads → Notch Drop.",12,Ui.Muted)),new Thickness(12)));
                Status("Đang chờ nhận qua HTTPS  ·  "+session.Host);
            }
            fit();
        }
        private async void Lookup()
        {
            var target=session; string ip=address.Text;
            if(target==null || target.Busy || selected!=null) return;
            Status("Đang kiểm tra LocalSend…");
            try { var peer=await Task.Run(()=>target.ByAddress(ip)); if(session==target && selected==null) SelectPeer(peer); }
            catch(Exception) { if(session==target) Status("Không kết nối được. Kiểm tra IP, cổng và HTTPS của LocalSend.",Ui.Yellow); }
        }
        private void AddPeer(LocalPeer peer)
        {
            if(!HasFiles || peers.Count>=32 || peers.Any(p=>p.Endpoint==peer.Endpoint)) return;
            peers.Add(peer);
            var b=Small("",()=>SelectPeer(peer),Ui.Blue);
            b.Content=Ui.Text(peer.Name+"   ·   "+peer.Address,12,Ui.Ink,true);
            b.Margin=new Thickness(0,5,0,0); devices.Children.Add(b); fit();
        }
        private void SelectPeer(LocalPeer peer)
        {
            selected=peer; content.Children.Clear();
            pin=new PasswordBox { MaxLength=12,FontSize=13,Background=Ui.Inset,Foreground=Ui.Ink,CaretBrush=Ui.Ink,BorderThickness=new Thickness(0),Padding=new Thickness(10,6,10,6) };
            pin.KeyDown+=(s,e)=>{ if(e.Key==Key.Enter) Send(); };
            var line=Ui.Columns(-1,105,8,75,8,75);
            Ui.Put(line,Ui.Text("PIN nếu máy nhận yêu cầu",11,Ui.Muted)); Ui.Put(line,pin,1);
            Ui.Put(line,Small("Trở lại",ShowLocal,Ui.Muted),3); Ui.Put(line,Small("Gửi",Send,Ui.Green),5);
            content.Children.Add(Ui.Vertical(Ui.Text(peer.Name+"  ·  "+peer.Endpoint,13,Ui.Ink,true),Ui.Space(0,4),
                Ui.Text("HTTPS  ·  Dấu vân tay "+peer.Fingerprint.Substring(0,16),11,Ui.Green),Ui.Space(0,10),line));
            Status("Kiểm tra đúng tên và IP ở máy nhận trước khi gửi.",Ui.Yellow);
        }
        private async void Send()
        {
            var target=session; var peer=selected; var value=pin.Password;
            if(target==null || target.Busy || !content.IsEnabled) return;
            content.IsEnabled=false; Status("Đợi người nhận đồng ý…");
            try
            {
                string result=await Task.Run(()=>target.Send(peer,value));
                if(session==target) End(result,true);
            }
            catch(Exception ex)
            {
                if(session!=target) return;
                var web=ex as WebException; var resp=web==null?null:web.Response as HttpWebResponse;
                int code=resp==null?0:(int)resp.StatusCode; if(resp!=null) resp.Dispose();
                Status(code==401?"Nhập PIN trên máy nhận rồi bấm Gửi.":code==403?"Người nhận đã từ chối.":code==409?"Máy nhận đang bận.":"Gửi thất bại. Kiểm tra máy nhận và kết nối HTTPS.",Ui.Yellow);
            }
            finally { content.IsEnabled=true; }
        }
        private async void Tick()
        {
            var target=session; if(target==null) return;
            if(target.Remaining<=0) { End("Đã hết 5 phút. Phiên chia sẻ đã đóng.",false); return; }
            string progress=target.Progress;
            string clock=TimeSpan.FromSeconds(target.Remaining).ToString(@"m\:ss");
            string caption=progress!=""?progress:target.Paired!=""?"Đã nối "+target.Paired+"  ·  "+clock:target.Network.Label+"  ·  "+clock;
            Compact=decision!=null?"Xác nhận":progress!=""?progress.Split('·')[0].Trim()+" "+(progress.Contains("%")?progress.Split('·')[1].Trim():""):clock;
            if(caption!=previous) { previous=hint.Text=caption; fit(); }
            if(++ticks%9!=0 || checking) return;
            checking=true;
            try
            {
                var current=await Task.Run(()=>DropNetwork.Current());
                if(target==session && !target.Network.Same(current)) End("Mạng đã đổi. Phiên chia sẻ đã đóng.",false);
            }
            catch(Exception) { if(target==session) End("Không xác minh được mạng. Đã đóng phiên.",false); }
            finally { checking=false; }
        }
    }
}
