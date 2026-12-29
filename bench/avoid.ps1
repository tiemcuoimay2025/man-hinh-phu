param([switch]$Float)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path "$PSScriptRoot/../bundle").Path
$qa="$PSScriptRoot/out/isolated-avoid"
$null=New-Item -ItemType Directory -Force "$qa/ManHinhPhu.Native"
@{NotchEnabled=$true;NotchAttached=!$Float;NotchSlim=$false;NotchAvoidBrowserTabs=$true;ManualAiRefresh=$true;DashboardEnabled=$false;DisabledFeatures=@('Weather','Vps','VpsAlert','MusicShortcut','Voice');NotchPet=1;PetMotion=$false}|ConvertTo-Json|Set-Content "$qa/ManHinhPhu.Native/settings.json" -Encoding utf8
$psi=[Diagnostics.ProcessStartInfo]::new("$dir/Man-hinh-phu-Native.exe",'--qa')
$psi.UseShellExecute=$false;$psi.RedirectStandardInput=$true;$psi.RedirectStandardError=$true;$psi.CreateNoWindow=$true
$psi.EnvironmentVariables["LOCALAPPDATA"]=$qa
$psi.EnvironmentVariables["MPH_QA_AVOID"]="1"
if(-not ('AvoidFixture' -as [type])){
Add-Type -TypeDefinition @'
using System;
using System.Threading;
using System.Runtime.InteropServices;
public static class AvoidFixture{
 [StructLayout(LayoutKind.Sequential)] public struct P{public int x,y;}
 [StructLayout(LayoutKind.Sequential)] struct WC{ public uint style;public Proc proc;public int cls,win;public IntPtr instance,icon,cursor,brush,menu;[MarshalAs(UnmanagedType.LPWStr)] public string name;}
 [StructLayout(LayoutKind.Sequential)] struct MSG{public IntPtr h; public uint msg;public IntPtr w,l;public uint time;public P p; public uint priv;}
 delegate IntPtr Proc(IntPtr h,uint m,IntPtr w,IntPtr l);
 [DllImport("user32")] static extern ushort RegisterClassW(ref WC c);
 [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr CreateWindowExW(int ex,string cls,string n,uint style,int x,int y,int w,int height,IntPtr p,IntPtr menu,IntPtr i,IntPtr v);
 [DllImport("user32")]static extern bool GetMessageW(out MSG msg,IntPtr h,uint min,uint max);
 [DllImport("user32")]static extern IntPtr DispatchMessageW(ref MSG msg);
 [DllImport("user32")]static extern IntPtr DefWindowProcW(IntPtr h,uint m,IntPtr w,IntPtr l);
 [DllImport("user32")]static extern bool ShowWindow(IntPtr h,int cmd);
 [DllImport("user32")]static extern bool PostMessageW(IntPtr h,uint msg,IntPtr w,IntPtr l);
 [DllImport("user32")]static extern IntPtr SendMessageW(IntPtr h,uint msg,IntPtr w,IntPtr l);
 [DllImport("user32")]static extern bool DestroyWindow(IntPtr h);
 [DllImport("user32")]static extern IntPtr WindowFromPoint(P pt);
 [DllImport("user32")]static extern int GetWindowLongW(IntPtr h,int n);
 [DllImport("user32")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
 [DllImport("kernel32")]static extern IntPtr GetModuleHandleW(IntPtr ptr);
 public static volatile int mode,clicks;
 static int center;
 static IntPtr window;
 static Proc callback=Handle;
 static IntPtr Handle(IntPtr h,uint m,IntPtr w,IntPtr l) {
   if(m==0x84){
     int x=(short)((long)l & 65535);
     if(mode==1 && x<center-135)return (IntPtr)1;
     if(mode==2 && x>=center-12 && x<center+12)return (IntPtr)20;
     return (IntPtr)2;
   }
   if(m==0x202){clicks++;return IntPtr.Zero;}
   return DefWindowProcW(h,m,w,l);
 }
 public static void Start(int x,int y){
    if(x>=-12000)throw new Exception("Requires offscreen Notch");
    center=x;clicks=mode=0;
    var ready=new ManualResetEvent(false);
    var thread=new Thread(()=>{
      SetThreadDpiAwarenessContext((IntPtr)(-4));
      var info=new WC{proc=callback,instance=GetModuleHandleW(IntPtr.Zero),name="NotchOffscreenTest"};
      RegisterClassW(ref info);
      window=CreateWindowExW(0x08000080,info.name,"",0x80000000,x-370,y,740,200,IntPtr.Zero,IntPtr.Zero,info.instance,IntPtr.Zero);
      ShowWindow(window,4);ready.Set();
      MSG msg;while(GetMessageW(out msg,IntPtr.Zero,0,0)){if(msg.msg==0x8011)break; DispatchMessageW(ref msg);}
      DestroyWindow(window);
    });
    thread.IsBackground=true;thread.Start();ready.WaitOne(2500);
    if(window==IntPtr.Zero)throw new Exception("Fixture missing");
 }
 public static void Stop(){PostMessageW(window,0x8011,IntPtr.Zero,IntPtr.Zero);}
 public static bool Pass(IntPtr h){return (GetWindowLongW(h,-20)&32)!=0;}
 public static void Click(int x,int y){
    var target=WindowFromPoint(new P{x=x,y=y});
    if(target!=window||x>-12000)throw new Exception("Click did not reach the isolated fixture at "+x+","+y);
    SendMessageW(target,0x201,(IntPtr)1,IntPtr.Zero);
    SendMessageW(target,0x202,IntPtr.Zero,IntPtr.Zero);
 }
}
'@
}
$p=[Diagnostics.Process]::Start($psi)
try{
 Start-Sleep -Milliseconds 950
 & "$PSScriptRoot/frame.ps1" -AppId $p.Id
 $ctx=[FrameProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))
 $h=[FrameProbe]::Find($p.Id)
 $r=[FrameProbe]::Bounds($h)
 $mid=[int][math]::Floor(($r.x+$r.r)/2)
 $edge=$r.y-$(if($Float){[int][math]::Round(9*[FrameProbe]::Dpi($h)/96.0)}else{0})
 [AvoidFixture]::Start($mid,$edge)
 function CheckMode([int]$mode,[bool]$expect){
   [AvoidFixture]::mode=$mode
   Start-Sleep -Milliseconds 1860
   if([AvoidFixture]::Pass($h) -ne $expect){throw "Bad click-through mode=$mode, expected=$expect"}
   if(!$expect -and ![FrameProbe]::Hit($h,0,18)){throw "Clock was not restored mode=$mode $([FrameProbe]::Info($h)) $([FrameProbe]::Extent($h))"}
 }
 CheckMode 0 $false
 CheckMode 1 $true
 [AvoidFixture]::Click(($mid-150),($edge+32))
 [AvoidFixture]::Click($mid,($edge+1))
 $p.StandardInput.WriteLine('open');Start-Sleep -Milliseconds 500
 if([AvoidFixture]::Pass($h)){throw 'Expanded Notch still transparent'}
 $p.StandardInput.WriteLine('fold');Start-Sleep -Milliseconds 480
 if(![AvoidFixture]::Pass($h)){throw 'Folding lost pass-through'}
 CheckMode 0 $false
 CheckMode 2 $true
 [AvoidFixture]::Click($mid,($edge+29))
 CheckMode 0 $false
 if([AvoidFixture]::clicks -ne 3){throw 'Incorrect click count'}
 "PASS floating=$Float blank caption, inactive edge tab, strip click, access to Home, close button and clock restore"
}finally{
 [AvoidFixture]::Stop()
 if($ctx){$null=[FrameProbe]::SetThreadDpiAwarenessContext($ctx)}
 if(!$p.HasExited){$p.StandardInput.WriteLine('quit');$null=$p.WaitForExit(4000)}
 if($p.HasExited){$p.StandardError.ReadToEnd()}
}
