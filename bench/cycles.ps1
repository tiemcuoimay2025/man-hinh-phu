param([Parameter(Mandatory=$true)][Diagnostics.Process]$App,[string]$Label='nativeFinal',[int]$Count=10)
$ErrorActionPreference='Stop'
$csv=Join-Path $PSScriptRoot "out\$Label-cycles.csv"
if(Test-Path $csv){throw 'A completed or partial cycle log already exists'}
function Get-VideoTree {
    $all=Get-CimInstance -Query 'SELECT Name,ProcessId,ParentProcessId FROM Win32_Process'
    $ids=@{};$ids[$App.Id]=$true
    do{
        $size=$ids.Count
        foreach($item in $all){if($ids.ContainsKey([int]$item.ParentProcessId)){$ids[[int]$item.ProcessId]=$true}}
    }while($size -ne $ids.Count)
    $procs=@(Get-Process -Id ([int[]]$ids.Keys) -ErrorAction SilentlyContinue)
    $web=@($procs|Where-Object ProcessName -eq 'msedgewebview2')
    $hostProcess=@($procs|Where-Object ProcessName -eq 'Man-hinh-phu')
    [pscustomobject]@{
        Ws=[Math]::Round(($procs|Measure-Object WorkingSet64 -Sum).Sum/1MB,3)
        Private=[Math]::Round(($procs|Measure-Object PrivateMemorySize64 -Sum).Sum/1MB,3)
        Count=$procs.Count; Web=$web.Count; HostCount=$hostProcess.Count
        BrowserIds=@($web|ForEach-Object Id)
        Ssh=@($procs|Where-Object ProcessName -eq 'ssh').Count
    }
}
function Get-RemainingBrowser([int[]]$known){
    $orphaned=@(Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'"|Where-Object {
        ($known -contains [int]$_.ProcessId) -or $_.CommandLine -like '*ManHinhPhu.Native\QA-WebView2*'
    })
    return $orphaned.Count
}
$before=Get-VideoTree
if($before.Web -or $before.HostCount -or (Get-RemainingBrowser @())){throw 'An active player would contaminate the test'}
$pending=$null
for($n=1;$n -le $Count;$n++){
    $state=$null;$start=$null;$progress=0.0;$active=$null;$errorText='';$minimized=$false
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $App.StandardInput.WriteLine("cycle")
    try{
        while($watch.Elapsed.TotalSeconds -lt 38){
            if($App.HasExited){throw "app exited"}
            if($null -eq $pending){$pending=$App.StandardOutput.ReadLineAsync()}
            if(!$pending.Wait(1000)){continue}
            $line=$pending.Result;$pending=$null
            if($null -eq $line){throw "pipe closed"}
            if($line -notmatch '^event (-?[0-9]+) ([0-9.]+)$'){continue}
            $state=[int]$Matches[1];$pos=[double]::Parse($Matches[2],[Globalization.CultureInfo]::InvariantCulture)
            if($state -eq -100){$errorText="YouTube player error";break}
            if($state -ne 1){continue}
            if(!$minimized){
                $active=Get-VideoTree
                if($active.Web -lt 1){continue}
                $App.StandardInput.WriteLine('minimize');$minimized=$true;$start=$pos;$minTime=$watch.Elapsed.TotalSeconds
            }else{
                $progress=$pos-$start
                if($progress -ge 2.0 -and ($watch.Elapsed.TotalSeconds-$minTime) -ge 2.0){break}
            }
        }
        if(!$active){$active=Get-VideoTree}
    }finally{if(!$App.HasExited){$App.StandardInput.WriteLine("stop")}}
    $elapsed=[Math]::Round($watch.Elapsed.TotalSeconds,2)
    $closing=[Diagnostics.Stopwatch]::StartNew()
    do{
        Start-Sleep -Milliseconds 450
        $after=Get-VideoTree
        $remaining=Get-RemainingBrowser $active.BrowserIds
    }while(($remaining -or $after.HostCount -or $after.Web) -and $closing.Elapsed.TotalSeconds -lt 16)
    $closed=[Math]::Round($closing.Elapsed.TotalSeconds,2)
    Start-Sleep -Seconds 3
    $after=Get-VideoTree
    $remaining=Get-RemainingBrowser $active.BrowserIds
    $ok=$minimized -and $active.Web -gt 0 -and $progress -ge 2 -and $remaining -eq 0 -and $after.Web -eq 0 -and !$after.HostCount
    $row=[pscustomobject]@{cycle=$n;utc=[datetime]::UtcNow.ToString('O');before_ws_mib=$before.Ws;during_ws_mib=$active.Ws;playing_web=$active.Web;seconds_to_check=$elapsed;minimized_progress=[Math]::Round($progress,2);stop_detection_s=$closed;after_ws_mib=$after.Ws;after_private_mib=$after.Private;after_count=$after.Count;after_ssh=$after.Ssh;after_host=$after.HostCount;after_web=$after.Web;remaining_web=$remaining;passed=$ok;error=$errorText}
    $row|Export-Csv -Path $csv -NoTypeInformation -Append -Encoding UTF8
    "Cycle $n/$Count $ok, playback +$($row.minimized_progress)s, after close $($after.Ws) MiB, remaining WebView2 $remaining"
    if($remaining -or $after.HostCount){throw "WebView2 or helper still alive after stop"}
    $before=$after
}
