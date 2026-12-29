param([string]$Label="new",[switch]$Float,[switch]$Slim,[switch]$Light,[switch]$AllPages,[switch]$LikeInstalled,[switch]$NoEdge)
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
$psi.EnvironmentVariables["LOCALAPPDATA"]=$qa
$psi.EnvironmentVariables["MPH_FRAME_TRACE"]="1"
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
 SaveNotchFrame folded
 foreach($step in @('open','fold','open','fold','open')){
   $summary=[FrameProbe]::Measure($h,$p.StandardInput,$step)
   $summary
   if($summary -notmatch 'HWND size changes=0 '){throw "Backing surface resized during $step"}
 }
 & "$PSScriptRoot/frame.ps1" -AppId $p.Id -Stress
 SaveNotchFrame expanded
 Add-Type -AssemblyName System.Drawing
 if(!$Float){
   foreach($state in 'folded','expanded'){
     $frame=[Drawing.Bitmap]::FromFile("$PSScriptRoot/out/$Label-$state.png")
     try{
       $scale=$frame.Width/530.0
       if($frame.GetPixel([int]($frame.Width/2),0).A -lt 250){throw "Gap at top of $state"}
       if($state -eq 'folded' -and $Slim){continue}
       $left=[int]([Math]::Round(($frame.Width-$(if($state -eq 'folded'){240}else{490})*$scale)/2))
       foreach($side in 'left','right'){
         # At the top of each shoulder, a second vertical stroke would leave
         # a separate band of colored pixels directly above the straight side.
         for($y=1;$y -le [int](4*$scale);$y++){
           $bands=0;$prev=$false
           for($dx=-[int](15*$scale);$dx -le [int](2*$scale);$dx++){
             $x=if($side -eq 'left'){$left+$dx}else{$frame.Width-1-$left-$dx}
             $px=$frame.GetPixel($x,$y)
             $ink=$px.A -gt 12 -and ([Math]::Max($px.R,[Math]::Max($px.G,$px.B)) - [Math]::Min($px.R,[Math]::Min($px.G,$px.B))) -gt 18
             if($ink -and !$prev){$bands++}
             $prev=$ink
           }
           if($bands -ne [int](!$NoEdge)){throw "$state $side shoulder has $bands strokes at row $y"}
         }
       }
     }finally{$frame.Dispose()}
   }
   "PASS docked shoulders (edge=$(!$NoEdge))"
 }
 $bitmap=[Drawing.Bitmap]::FromFile("$PSScriptRoot/out/$Label-expanded.png")
 try {
   $levels=[Collections.Generic.HashSet[int]]::new()
   for($x=0;$x -lt 115;$x++){for($y=[int]($bitmap.Height * 0.55);$y -lt $bitmap.Height;$y++){$null=$levels.Add($bitmap.GetPixel($x,$y).A)}}
   "Corner opacity levels: $($levels.Count)"
   if($levels.Count -lt 8 -or $bitmap.GetPixel(0,$bitmap.Height-1).A -ne 0){throw "Notch edge lost transparency"}
 }finally{$bitmap.Dispose()}
 if($AllPages){
   [FrameProbe]::Wheel($h,-120)
   Start-Sleep -Milliseconds 320
   SaveNotchFrame afterwheel
   if((Get-FileHash "$PSScriptRoot/out/$Label-afterwheel.png").Hash -ne (Get-FileHash "$PSScriptRoot/out/$Label-expanded.png").Hash){
      # A minute change may have refreshed the clock. Compare with the reverse direction.
      [FrameProbe]::Wheel($h,120)
      Start-Sleep -Milliseconds 320
      SaveNotchFrame reverse
      if((Get-FileHash "$PSScriptRoot/out/$Label-afterwheel.png").Hash -ne (Get-FileHash "$PSScriptRoot/out/$Label-reverse.png").Hash){throw 'Wheel changed Home content'}
   }
   "PASS wheel leaves Home intact"
   if($LikeInstalled){
     # Start and reset the timer in this isolated profile directly on Home.
     $ctx=[FrameProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))
     try {
       [FrameProbe]::ClickTest($h,411,267)
       Start-Sleep -Milliseconds 160
       $t=(Get-Content "$qa/ManHinhPhu.Native/settings.json" -Raw|ConvertFrom-Json).Timer
       if($t.EndUtcTicks -le 0){throw 'Pomodoro was not accessible on Home'}
       $p.StandardInput.WriteLine('open')
       Start-Sleep -Milliseconds 360
       [FrameProbe]::ClickTest($h,363,267)
       Start-Sleep -Milliseconds 150
       $t=(Get-Content "$qa/ManHinhPhu.Native/settings.json" -Raw|ConvertFrom-Json).Timer
       if($t.EndUtcTicks -ne 0){throw 'Pomodoro reset failed'}
       $p.StandardInput.WriteLine('open')
       "PASS direct Pomodoro controls"
     }finally{$null=[FrameProbe]::SetThreadDpiAwarenessContext($ctx)}
   }
   foreach($step in @("display","home","toast:Kiểm tra Notch")){
    $p.StandardInput.WriteLine($step)
    Start-Sleep -Milliseconds 530
    SaveNotchFrame ($step.Split(":")[0])
   }
 }
 foreach($step in @('fold','open','fold','open','fold')){$p.StandardInput.WriteLine($step);Start-Sleep -Milliseconds 68}
 Start-Sleep -Milliseconds 610
 & "$PSScriptRoot/frame.ps1" -AppId $p.Id -Stress
 $p.Refresh();$p|Select-Object Id,WS,CPU,Responding
}finally{if(!$p.HasExited){$p.StandardInput.WriteLine("quit");if(!$p.WaitForExit(4500)){throw 'QA still running'}}; $lines=$trace.Result -split "[\r\n]+"; $lines | Where-Object {$_ -and $_ -notmatch '^frame '} | Select-Object -First 4
 $frames=@($lines | Where-Object {$_ -match '^frame '})
 $frames|Set-Content "$PSScriptRoot/out/$Label-timing.txt"
 $spans=@();$prev=0
 foreach($line in $frames){$t=[int64]($line.Split(" ")[1]);$d=($t-$prev)/1000.0;if($prev -and $d -lt 70){$spans+=$d};$prev=$t}
 if($spans.Count){$spans=$spans|Sort-Object; "Layered Windows frames=$($frames.Count) median=$($spans[[int]($spans.Count*0.5)]) ms p95=$($spans[[int]($spans.Count*0.95)]) ms";$frames |Select-Object -First 3}
}
