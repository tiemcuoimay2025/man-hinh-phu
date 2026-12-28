param([int]$RootId,[string]$Label,[int]$Seconds=900,[int]$Warmup=45,[int]$Step=3)
$ErrorActionPreference='Stop'
if ($Label -notmatch '^[a-zA-Z0-9_-]+$' -or $Step -lt 1) {throw "invalid args"}
$null=New-Item -ItemType Directory -Force -Path "$PSScriptRoot\out"
$csv="$PSScriptRoot\out\$Label.csv"
if(Test-Path -LiteralPath $csv){throw 'Already measured'}
$start=(Get-Process -Id $RootId).StartTime
$cores=[Environment]::ProcessorCount
$cpu=@{}
$previous=0.0
Start-Sleep -Seconds $Warmup
'utc,elapsed,count,webview2,ssh,ws_mib,private_mib,cpu_pct,cpu_seconds' | Set-Content $csv -Encoding Ascii
$watch=[Diagnostics.Stopwatch]::StartNew()
for($i=0;$i -le $Seconds;$i+=$Step){
 $ms=[int]($i*1000-$watch.Elapsed.TotalMilliseconds)
 if ($ms -gt 0) { Start-Sleep -Milliseconds $ms }
 $tree=@{}
 $tree[$RootId]=$true
 $all=Get-CimInstance -Query 'select ProcessId,ParentProcessId from Win32_Process'
 do {
  $size=$tree.Count
  foreach($c in $all){if ($tree.ContainsKey([int]$c.ParentProcessId)){$tree[[int]$c.ProcessId]=$true}}
 }while($size -lt $tree.Count)
 if((Get-Process -Id $RootId).StartTime -ne $start){throw 'PID reused'}
 $now=$watch.Elapsed.TotalSeconds
 $delta=0.0;$ws=0.0;$priv=0.0;$web=0;$ssh=0;$n=0
 foreach($p in (Get-Process -Id ([int[]]$tree.Keys) -ErrorAction SilentlyContinue)){
    if ($p.HasExited) {continue}
    try {
      $key="$($p.Id).$($p.StartTime.Ticks)"
      $total=$p.TotalProcessorTime.TotalSeconds
      if ($cpu.ContainsKey($key)){$delta+=[Math]::Max(0.0,$total-$cpu[$key])}elseif($i -gt 0){$delta+=$total}
      $cpu[$key]=$total
      $ws+=$p.WorkingSet64;$priv+=$p.PrivateMemorySize64;$n++
      if($p.ProcessName -eq 'msedgewebview2'){$web++}
      if($p.ProcessName -eq 'ssh'){$ssh++}
    }catch{ if(!$p.HasExited){throw} }
 }
 if($n -eq 0){throw 'no process'}
 $pct=100*$delta/($now-$previous)/$cores
 $previous=$now
 [String]::Format([Globalization.CultureInfo]::InvariantCulture,'{0:O},{1:F3},{2},{3},{4},{5:F3},{6:F3},{7:F5},{8:F6}',[object[]]@([datetime]::UtcNow,$now,$n,$web,$ssh,($ws/1MB),($priv/1MB),$pct,$delta)) | Add-Content $csv -Encoding Ascii
}
$data=Import-Csv $csv
$ws=$data | Measure-Object -Property ws_mib -Minimum -Maximum -Average
$privateBytes=$data | Measure-Object -Property private_mib -Average
$sum=($data | Select-Object -Skip 1 | Measure-Object cpu_seconds -Sum).Sum
[PSCustomObject]@{Label=$Label;Seconds=$data[-1].elapsed;Cores=$cores;Samples=$data.Count;StartUtc=$data[0].utc;EndUtc=$data[-1].utc;MeanWS=$ws.Average;MinWS=$ws.Minimum;MaxWS=$ws.Maximum;MeanPrivate=$privateBytes.Average;MeanCPU=100*$sum/[double]$data[-1].elapsed/$cores;MaxWebView=($data|Measure-Object webview2 -Maximum).Maximum;MaxSSH=($data|Measure-Object ssh -Maximum).Maximum} | ConvertTo-Json | Tee-Object -FilePath "$PSScriptRoot\out\$Label.json"
