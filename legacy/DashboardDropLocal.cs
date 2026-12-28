using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Web;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace SecondScreen
{
    internal sealed class LocalPeer
    {
        internal string Name, Fingerprint;
        internal IPAddress Address;
        internal int Port;
        internal string Endpoint { get { return Address+":"+Port; } }
    }

    // LocalSend v2.2. No subnet scan. Only the selected peer receives file metadata.
    internal sealed partial class DropSession
    {
        private const string Api="/api/localsend/v2/";
        private UdpClient udp;
        private X509Certificate2 cert;
        private string fingerprint;
        internal string Alias { get { return "Notch "+Secret.Substring(0,4).ToUpperInvariant(); } }
        private static string Hash(X509Certificate value)
        {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(value.GetRawCertData())).Replace("-","");
        }
        private void MakeCertificate()
        {
            using(var key=RSA.Create(2048))
            {
                var req=new CertificateRequest("CN=Notch Drop",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                using(var temp=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1),DateTimeOffset.UtcNow.AddDays(1)))
                {
                    var instance=new X509Certificate2(temp.Export(X509ContentType.Pfx));
                    lock(gate)
                    {
                        if(Stop.IsCancellationRequested) { instance.Dispose(); throw new OperationCanceledException(); }
                        cert=instance; fingerprint=Hash(cert);
                    }
                }
            }
        }
        private Stream AcceptTls(TcpClient socket)
        {
            var stream=new SslStream(socket.GetStream(),false);
            stream.AuthenticateAsServer(cert,false,SslProtocols.Tls12,false);
            return stream;
        }
        private object Info(bool announce)
        {
            return new { alias=Alias,version="2.1",deviceModel="Windows",deviceType="desktop",fingerprint=fingerprint,
                port=Port,protocol="https",download=false,announce=announce };
        }
        private static string Field(Map map,string key)
        {
            object v; return map!=null && map.TryGetValue(key,out v) && v!=null ? v.ToString() : "";
        }
        private void AddPeer(IPAddress ip,Map map)
        {
            int port;
            string name=Field(map,"alias"), hash=Field(map,"fingerprint").Replace(":","").ToUpperInvariant();
            if(ip.Equals(Network.Address) || !Network.Contains(ip) || hash==fingerprint || hash.Length!=64 || !hash.All(Uri.IsHexDigit) ||
                !Field(map,"version").StartsWith("2.") || Field(map,"protocol")!="https" || name.Length==0 || name.Length>70 ||
                name.Any(c=>char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format) ||
                !int.TryParse(Field(map,"port"),out port) || port<1 || port>65535) return;
            Found(new LocalPeer { Name=name,Address=ip,Port=port,Fingerprint=hash });
        }
        private static readonly IPAddress Group=IPAddress.Parse("224.0.0.167");
        internal void Announce()
        {
            try
            {
                byte[] msg=Encoding.UTF8.GetBytes(Json.Serialize(Info(true)));
                if(udp!=null) udp.Send(msg,msg.Length,new IPEndPoint(Group,53317));
            }
            catch(Exception) { if(!Stop.IsCancellationRequested) Notice("Không phát được tín hiệu tìm máy."); }
        }
        private void Discovery()
        {
            try
            {
                lock(gate)
                {
                    if(Stop.IsCancellationRequested) return;
                    udp=new UdpClient(AddressFamily.InterNetwork);
                    udp.ExclusiveAddressUse=false;
                    udp.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
                    udp.Client.Bind(new IPEndPoint(IPAddress.Any,53317));
                    udp.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastInterface,Network.Address.GetAddressBytes());
                    udp.JoinMulticastGroup(Group,Network.Address);
                    udp.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastTimeToLive,1);
                }
                Announce();
                while(!Stop.IsCancellationRequested)
                {
                    var source=new IPEndPoint(IPAddress.Any,0);
                    byte[] bytes=udp.Receive(ref source);
                    if(bytes.Length>4096 || !Network.Contains(source.Address) || Network.Address.Equals(source.Address)) continue;
                    try
                    {
                        var map=Json.Deserialize<Map>(Encoding.UTF8.GetString(bytes));
                        AddPeer(source.Address,map);
                        if(Field(map,"announce")=="True")
                        {
                            byte[] reply=Encoding.UTF8.GetBytes(Json.Serialize(Info(false)));
                            udp.Send(reply,reply.Length,new IPEndPoint(Group,53317));
                        }
                    }
                    catch(Exception) { }
                }
            }
            catch(Exception) { if(!Stop.IsCancellationRequested) Notice("Không tìm tự động được. Thử nhập IP của máy nhận."); }
        }
        internal LocalPeer ByAddress(string input)
        {
            var parts=input.Trim().Split(':'); IPAddress address; int port=53317;
            if(parts.Length>2 || !IPAddress.TryParse(parts[0],out address) || !Network.Contains(address) || address.Equals(Network.Address) ||
               (parts.Length==2 && (!int.TryParse(parts[1],out port) || port<1 || port>65535))) throw new InvalidDataException("Nhập IP cùng mạng LAN và cổng LocalSend.");
            var peer=new LocalPeer { Address=address,Port=port };
            var result=Request(peer,"info",null,null,null);
            string name=Field(result,"alias");
            if(name.Length==0 || name.Length>70 || !Field(result,"version").StartsWith("2.") || name.Any(char.IsControl))
                throw new InvalidDataException("Thiết bị không hỗ trợ LocalSend v2.");
            peer.Name=name; return peer;
        }
        private Map Request(LocalPeer peer,string route,object data,FileInfo file,string label)
        {
            bool info=route=="info", cancel=route.StartsWith("cancel?");
            var req=(HttpWebRequest)System.Net.WebRequest.Create("https://"+peer.Endpoint+Api+route);
            req.Proxy=null; req.AllowAutoRedirect=false; req.KeepAlive=false; req.AllowWriteStreamBuffering=false;
            req.ConnectionGroupName=Secret; req.Timeout=info||cancel?6000:90000; req.ReadWriteTimeout=90000;
            req.ServicePoint.Expect100Continue=false;
            req.Method=info?"GET":"POST";
            req.ClientCertificates.Add(cert);
            // Trust on first contact only for the public info endpoint. Pin every request carrying data.
            req.ServerCertificateValidationCallback=(sender,certificate,chain,errors)=>{
                if(certificate==null) return false;
                string hash=Hash(certificate);
                if(info && peer.Fingerprint==null) peer.Fingerprint=hash;
                return hash==peer.Fingerprint;
            };
            using(cancel?new CancellationTokenRegistration():Stop.Token.Register(req.Abort))
            {
                if(!info)
                {
                    if(file==null)
                    {
                        byte[] body=data==null?new byte[0]:Encoding.UTF8.GetBytes(Json.Serialize(data));
                        req.ContentType="application/json"; req.ContentLength=body.Length;
                        if(body.Length!=0) using(var output=req.GetRequestStream()) output.Write(body,0,body.Length);
                    }
                    else using(var input=file.OpenRead())
                    {
                        if(input.Length!=file.Length || File.GetLastWriteTimeUtc(file.FullName)!=file.LastWriteTimeUtc) throw new InvalidDataException("Tệp đã thay đổi. Hãy chọn lại.");
                        req.ContentType="application/octet-stream"; req.ContentLength=input.Length;
                        using(var output=req.GetRequestStream()) Copy(input,output,input.Length,label);
                    }
                }
                using(var res=(HttpWebResponse)req.GetResponse())
                {
                    if(res.StatusCode==HttpStatusCode.NoContent) return null;
                    if(res.StatusCode!=HttpStatusCode.OK) throw new InvalidDataException("Máy nhận trả lời không hợp lệ.");
                    if(file!=null || cancel) return new Map();
                    using(var input=res.GetResponseStream())
                    using(var memory=new MemoryStream())
                    {
                        byte[] buffer=new byte[4096]; int n;
                        while((n=input.Read(buffer,0,buffer.Length))>0) { if(memory.Length+n>131072) throw new InvalidDataException(); memory.Write(buffer,0,n); }
                        return Json.Deserialize<Map>(Encoding.UTF8.GetString(memory.ToArray()));
                    }
                }
            }
        }
        internal string Send(LocalPeer peer,string pin)
        {
            if(!Network.Contains(peer.Address) || string.IsNullOrEmpty(peer.Fingerprint)) throw new InvalidDataException();
            lock(gate) { if(Busy || incoming!=null) throw new InvalidOperationException("Đang có phiên truyền khác."); Busy=true; }
            string sid="";
            try
            {
                Progress="Đợi máy nhận"; Touch();
                var files=new Map();
                for(int i=0;i<Files.Length;i++)
                {
                    var f=Files[i]; string id=i.ToString();
                    files[id]=new { id=id,fileName=f.Name,size=f.Length,fileType=MimeMapping.GetMimeMapping(f.Name) };
                }
                var result=Request(peer,"prepare-upload"+(pin==""?"":"?pin="+Uri.EscapeDataString(pin)),new { info=Info(false), files=files },null,null);
                if(result==null) return "Máy nhận không yêu cầu truyền tệp.";
                sid=Field(result,"sessionId"); var tokens=result["files"] as Map;
                if(sid.Length==0 || tokens==null || tokens.Count==0) throw new InvalidDataException("Chưa có tệp được chấp nhận.");
                int sent=0;
                for(int i=0;i<Files.Length;i++)
                {
                    string token=Field(tokens,i.ToString());
                    if(token=="") continue;
                    Request(peer,"upload?sessionId="+Uri.EscapeDataString(sid)+"&fileId="+i+"&token="+Uri.EscapeDataString(token),null,Files[i],"Gửi "+(sent+1)+"/"+tokens.Count);
                    sent++;
                }
                sid=""; return "Đã gửi "+sent+"/"+Files.Length+" tệp";
            }
            finally
            {
                if(sid!="") try { Request(peer,"cancel?sessionId="+Uri.EscapeDataString(sid),null,null,null); } catch(Exception) {}
                Progress=""; Busy=false;
            }
        }

        private sealed class Incoming
        {
            internal string Name, Token;
            internal long Length;
            internal bool Started;
        }
        private Dictionary<string,Incoming> incoming;
        private string session, origin;
        private void LocalRequest(DropRequest r)
        {
            if(r.Path==Api+"info" && r.Method=="GET") { r.Reply(200,Json.Serialize(Info(false))); return; }
            if(r.Method!="POST") { r.Reply(404); return; }
            if(r.Path==Api+"register")
            {
                AddPeer(r.Peer,Json.Deserialize<Map>(r.Body(4096)));
                r.Reply(200,Json.Serialize(Info(false))); return;
            }
            if(r.Path==Api+"prepare-upload")
            {
                if(Files.Length!=0) { r.Reply(409); return; }
                var input=Json.Deserialize<Map>(r.Body(131072));
                var files=input["files"] as Map;
                if(files==null || files.Count==0 || files.Count>100) { r.Reply(400); return; }
                var batch=new Dictionary<string,Incoming>(); var tokens=new Map();
                long total=0;
                foreach(var item in files)
                {
                    var meta=item.Value as Map; string name=Field(meta,"fileName"); long size;
                    if(!SafeName(name) || !long.TryParse(Field(meta,"size"),out size) || size<0 || size>16L*1024*1024*1024 || item.Key.Length>128)
                    { r.Reply(400); return; }
                    total+=size;
                    var entry=new Incoming { Name=name,Length=size,Token=RandomId() };
                    batch[item.Key]=entry; tokens[item.Key]=entry.Token;
                }
                lock(gate) { if(incoming!=null || Busy) { r.Reply(409); return; } Busy=true; }
                try
                {
                    string names=string.Join("\n",batch.Values.Select(v=>v.Name));
                    if(!Approve("Nhận "+batch.Count+" tệp từ "+r.Peer+"  ·  "+Size(total)+"?\n"+names)) { r.Reply(403); return; }
                    lock(gate) { incoming=batch; origin=r.Peer.ToString(); session=RandomId(); Touch(); }
                    r.Reply(200,Json.Serialize(new { sessionId=session, files=tokens }));
                }
                finally { Busy=false; }
                return;
            }
            var query=HttpUtility.ParseQueryString(r.Query);
            string id=query["fileId"]; Incoming file;
            lock(gate)
            {
                if(incoming==null || r.Peer.ToString()!=origin || query["sessionId"]!=session) { r.Reply(403); return; }
                if(r.Path==Api+"cancel") { incoming=null; r.Reply(200); Completed("Máy gửi đã hủy."); return; }
                if(r.Path!=Api+"upload" || id==null || !incoming.TryGetValue(id,out file) || file.Started ||
                    query["token"]!=file.Token || r.Length!=file.Length) { r.Reply(403); return; }
                file.Started=true;
            }
            try
            {
                Receive(r,file.Name);
                lock(gate)
                {
                    if(incoming==null) return;
                    incoming.Remove(id);
                    if(incoming.Count==0) Completed("Đã nhận xong qua LocalSend");
                }
            }
            catch(Exception) { Completed("Nhận tệp bị gián đoạn. Hãy thử lại."); throw; }
            finally { Progress=""; }
        }
    }
}
