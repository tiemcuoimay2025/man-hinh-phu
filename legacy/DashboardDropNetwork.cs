using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SecondScreen
{
    internal sealed class DropNetwork
    {
        [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface Connection
        {
            void GetNetwork(); void Internet(); void Connected(); void Connectivity();
            Guid GetConnectionId(); Guid GetAdapterId();
        }
        internal IPAddress Address, Mask;
        internal string Adapter, Identity;
        internal int Category = -1;
        internal bool CanWeb { get { return Category == 1 || Category == 2; } }
        internal string Label { get { return (Category == 1 ? "Mạng riêng" : Category == 2 ? "Doanh nghiệp" :
            Category == 0 ? "Mạng công cộng" : "Chưa rõ loại mạng") + "  ·  " + Address; } }
        internal bool Contains(IPAddress peer)
        {
            if (peer.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] local = Address.GetAddressBytes(), remote = peer.GetAddressBytes(), mask = Mask.GetAddressBytes();
            if (remote[0] == 0 || remote[0] >= 224 || (remote[0] == 127 && local[0] != 127)) return false;
            for (int i=0; i<4; i++) if ((local[i] & mask[i]) != (remote[i] & mask[i])) return false;
            return true;
        }
        internal static DropNetwork Current()
        {
            var networks = new List<DropNetwork>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up &&
                (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                 n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet)).OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0))
            {
                foreach (var ip in nic.GetIPProperties().UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork))
                {
                    byte[] b = ip.Address.GetAddressBytes();
                    if (!(b[0]==10 || b[0]==192 && b[1]==168 || b[0]==172 && b[1]>=16 && b[1]<=31) || ip.IPv4Mask == null) continue;
                    networks.Add(new DropNetwork { Address=ip.Address, Mask=ip.IPv4Mask, Adapter=nic.Id });
                }
            }
            try
            {
                dynamic manager=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")));
                foreach (dynamic network in manager.GetNetworks(1))
                foreach (object raw in network.GetNetworkConnections())
                {
                    var conn = (Connection)raw;
                    Guid adapter = conn.GetAdapterId();
                    foreach (var item in networks.Where(n => new Guid(n.Adapter)==adapter))
                    {
                        item.Identity = conn.GetConnectionId().ToString();
                        item.Category = (int)network.GetCategory();
                    }
                }
            }
            catch (Exception) { foreach (var n in networks) n.Category = -1; }
            return networks.FirstOrDefault(n => n.Identity != null) ?? networks.FirstOrDefault();
        }
        internal bool Same(DropNetwork other)
        {
            return other != null && Address.Equals(other.Address) && Mask.Equals(other.Mask) && Adapter==other.Adapter &&
                Identity==other.Identity && Category==other.Category;
        }
    }

    // One bounded HTTP request per socket. Never serve a directory or interpret a URL as a file path.
    internal sealed class DropRequest
    {
        internal readonly Stream Stream;
        internal readonly IPAddress Peer;
        internal readonly string Method, Path, Query;
        internal readonly long Length;
        internal readonly Dictionary<string,string> Headers = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal string Header(string key) { string value; return Headers.TryGetValue(key,out value) ? value : ""; }
        internal DropRequest(Stream stream, IPAddress peer)
        {
            Stream=stream; Peer=peer;
            var bytes=new byte[16384]; int n=0;
            while (true)
            {
                int c=stream.ReadByte();
                if (c<0 || n==bytes.Length) throw new InvalidDataException();
                bytes[n++]=(byte)c;
                if (n>=4 && bytes[n-4]==13 && bytes[n-3]==10 && bytes[n-2]==13 && c==10) break;
            }
            string[] lines=Encoding.ASCII.GetString(bytes,0,n-4).Split(new[]{"\r\n"},StringSplitOptions.None);
            var first=lines[0].Split(' ');
            if (first.Length!=3 || !first[1].StartsWith("/") || !first[2].StartsWith("HTTP/1.")) throw new InvalidDataException();
            Method=first[0];
            var parts=first[1].Split(new[]{'?'},2);
            Path=parts[0]; Query=parts.Length==2 ? parts[1] : "";
            foreach (string line in lines.Skip(1))
            {
                int pos=line.IndexOf(':');
                if (pos<1) throw new InvalidDataException();
                Headers.Add(line.Substring(0,pos).Trim(),line.Substring(pos+1).Trim());
            }
            if (Headers.ContainsKey("Transfer-Encoding") || (Method=="POST" && !long.TryParse(Header("Content-Length"),out Length)) || Length<0)
                throw new InvalidDataException();
            if (Header("Expect").Equals("100-continue",StringComparison.OrdinalIgnoreCase)) Write("HTTP/1.1 100 Continue\r\n\r\n");
        }
        internal string Body(int max)
        {
            if (Length>max) throw new InvalidDataException();
            var buffer=new byte[(int)Length];
            int pos=0;
            while(pos<buffer.Length) { int n=Stream.Read(buffer,pos,buffer.Length-pos); if(n==0) throw new EndOfStreamException(); pos+=n; }
            return Encoding.UTF8.GetString(buffer);
        }
        private void Write(string value) { byte[] bytes=Encoding.ASCII.GetBytes(value); Stream.Write(bytes,0,bytes.Length); }
        internal void Head(int status,long length,string type,string more="")
        {
            Write("HTTP/1.1 "+status+(status==200?" OK":" Error")+"\r\nConnection: close\r\nCache-Control: no-store\r\n"+
                "X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\n"+
                "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\n"+
                "Content-Type: "+type+"\r\nContent-Length: "+length+"\r\n"+more+"\r\n");
        }
        internal void Reply(int status,string text="",string type="application/json; charset=utf-8",string more="")
        {
            byte[] bytes=Encoding.UTF8.GetBytes(text);
            Head(status,bytes.Length,type,more); Stream.Write(bytes,0,bytes.Length); Stream.Flush();
        }
    }

    internal sealed partial class DropSession : IDisposable
    {
        internal readonly DropNetwork Network;
        internal readonly FileInfo[] Files;
        internal readonly bool Local, QrOnly;
        internal readonly string Pin, Secret=RandomId(), Cookie=RandomId();
        internal readonly CancellationTokenSource Stop = new CancellationTokenSource();
        private readonly object gate=new object();
        private readonly HashSet<TcpClient> clients=new HashSet<TcpClient>();
        private TcpListener listener;
        internal int Port;
        internal string Host { get { return Network.Address+":"+Port; } }
        internal string Link { get { return "http://"+Host+"/"; } }
        internal string QrLink { get { return Link+"#"+Secret; } }
        internal string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads","Notch Drop");
        internal Action<string> Notice = s=>{};
        internal Action<LocalPeer> Found = p=>{};
        internal Func<string,bool> Approve = s=>false;
        internal Action<string> Completed = s=>{};
        internal volatile string Progress="", Paired="";
        internal volatile bool Busy;
        private long last=DateTime.UtcNow.Ticks;
        internal int Remaining { get { return Math.Max(0,300-(int)TimeSpan.FromTicks(DateTime.UtcNow.Ticks-Interlocked.Read(ref last)).TotalSeconds); } }
        private void Touch() { Interlocked.Exchange(ref last,DateTime.UtcNow.Ticks); }
        internal DropSession(DropNetwork network, FileInfo[] files, bool local, bool qr)
        {
            Network=network; Files=files; Local=local; QrOnly=qr;
            byte[] b=new byte[4];
            using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(b);
            Pin=(BitConverter.ToUInt32(b,0)%1000000).ToString("D6");
        }
        internal static string RandomId()
        {
            byte[] b=new byte[18];
            using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(b);
            return Convert.ToBase64String(b).Replace('+','-').Replace('/','_');
        }
        internal static JavaScriptSerializer Json { get { return new JavaScriptSerializer { MaxJsonLength=131072, RecursionLimit=10 }; } }
        internal void Start()
        {
            if (!Local && !Network.CanWeb) throw new InvalidOperationException("Chỉ chia sẻ qua trình duyệt trên mạng riêng hoặc doanh nghiệp.");
            if (Local) MakeCertificate();
            lock(gate)
            {
                Stop.Token.ThrowIfCancellationRequested();
                listener=new TcpListener(Network.Address,Local?53317:8848);
                try { listener.Start(8); }
                catch(SocketException) { listener.Stop(); listener=new TcpListener(Network.Address,0); listener.Start(8); }
                Port=((IPEndPoint)listener.LocalEndpoint).Port;
                Task.Run((Func<Task>)Listen);
                if(Local) Task.Run((Action)Discovery);
            }
        }
        private async Task Listen()
        {
            while(!Stop.IsCancellationRequested)
            {
                TcpClient socket;
                try { socket=await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch(Exception) { if(!Stop.IsCancellationRequested) Completed("Đã ngắt kết nối."); return; }
                lock(gate)
                {
                    if(Stop.IsCancellationRequested || clients.Count>=10 || !Network.Contains(((IPEndPoint)socket.Client.RemoteEndPoint).Address))
                    { socket.Close(); continue; }
                    clients.Add(socket);
                }
                var worker=Task.Run(()=>Serve(socket));
            }
        }
        private void Serve(TcpClient socket)
        {
            try
            {
                socket.ReceiveTimeout=socket.SendTimeout=15000;
                IPAddress peer=((IPEndPoint)socket.Client.RemoteEndPoint).Address;
                using(Stream stream=Local ? AcceptTls(socket) : (Stream)socket.GetStream())
                using(var input=new BufferedStream(stream,32768))
                {
                    var request=new DropRequest(input,peer);
                    if (Remaining==0 || Stop.IsCancellationRequested) { request.Reply(410); return; }
                    if(Local) LocalRequest(request); else WebRequest(request);
                }
            }
            catch(Exception ex) { System.Diagnostics.Debug.WriteLine("Drop: "+ex.GetType().Name); }
            finally { lock(gate) clients.Remove(socket); socket.Close(); }
        }
        internal static string Size(long bytes)
        {
            double amount=bytes; int i=0;
            while(amount>=1024 && i<4) { amount/=1024; i++; }
            return amount.ToString("0.#")+" "+new[]{"B","KB","MB","GB","TB"}[i];
        }
        internal static bool SafeName(string name)
        {
            if(string.IsNullOrWhiteSpace(name) || name.Length>180 || name!=name.Trim() || name.EndsWith(".") ||
                name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || name.Any(c=>char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)) return false;
            return !System.Text.RegularExpressions.Regex.IsMatch(name.Split('.')[0].Trim(),@"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        internal void Copy(Stream source,Stream dest,long length,string title)
        {
            var buffer=new byte[65536]; long total=0;
            var watch=System.Diagnostics.Stopwatch.StartNew(); long next=0;
            while(total<length)
            {
                Stop.Token.ThrowIfCancellationRequested();
                int n=source.Read(buffer,0,(int)Math.Min(length-total,buffer.Length));
                if(n==0) throw new EndOfStreamException();
                dest.Write(buffer,0,n); total+=n;
                if(watch.ElapsedMilliseconds>=next || total==length)
                {
                    Touch(); next=watch.ElapsedMilliseconds+180;
                    Progress=title+"  ·  "+(int)(100.0*total/length)+"%  ·  "+Size((long)(total*1000.0/Math.Max(1,watch.ElapsedMilliseconds)))+"/s";
                }
            }
            dest.Flush(); Touch();
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name,uint access,uint share,
            IntPtr attributes,uint disposition,uint flags,IntPtr template);
        private static void MarkDownloaded(string path)
        {
            // .NET Framework rejects NTFS alternate stream names in File.WriteAllText.
            using(var handle=CreateFile(path+":Zone.Identifier",0x40000000,0,IntPtr.Zero,2,0,IntPtr.Zero))
            {
                if(handle.IsInvalid) throw new IOException("Không thể đánh dấu nguồn tệp.");
                using(var output=new FileStream(handle,FileAccess.Write))
                {
                    byte[] marker=Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n");
                    output.Write(marker,0,marker.Length);
                }
            }
        }
        private void Receive(DropRequest r,string name)
        {
            if(!SafeName(name) || r.Length>16L*1024*1024*1024) { r.Reply(400); return; }
            Directory.CreateDirectory(Folder);
            if((File.GetAttributes(Folder)&FileAttributes.ReparsePoint)!=0 || new DriveInfo(Path.GetPathRoot(Folder)).AvailableFreeSpace < r.Length+33554432) { r.Reply(507); return; }
            string temp=Path.Combine(Folder,RandomId()+".part");
            try
            {
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536))
                    Copy(r.Stream,file,r.Length,"Nhận");
                Stop.Token.ThrowIfCancellationRequested();
                // Preserve Windows' warning for files originating on another device.
                MarkDownloaded(temp);
                string path=Path.Combine(Folder,name);
                for(int i=1;File.Exists(path)||Directory.Exists(path);i++)
                    path=Path.Combine(Folder,Path.GetFileNameWithoutExtension(name)+" ("+i+")"+Path.GetExtension(name));
                File.Move(temp,path);
                r.Reply(200,"{}"); Notice("Đã nhận "+Path.GetFileName(path));
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
        public void Dispose()
        {
            lock(gate)
            {
                if(Stop.IsCancellationRequested) return;
                Stop.Cancel();
                if(listener!=null) listener.Stop();
                foreach(var client in clients) client.Close();
                if(udp!=null) udp.Close();
                if(cert!=null) cert.Dispose();
            }
        }
    }
}
