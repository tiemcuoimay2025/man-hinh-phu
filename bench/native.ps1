param([string]$Label='nativeFinal',[int]$Seconds=900,[switch]$Cycles)
$ErrorActionPreference='Stop'
$exe=(Resolve-Path "$PSScriptRoot\..\bundle\Man-hinh-phu-Native.exe").Path
$null=New-Item -Force -ItemType Directory "$PSScriptRoot\out"
$psi=[Diagnostics.ProcessStartInfo]::new($exe,'--bench');$psi.UseShellExecute=$false;$psi.WorkingDirectory=(Split-Path $exe)
$psi.RedirectStandardInput=$true;$psi.RedirectStandardOutput=$true;$psi.RedirectStandardError=$true;$psi.CreateNoWindow=$true
$root=[Diagnostics.Process]::Start($psi)
try{
 $root.Id|Set-Content "$PSScriptRoot/native.pid"
 (Get-FileHash $exe).Hash |Set-Content "$PSScriptRoot/out/$Label.hash"
 & "$PSScriptRoot\measure.ps1" -RootId $root.Id -Label $Label -Seconds $Seconds
 if($Cycles){& "$PSScriptRoot\cycles.ps1" -App $root -Label $Label}
}finally{
 if(!$root.HasExited){$root.StandardInput.WriteLine("quit");$null=$root.WaitForExit(7000)}
 if($root.HasExited){$root.StandardError.ReadToEnd()}
}
