using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace SecondScreen
{
    internal sealed partial class DropSession
    {
        private readonly HashSet<int> downloaded=new HashSet<int>();
        private int failures;
        private string ticket, uploadName;
        private long uploadSize;
        private DateTime ticketUntil;
        private bool pairing;
        private static string ReadPage()
        {
            using(var reader=new StreamReader(typeof(DropSession).Assembly.GetManifestResourceStream("DropPage")))
                return reader.ReadToEnd();
        }
        private void WebRequest(DropRequest r)
        {
            if(!Network.CanWeb || r.Header("Host")!=Host || (r.Header("Origin")!="" && r.Header("Origin")!="http://"+Host))
            { r.Reply(403); return; }
            if(r.Method=="GET" && r.Path=="/") { r.Reply(200,ReadPage(),"text/html; charset=utf-8"); return; }
            bool post=r.Method=="POST";
            if(post && (r.Header("X-Notch")!="1" || r.Header("Origin")!="http://"+Host)) { r.Reply(403); return; }
            if(post && r.Path=="/pair")
            {
                string value=r.Body(64);
                lock(gate)
                {
                    if(failures>=6 || Paired!="" || pairing) { r.Reply(409); return; }
                    if(value!=Secret && (QrOnly || value!=Pin)) { failures++; r.Reply(403); return; }
                    pairing=true;
                }
                try
                {
                    if(!Approve("Cho phép trình duyệt "+r.Peer+(QrOnly?" tải tệp đã chọn?":" kết nối và xem tệp đã chọn?")))
                    { r.Reply(403); return; }
                    Paired=r.Peer.ToString(); Touch();
                    r.Reply(200,"{}","application/json","Set-Cookie: NotchDrop="+Cookie+"; HttpOnly; SameSite=Strict; Path=/\r\n");
                }
                finally { lock(gate) pairing=false; }
                return;
            }
            if(Paired!=r.Peer.ToString() || !r.Header("Cookie").Split(';').Any(x=>x.Trim()=="NotchDrop="+Cookie))
            { r.Reply(401); return; }
            if(!post && r.Method=="GET" && r.Path=="/list")
            {
                string json;
                lock(gate) json=Json.Serialize(new { send=!QrOnly, files=Files.Select((f,i)=> new { id=i, name=f.Name, size=Size(f.Length), done=downloaded.Contains(i) }).ToArray() });
                r.Reply(200,json); return;
            }
            lock(gate)
            {
                if(Busy) { r.Reply(409); return; }
                Busy=true;
            }
            try
            {
                int id;
                if(r.Method=="GET" && r.Path=="/file" && int.TryParse(r.Query,out id) && id>=0 && id<Files.Length)
                {
                    if(downloaded.Contains(id)) { r.Reply(410); return; }
                    var f=Files[id];
                    using(var input=f.OpenRead())
                    {
                        if(input.Length!=f.Length || File.GetLastWriteTimeUtc(f.FullName)!=f.LastWriteTimeUtc) { r.Reply(409); return; }
                        r.Head(200,input.Length,"application/octet-stream","Content-Disposition: attachment; filename=\"download\"; filename*=UTF-8''"+Uri.EscapeDataString(f.Name)+"\r\n");
                        Copy(input,r.Stream,input.Length,"Gửi");
                    }
                    lock(gate) downloaded.Add(id);
                    if(QrOnly && downloaded.Count==Files.Length) Completed("Đã gửi xong qua QR Drop");
                    else Notice("Đã gửi "+f.Name);
                }
                else if(!QrOnly && post && r.Path=="/offer")
                {
                    var offer=Json.Deserialize<Dictionary<string,string>>(r.Body(2048));
                    long size; string name=offer["name"];
                    if(!SafeName(name) || !long.TryParse(offer["size"],out size) || size<0 || size>16L*1024*1024*1024)
                    { r.Reply(400); return; }
                    if(!Approve("Nhận từ "+Paired+"  ·  "+Size(size)+"\n"+name+"?")) { r.Reply(403); return; }
                    Touch(); uploadName=name; uploadSize=size; ticket=RandomId(); ticketUntil=DateTime.UtcNow.AddSeconds(45);
                    r.Reply(200,ticket,"text/plain");
                }
                else if(!QrOnly && post && r.Path=="/upload" && ticket!=null && r.Header("X-Ticket")==ticket && r.Length==uploadSize && DateTime.UtcNow<ticketUntil)
                {
                    ticket=null; Receive(r,uploadName);
                }
                else r.Reply(403);
            }
            catch(Exception) { Notice("Truyền tệp bị gián đoạn. Hãy thử lại."); throw; }
            finally { Progress=""; Busy=false; }
        }
    }
}
