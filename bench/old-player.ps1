# Isolated regression test of the *unmodified* 1.0.6 control, outside the dashboard.
# PowerShell hosts WPF so working set here must not be compared to the real idle process.
param([string]$Folder=(Join-Path $PSScriptRoot '..\..\outputs\Man-hinh-phu'),[int]$Count=10)
$ErrorActionPreference='Stop'
$env:PSModulePath="$PSHOME\Modules;"+$env:PSModulePath
$folder=(Resolve-Path $Folder).Path
$exe=Join-Path $folder 'Man-hinh-phu.exe'
if([BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash([IO.File]::ReadAllBytes($exe))).Replace('-','') -ne '2C642CC2EDAC5EE1711C736B6A7471E6B77C33BC2E7CF8AA324E513F0DA3D2E7'){throw 'Expected the original 1.0.6 executable'}
$env:WEBVIEW2_USER_DATA_FOLDER=Join-Path $env:LOCALAPPDATA 'ManHinhPhu.Native\QA-Old-WebView2'
$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS='--mute-audio'
$env:PATH="$folder;"+$env:PATH
$log="$PSScriptRoot\out\old-player-$PID.csv"
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
$null=[Reflection.Assembly]::LoadFrom((Join-Path $folder 'Microsoft.Web.WebView2.Core.dll'))
$null=[Reflection.Assembly]::LoadFrom((Join-Path $folder 'Microsoft.Web.WebView2.Wpf.dll'))
$assembly=[Reflection.Assembly]::LoadFrom($exe)
$app=New-Object Windows.Application
$app.ShutdownMode='OnExplicitShutdown'
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new())
$video='https://www.youtube.com/watch?v=qGRU3sRbaYw'
$type=$assembly.GetType('SecondScreen.YouTubePane',$true)
$pane=[Activator]::CreateInstance($type,@($video,[Action[string]]{param($s)},[Action[string]]{param($s)}))
$win=New-Object Windows.Window
$win.WindowStartupLocation='Manual'
$win.WindowStyle='None';$win.Left=-15000;$win.Top=-15000;$win.Width=820;$win.Height=480
$win.ShowActivated=$false;$win.ShowInTaskbar=$false
$win.Content=$pane
function Step-Wpf([int]$ms){
 $frame=New-Object Windows.Threading.DispatcherFrame
 $t=New-Object Windows.Threading.DispatcherTimer
 $t.Interval=[TimeSpan]::FromMilliseconds($ms)
 $t.add_Tick({$t.Stop();$frame.Continue=$false})
 $t.Start();try{[Windows.Threading.Dispatcher]::PushFrame($frame)}catch{ $_.Exception.InnerException.ToString() |Out-File "$PSScriptRoot\out\old-exception.log";throw }
}
function Get-OldBrowserCount {
 return @(Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'"|Where-Object {$_.CommandLine -like '*ManHinhPhu.Native\QA-Old-WebView2*'}).Count
}
try{
 for($i=1;$i -le $Count;$i++){
    $win.WindowState='Normal';$win.Show();$win.UpdateLayout();Step-Wpf 150
    $pane.Open($video,$true)
    Step-Wpf 1600
    if(!$pane.Playback){$type.GetField('status',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($pane).Text}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while($watch.Elapsed.TotalSeconds -lt 30 -and $pane.Playback.State -ne 1){Step-Wpf 180}
    $playing=$pane.Playback.State -eq 1
    $web=Get-OldBrowserCount
    $start=$pane.Playback.Position
    $win.WindowState='Minimized'
    for($j=0;$j -lt 12;$j++){Step-Wpf 250;$pane.SendMedia('snapshot')}
    $progress=$pane.Playback.Position-$start
    $win.WindowState='Normal';Step-Wpf 300;$win.Hide()
    $close=[Diagnostics.Stopwatch]::StartNew()
    do{Step-Wpf 450;$left=Get-OldBrowserCount}while($left -gt 0 -and $close.Elapsed.TotalSeconds -lt 12)
    $elapsed=$close.Elapsed.TotalSeconds
    Step-Wpf 3000
    $after=Get-OldBrowserCount
    [PSCustomObject]@{cycle=$i;state_playing=$playing;playing_web=$web;minimized_progress=[math]::Round($progress,2);stop_detection_s=[math]::Round($elapsed,2);remaining_web=$after}|Export-Csv $log -Append -NoTypeInformation -Encoding UTF8
    "Original control $i/$Count playing=$playing, minimized +$([math]::Round($progress,2)), WebView2 after=$after"
    if(!$playing -and $i -eq 1){throw 'Original control cannot play the video'}
 }
}finally{$pane.Dispose();$win.Close();$app.Shutdown()}
