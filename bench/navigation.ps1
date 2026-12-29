param([switch]$Floating,[switch]$Light,[switch]$Installed,[switch]$Clicks,[switch]$Direct)
$ErrorActionPreference='Stop'
$bundle=(Resolve-Path "$PSScriptRoot/../bundle").Path
$qa="$PSScriptRoot/out/panel-profile"
$null=New-Item -ItemType Directory -Force "$qa/ManHinhPhu.Native"
@{NotchAttached=!$Floating;NotchAvoidBrowserTabs=$false;UseLightTheme=[bool]$Light;NotchWindowsNotifications=$false;ManualAiRefresh=$true;DashboardEnabled=$false;DisabledFeatures=@('Weather','Vps','VpsAlert','MusicShortcut','Voice');NotchPet=1}|ConvertTo-Json|Set-Content "$qa/ManHinhPhu.Native/settings.json" -Encoding utf8
$binary=if($Installed){'H:\Man-hinh-phu\Man-hinh-phu.exe'}else{"$bundle/Man-hinh-phu-Native.exe"}
$psi=[Diagnostics.ProcessStartInfo]::new($binary,'--qa')
$psi.UseShellExecute=$false;$psi.RedirectStandardInput=$true;$psi.RedirectStandardError=$true;$psi.RedirectStandardOutput=$true;$psi.CreateNoWindow=$true
$psi.EnvironmentVariables["LOCALAPPDATA"]=$qa
$p=[Diagnostics.Process]::Start($psi)
$errors=$p.StandardError.ReadToEndAsync()
function SendStep([string]$Step,[int]$Delay=75){$p.StandardInput.WriteLine($Step);Start-Sleep -Milliseconds $Delay}
try {
 Start-Sleep -Milliseconds 720
 & "$PSScriptRoot/frame.ps1" -AppId $p.Id
 $ctx=[FrameProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))
 $h=[FrameProbe]::Find($p.Id)
 $base=[FrameProbe]::Bounds($h)
 $dpi=[FrameProbe]::Dpi($h)
 function CheckShell{
    if($p.HasExited -or ![FrameProbe]::Visible($h) -or [FrameProbe]::Find($p.Id) -ne $h){throw "Slint owner was replaced or hidden"}
    $r=[FrameProbe]::Bounds($h)
    if($base.x -ne $r.x -or $base.y -ne $r.y -or $base.r -ne $r.r){throw "Notch moved"}
 }
 function CheckPanel([string]$key){
    $line=$p.StandardOutput.ReadLineAsync()
    if($Direct -and $key -ne "notices"){
       $idx=@("gemini","controls","tools","display","clipboard","video","drop").IndexOf($key)
       if($idx -lt 0){throw "Invalid tab"}
       $y=if($idx -eq 2 -or $idx -eq 4){90}else{62}
       [FrameProbe]::ClickTest($h,(43+($idx+0.5)*444/7),$y)
       Start-Sleep -Milliseconds 55
       SendStep open 60
    }elseif($Clicks -and $key -eq "controls"){
       [FrameProbe]::ClickTest($h,(43+1.5*444/7),62)
       Start-Sleep -Milliseconds 55
       SendStep open 60
    }else{SendStep $key}
    if(!$line.Wait(5000) -or $line.Result -notmatch '^shown (\d+) (\d+)'){throw "Failed to show $key"}
    $dims=[int]$Matches[2]
    Start-Sleep -Milliseconds 285
    CheckShell
    $child=[FrameProbe]::Panel($h)
    if(!$child.ToInt64()){throw "No owned content for $key"}
    $r=[FrameProbe]::Bounds($child)
    $offset=($r.r+$r.x-$base.x-$base.r)/2
    $dy=$r.y-$base.y
    "$key offset=$offset y=$dy content=$($r.r-$r.x)x$($r.b-$r.y) measured=$dims"
    if([Math]::Abs($offset) -gt 1.5 -or [Math]::Abs($dy-107*$dpi/96) -gt 1.5 -or [Math]::Abs(($r.r-$r.x)-458*$dpi/96) -gt 2 -or $r.b -gt ([FrameProbe]::Bounds($h).b+1)){throw "Panel position mismatch $key"}
 }
 SendStep open 650
 foreach($key in 'controls','gemini','tools','drop','clipboard','notices'){
   CheckPanel $key
   if($Direct){continue}
   if($Clicks){[FrameProbe]::ClickTest($h,49.5,22.5);Start-Sleep -Milliseconds 45;SendStep open 250}else{SendStep home 285}
   CheckShell
   if([FrameProbe]::Panel($h).ToInt64()){throw "Content stayed on Home after $key"}
 }
 if($Direct){
    foreach($section in @('home','display','home')){
       SendStep $section 300;CheckShell
       if([FrameProbe]::Panel($h).ToInt64()){throw "Previous panel visible on $section"}
       CheckPanel "controls"
    }
    SendStep home 320; CheckShell
 }
 SendStep tools 5;SendStep home 5;SendStep controls 5;SendStep home 15
 [FrameProbe]::Wheel($h,-120);Start-Sleep -Milliseconds 200;CheckShell
 [FrameProbe]::Wheel($h,120);Start-Sleep -Milliseconds 200;CheckShell
 SendStep display 310;CheckShell
 SendStep display 310;CheckShell
 SendStep fold 800;CheckShell
 if([FrameProbe]::Panel($h).ToInt64()){throw 'Stale content after rapid navigation'}
 "PASS floating=$Floating light=$Light"
}finally{
 if($null -ne $ctx){$null=[FrameProbe]::SetThreadDpiAwarenessContext($ctx)}
 if(!$p.HasExited){$p.StandardInput.WriteLine('quit');$null=$p.WaitForExit(5000)}
 if($p.HasExited){$errors.Result}
}
