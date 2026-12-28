$ErrorActionPreference='Stop'
$src=(Get-Content "$PSScriptRoot/legacy/DashboardLunar.cs" -Raw -Encoding UTF8).Replace('internal static class','public static class')
Add-Type -TypeDefinition $src
$stream=[IO.File]::Create("$PSScriptRoot/ui/calendar.bin")
try{
for($d=[datetime]'1976-01-01'; $d.Year -lt 2100; $d=$d.AddDays(1)){
    $s=[SecondScreen.VietnameseLunarCalendar]::Display($d)
    if($s -notmatch '(\d\d)/(\d\d)( nhuận)?'){throw $s}
    $stream.WriteByte([int]$Matches[1])
    $stream.WriteByte([int]$Matches[2]+128*[int]$Matches.ContainsKey(3))
}
}finally{$stream.Dispose()}
