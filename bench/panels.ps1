param([string[]]$Panels=@('advanced','guide','vps','location','controls','tools','drop','gemini'))
$ErrorActionPreference='Stop'
$exe=(Resolve-Path "$PSScriptRoot\..\bundle\components\Man-hinh-phu.exe").Path
foreach($panel in $Panels){
 $psi=[Diagnostics.ProcessStartInfo]::new($exe,"--native $panel $PID --test")
 $psi.UseShellExecute=$false;$psi.CreateNoWindow=$true;$psi.RedirectStandardInput=$true;$psi.RedirectStandardOutput=$true;$psi.RedirectStandardError=$true
 $p=[Diagnostics.Process]::Start($psi)
 if(!$p.WaitForExit(10500)){
  if($p.Path -eq $exe){$p.Kill()}
  throw "$panel timeout"
 }
 $errors=$p.StandardError.ReadToEnd()
 $status=$p.StandardOutput.ReadToEnd().Trim()
 "$panel exit=$($p.ExitCode) result=$status"
 if($errors){$errors}
 if($p.ExitCode -ne 0 -or $status -ne 'ready'){throw "panel failed: $panel"}
}
