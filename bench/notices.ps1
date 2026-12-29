param([string]$Label="notice",[switch]$Float,[switch]$Light)
$Slim=$false;$LikeInstalled=$true;$NoEdge=$false
$ErrorActionPreference="Stop"
$bundle=(Resolve-Path "$PSScriptRoot/../bundle").Path
$qa="$PSScriptRoot/out/isolated-$Label"
$null=New-Item -ItemType Directory -Force "$qa/ManHinhPhu.Native"
$settings=@{NotchAttached=!$Float;NotchSlim=[bool]$Slim;UseLightTheme=[bool]$Light;NotchAvoidBrowserTabs=$false;NotchWindowsNotifications=$false;ManualAiRefresh=$true;DashboardEnabled=$false;DisabledFeatures=@('Weather','Vps','VpsAlert','MusicShortcut','Voice');NotchPet=1}
if($LikeInstalled){$settings.QuickLaunchHidden=@("code","settings");$settings.DisabledFeatures+=@("NotchAi");$settings.NotchWindowsNotifications=$true}
$settings.NotchEdgeLight=!$NoEdge
# Keep wheel and geometry snapshot comparisons independent of pet gestures.
$settings.PetMotion=$false
$settings|ConvertTo-Json|Set-Content "$qa/ManHinhPhu.Native/settings.json" -Encoding utf8
$psi=[Diagnostics.ProcessStartInfo]::new("$bundle/Man-hinh-phu-Native.exe",'--qa')
$psi.UseShellExecute=$false;$psi.RedirectStandardInput=$true;$psi.RedirectStandardError=$true;$psi.CreateNoWindow=$true
$psi.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
$psi.EnvironmentVariables["MPH_QA_PROFILE"]=$qa
$p=[Diagnostics.Process]::Start($psi)
$trace=$p.StandardError.ReadToEndAsync()
try {
 Start-Sleep -Milliseconds 950
 if($p.HasExited){throw $trace.Result}
 & "$PSScriptRoot/frame.ps1" -AppId $p.Id -Stress
 $h=[FrameProbe]::Find($p.Id)
 function SaveNotchFrame([string]$Mode){
   $p.StandardInput.WriteLine('snapshot')
   Start-Sleep -Milliseconds 550
   Copy-Item "$bundle/notch.png" "$PSScriptRoot/out/$Label-$Mode.png" -Force
 }
 $ctx=[FrameProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))
 function CheckCard([int]$logical){
   $size=[FrameProbe]::Extent($h)
   if($size -notmatch 'visible center height=(\d+)'){throw $size}
   $height=[int]$Matches[1]
   if([FrameProbe]::Info($h) -notmatch 'dpi=(\d+)'){throw 'DPI missing'}
   if([Math]::Abs($height - ($logical*[int]$Matches[1]/96.0)) -gt 3){throw "Expected $logical dp. $size"}
 }
 function SendStep($step){$p.StandardInput.WriteLine($step);Start-Sleep -Milliseconds 560}
 try{
    CheckCard 36
    SendStep qa-notice
    CheckCard 80
    SaveNotchFrame compact
    SendStep hover
    Start-Sleep -Milliseconds 4500
    CheckCard 80
    SendStep leave
    Start-Sleep -Milliseconds 1000
    CheckCard 36
    'PASS held longer than 5s and dismissed after mouse leave'
    SendStep qa-notice
    [FrameProbe]::ClickTest($h,410,48)
    Start-Sleep -Milliseconds 550
    CheckCard 36
    SendStep qa-notice
    [FrameProbe]::ClickTest($h,225,40)
    Start-Sleep -Milliseconds 550
    CheckCard 36
    SendStep open
    SendStep qa-notice
    SaveNotchFrame home
    SendStep alert-dismiss
    SendStep fold
    CheckCard 36
    SendStep qa-notice
    SendStep qa-notice
    SendStep alert-dismiss
    CheckCard 80
    SendStep alert-dismiss
    CheckCard 36
    'PASS bounded queue and dismiss'
    SendStep qa-telegram
    CheckCard 80
    SaveNotchFrame telegram
    SendStep qa-telegram
    SendStep alert-dismiss
    CheckCard 36
    SendStep open
    SendStep notices
    Start-Sleep -Milliseconds 850
    $panel=[FrameProbe]::Panel($h)
    if(!$panel.ToInt64()){throw 'Missing Telegram history panel'}
    $r=[FrameProbe]::Bounds($panel)
    $scale=[FrameProbe]::Dpi($panel)/96.0
    $height=($r.b-$r.y)/$scale
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    function CheckTelegramHistory($hwnd){
       $element=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
       $buttons=$element.FindAll([Windows.Automation.TreeScope]::Descendants,
          [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Button))
       $cards=@($buttons|Where-Object {$_.Current.Name -like 'Mở Telegram*'})
       if($cards.Count -ne 1){throw "Expected a single Telegram card, found $($cards.Count)"}
    }
    CheckTelegramHistory $panel
    SendStep fold
    Start-Sleep -Milliseconds 5650
    SendStep open
    SendStep notices
    Start-Sleep -Milliseconds 850
    $panel=[FrameProbe]::Panel($h)
    if(!$panel.ToInt64()){throw 'Missing reopened history'}
    CheckTelegramHistory $panel
    $r=[FrameProbe]::Bounds($panel)
    if([Math]::Abs(($r.b-$r.y)/$scale-$height) -gt 3){throw 'Lost history after worker shutdown'}
    'PASS Telegram preview, deduplication and reopened history'
 }finally{$null=[FrameProbe]::SetThreadDpiAwarenessContext($ctx)}
}finally{
 if(!$p.HasExited){$p.StandardInput.WriteLine("quit");if(!$p.WaitForExit(4500)){throw 'QA still running'}}
 $actions=$trace.Result -split "[\r\n]+"|Where-Object {$_ -match '^qa-action'}
 $actions
}
if(($actions -join ',') -ne "qa-action=alert-reply,qa-action=alert-open"){throw 'Click routing failure'}
'PASS Windows center and sender routes (launch suppressed in QA)'
