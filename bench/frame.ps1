param([int]$AppId,[string]$Label="check",[switch]$Capture,[switch]$Stress)
$ErrorActionPreference='Stop'
if(-not ('FrameProbe' -as [type])){
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
public class FrameProbe {
 public delegate bool Callback(IntPtr w,IntPtr data);
 [StructLayout(LayoutKind.Sequential)] public struct R {public int x,y,r,b;}
 [StructLayout(LayoutKind.Sequential)] public struct P {public int x,y;}
 [DllImport("user32")] static extern bool EnumWindows(Callback cb,IntPtr d);
 [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr w,out int p);
 [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w,StringBuilder b,int n);
 [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr d);
 [DllImport("user32")] static extern bool GetWindowRect(IntPtr w,out R r);
 [DllImport("user32")] static extern bool GetClientRect(IntPtr w,out R r);
 [DllImport("user32")] static extern IntPtr GetWindowLongPtrW(IntPtr w,int i);
 [DllImport("user32")] static extern IntPtr WindowFromPoint(P pt);
 [DllImport("user32")] static extern IntPtr SendMessageTimeoutW(IntPtr w,int m,IntPtr a,IntPtr b,int f,int t,out IntPtr v);
 [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr w);
 public static IntPtr Find(int id) {IntPtr h=IntPtr.Zero;EnumWindows((w,d)=>{int p;GetWindowThreadProcessId(w,out p);if(p==id){var b=new StringBuilder(96);GetWindowText(w,b,96);if(b.ToString().StartsWith("Notch")){h=w;return false;}} return true;},IntPtr.Zero);return h;}
 [DllImport("user32")] static extern int GetWindowRgnBox(IntPtr w,out R r);
 [DllImport("winmm")] static extern int timeBeginPeriod(int n);
 [DllImport("winmm")] static extern int timeEndPeriod(int n);
 public static string Measure(IntPtr w, System.IO.StreamWriter sink,string cmd) {
    var times=new List<double>();int count=0,last=-1,first=-1,changes=0;double prev=0;
    timeBeginPeriod(1);
    try {
    var watch=Stopwatch.StartNew();sink.WriteLine(cmd);
    while(watch.ElapsedMilliseconds<610) {
       R r;GetWindowRgnBox(w,out r);int y=r.b-r.y; double now=watch.Elapsed.TotalMilliseconds;
       var b=Bounds(w);int wh=b.b-b.y;
       if(wh!=first){changes++;first=wh;}
       if(y!=last){if(count>1 && now<250)times.Add(now-prev);last=y;prev=now;count++;}
       System.Threading.Thread.Sleep(1);
    }
    }finally{timeEndPeriod(1);}
    if (times.Count==0) return cmd+" HWND size changes="+(changes-1)+" (using layered surface)";
    times.Sort();return String.Format("{0} region changes={1}, HWND size changes={2}, median={3:F1}ms, max={4:F1}ms (first 250ms)",cmd,count-1,changes-1,times.Count>0?times[times.Count/2]:0,times.Count>0?times[times.Count-1]:0);
 }
 [DllImport("user32")] static extern IntPtr GetWindow(IntPtr w,int flag);
 [DllImport("user32")] static extern bool IsWindowVisible(IntPtr w);
 public static IntPtr Panel(IntPtr owner){
  IntPtr found=IntPtr.Zero;EnumWindows((w,d)=>{if(!IsWindowVisible(w)||GetWindow(w,4)!=owner)return true;
  var b=new StringBuilder(64);GetWindowText(w,b,64);if(b.ToString().StartsWith("MHP")){found=w;return false;}return true;},IntPtr.Zero);return found;
 }
 public static bool Visible(IntPtr w){return IsWindowVisible(w);}
 public static int Dpi(IntPtr w){return (int)GetDpiForWindow(w);}
 public static R Bounds(IntPtr w){R r;GetWindowRect(w,out r);return r;}
 public static bool Hit(IntPtr w, int dx,int dy) {var r=Bounds(w);return WindowFromPoint(new P{x=(r.x+r.r)/2+dx,y=r.y+dy})==w;}
 public static string Extent(IntPtr w) {
    var r=Bounds(w);int hit=0,max=-1,first=10000;
    for(int y=0;y<r.b-r.y;y++){
       if(Hit(w,0,y)){max=y;hit++;first=Math.Min(first,y);}
    }
    return "visible center height="+hit+" top="+first+" bottom="+max+" marginTransparent="+(!Hit(w, (r.r-r.x)/2-2,2))+" belowTransparent="+(!Hit(w,0,r.b-r.y-1));
 }
 public static void ClickTest(IntPtr w,double x,double y){
    var r=Bounds(w);if(r.r>=0 || r.x!=-15000)throw new Exception("Offscreen test window required");
    double scale=GetDpiForWindow(w)/96.0;IntPtr v;
    IntPtr pt=(IntPtr)(((int)Math.Round(y*scale)<<16)+(int)Math.Round(x*scale));
    SendMessageTimeoutW(w,0x200,IntPtr.Zero,pt,2,500,out v);
    SendMessageTimeoutW(w,0x201,(IntPtr)1,pt,2,500,out v);
    SendMessageTimeoutW(w,0x202,IntPtr.Zero,pt,2,500,out v);
 }
 public static void Wheel(IntPtr w,int delta){
    var r=Bounds(w);if(r.r>=0 || r.x!=-15000)throw new Exception("Offscreen test window required");
    IntPtr v;
    SendMessageTimeoutW(w,0x20A,(IntPtr)(delta<<16),(IntPtr)(((r.y+60)<<16)|((r.x+200)&65535)),2,500,out v);
 }
 public static void Hover(IntPtr w,bool active){
    var r=Bounds(w);IntPtr v;
    SendMessageTimeoutW(w,active?0x200:0x2A3,IntPtr.Zero,(IntPtr)((r.r-r.x)/2+65536),2,500,out v);
 }
 public static bool Own(IntPtr w){var r=Bounds(w);return WindowFromPoint(new P{x=(r.x+r.r)/2,y=(r.y+r.b)/2})==w;}
 public static string Info(IntPtr w){R c;GetClientRect(w,out c);var r=Bounds(w);return String.Format("style={0:X8} ex={1:X8} dpi={2} at={3},{4} size={5}x{6} client={7}x{8}",(uint)GetWindowLongPtrW(w,-16).ToInt64(),(uint)GetWindowLongPtrW(w,-20).ToInt64(),GetDpiForWindow(w),r.x,r.y,r.r-r.x,r.b-r.y,c.r,c.b);}
 public static void Stress(IntPtr w){IntPtr v; for(int i=0;i<8;i++){SendMessageTimeoutW(w,0x86,(IntPtr)(i%2),IntPtr.Zero,2,500,out v);SendMessageTimeoutW(w,0x85,(IntPtr)1,IntPtr.Zero,2,500,out v);}}
}
'@
}
$ctx=[FrameProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))
try {
 $h=[FrameProbe]::Find($AppId)
 if(!$h.ToInt64()){throw "Notch missing for $AppId"}
 if($Stress){[FrameProbe]::Stress($h);Start-Sleep -Milliseconds 75}
 [FrameProbe]::Info($h)
 if($Capture -and [FrameProbe]::Own($h)){
  Add-Type -AssemblyName System.Drawing
  $r=[FrameProbe]::Bounds($h)
  $b=[Drawing.Bitmap]::new(($r.r-$r.x),($r.b-$r.y))
  $g=[Drawing.Graphics]::FromImage($b)
  try{$g.CopyFromScreen($r.x,$r.y,0,0,$b.Size);$b.Save("$PSScriptRoot/out/$Label.png",[Drawing.Imaging.ImageFormat]::Png)}finally{$g.Dispose();$b.Dispose()}
 }
}finally{$null=[FrameProbe]::SetThreadDpiAwarenessContext($ctx)}
