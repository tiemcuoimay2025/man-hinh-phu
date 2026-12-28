param([string]$Label="baseline",[switch]$Installed,[switch]$Hover)
$ErrorActionPreference='Stop'
$exe=if($Installed){'H:\Man-hinh-phu\Man-hinh-phu.exe'}else{(Resolve-Path "$PSScriptRoot/../bundle/Man-hinh-phu-Native.exe").Path}
$qa="$PSScriptRoot/out/timing-$Label"
$null=New-Item -ItemType Directory -Force "$qa/ManHinhPhu.Native"
@{NotchAttached=$true;NotchAvoidBrowserTabs=$false;NotchWindowsNotifications=$false;ManualAiRefresh=$true;DashboardEnabled=$false;DisabledFeatures=@('Weather','Vps','VpsAlert','MusicShortcut','Voice');NotchPet=1}|ConvertTo-Json|Set-Content "$qa/ManHinhPhu.Native/settings.json" -Encoding utf8
$psi=[Diagnostics.ProcessStartInfo]::new($exe,'--qa')
$psi.UseShellExecute=$false;$psi.RedirectStandardInput=$true;$psi.RedirectStandardError=$true;$psi.RedirectStandardOutput=$true;$psi.CreateNoWindow=$true
$psi.EnvironmentVariables["LOCALAPPDATA"]=$qa
$p=[Diagnostics.Process]::Start($psi)
$errors=$p.StandardError.ReadToEndAsync()
$results=@()
try{
 Start-Sleep -Milliseconds 850
 $p.StandardInput.WriteLine("open")
 if($Hover){
    Start-Sleep -Milliseconds 160
    $p.StandardInput.WriteLine("warm-tools")
    Start-Sleep -Milliseconds 460
 }else{Start-Sleep -Milliseconds 620}
 foreach($key in @('controls','gemini','tools','drop','clipboard','notices','controls','tools','gemini','clipboard','drop','notices','controls')){
    $line=$p.StandardOutput.ReadLineAsync()
    $sw=[Diagnostics.Stopwatch]::StartNew()
    $p.StandardInput.WriteLine($key)
    if(!$line.Wait(5000) -or $line.Result -notmatch '^shown (\d+) (\d+)'){throw "Failed to show $key"}
    $sw.Stop()
    $results+=[pscustomobject]@{Key=$key;Ms=[Math]::Round($sw.Elapsed.TotalMilliseconds,1)}
    Start-Sleep -Milliseconds 320
 }
 $p.StandardInput.WriteLine("fold")
 $results|Export-Csv "$PSScriptRoot/out/$Label-ms.csv"
 $times=@($results|Select-Object -Skip 1 -ExpandProperty Ms|Sort-Object)
 "first=$($results[0].Ms) warmMedian=$(($times[5]+$times[6])/2) warmMax=$($times[-1])"
 $results|Format-Table
 if($Hover){
    $worker=Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id)"|Where-Object {$_.CommandLine -match '--native panel '}
    if(!$worker){throw "No helper"}
    $web=Get-CimInstance Win32_Process -Filter "ParentProcessId=$($worker.ProcessId) AND Name='msedgewebview2.exe'"
    if($web){throw "Unexpected WebView2"}
    Start-Sleep -Milliseconds 5800
    if(Get-Process -Id $worker.ProcessId -ErrorAction SilentlyContinue){throw 'Worker still running after fold'}
    "PASS: Panel process released after fold, no player WebView2"
 }
}finally{
 if(!$p.HasExited){$p.StandardInput.WriteLine('quit');$null=$p.WaitForExit(4500)}
 if($p.HasExited){$errors.Result}
}
