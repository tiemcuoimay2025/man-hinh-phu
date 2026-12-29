param([switch]$Still,[switch]$Pomodoro,[int]$Kind=1)
$ErrorActionPreference="Stop"
Add-Type -AssemblyName System.Drawing
$bundle=(Resolve-Path "$PSScriptRoot/../bundle").Path
$label=if($Still){"still"}elseif($Pomodoro){"timer"}else{"pet$Kind"}
$qa="$PSScriptRoot/out/isolated-motion-$label"
$null=New-Item -ItemType Directory -Force "$qa/ManHinhPhu.Native"
$settings=@{NotchPet=$Kind;PetMotion=!$Still;PetMeals=$true;NotchAttached=$true;NotchAvoidBrowserTabs=$false;NotchWindowsNotifications=$false;ManualAiRefresh=$true;DashboardEnabled=$false;DisabledFeatures=@("Weather","Vps","VpsAlert","MusicShortcut","Voice","NotchAi");QuickLaunchHidden=@("settings","code")}
if($Pomodoro){$settings.Timer=@{Seconds=800;EndUtcTicks=0}}
$settings|ConvertTo-Json|Set-Content "$qa/ManHinhPhu.Native/settings.json" -Encoding utf8
$psi=[Diagnostics.ProcessStartInfo]::new("$bundle/Man-hinh-phu-Native.exe",'--qa')
$psi.UseShellExecute=$false;$psi.RedirectStandardInput=$true;$psi.RedirectStandardError=$true;$psi.CreateNoWindow=$true
$psi.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
$psi.EnvironmentVariables["LOCALAPPDATA"]=$qa
$clock=[Diagnostics.Stopwatch]::StartNew()
$p=[Diagnostics.Process]::Start($psi)
$log=$p.StandardError.ReadToEndAsync()
function WaitUntil([int]$ms){
 $left=$ms-$clock.ElapsedMilliseconds
 if($left -gt 0){Start-Sleep -Milliseconds $left}
}
function Sample([string]$name){
 $path="$PSScriptRoot/out/$label-$name.png"
 $source="$bundle/notch.png"
 $before=[IO.File]::GetLastWriteTimeUtc($source)
 $p.StandardInput.WriteLine('snapshot')
 $limit=$clock.ElapsedMilliseconds+2000
 do{
    if($clock.ElapsedMilliseconds -gt $limit){throw "Timed out at $name"}
    Start-Sleep -Milliseconds 15
 }while([IO.File]::GetLastWriteTimeUtc($source) -le $before -or (Get-Item $source).Length -eq 0)
 Start-Sleep -Milliseconds 20
 Copy-Item $source $path -Force
 $b=[Drawing.Bitmap]::FromFile($path)
 try{
   $scale=$b.Width/530.0
   $x0=[int](230*$scale);$y1=[int](35*$scale)
   $x1=[int](419*$scale)
   $xx=0;$yy=0;$n=0;$dark=0
   for($y=0;$y -lt $y1;$y++){
      for($x=$x0;$x -lt $x1;$x++){
         $c=$b.GetPixel($x,$y)
         if($c.R -eq 36 -and $c.G -eq 36 -and $c.B -eq 57){$dark++}
         if($c.R -eq 255 -and $c.G -eq 156 -and $c.B -eq 170){$xx+=$x;$yy+=$y;$n++}
      }
   }
   if(!$n){throw "No pet found in $name"}
   $cx=[math]::Round($xx/$n/$scale,1);$cy=[math]::Round($yy/$n/$scale,1)
   Write-Host "$name t=$($clock.ElapsedMilliseconds) x=$cx y=$cy"
   return @{x=$cx;y=$cy;ink=$dark}
 }finally{$b.Dispose()}
}
try{
 WaitUntil 900
 if($p.HasExited){throw $log.Result}
 $rest=Sample rest
 WaitUntil 3030
 do{
   $blink=Sample blink
   if($blink.ink -lt $rest.ink){break}
 }while($clock.ElapsedMilliseconds -lt 4100)
 if(!$Still -and $blink.ink -ge $rest.ink){throw 'Blink missing'}
 WaitUntil 7600
 $left=Sample left
 $turn=$left
 while($clock.ElapsedMilliseconds -lt 9000){
   $frame=Sample "step$($clock.ElapsedMilliseconds)"
   if($frame.x -lt $turn.x){$turn=$frame}
 }
 $back=Sample back
 WaitUntil 10300
 $returned=Sample returned
 if([Math]::Abs($returned.x-$rest.x) -gt 1){throw 'Pet did not return'}
 if($Still -or $Pomodoro){
   if([Math]::Abs($turn.x-$rest.x) -gt 3){throw 'Unexpected travel'}
 }elseif($rest.x-$turn.x -lt 68 -or $back.x -le $turn.x){throw 'No full run'}
 $p.StandardInput.WriteLine('open')
 Start-Sleep -Milliseconds 1180
 $idle=Sample header
 $p.StandardInput.WriteLine('feed')
 Start-Sleep -Milliseconds 220
 $react=Sample reaction
 if($Still){
   if($react.y -ne $idle.y -or $left.y -ne $rest.y){throw 'Motion not disabled'}
 }elseif([Math]::Abs($react.y-$idle.y) -lt 0.5){throw 'No reaction to feeding'}
 "PASS $label"
}finally{
 if(!$p.HasExited){$p.StandardInput.WriteLine("quit");$null=$p.WaitForExit(4000)}
 if($p.HasExited){$log.Result}
}
