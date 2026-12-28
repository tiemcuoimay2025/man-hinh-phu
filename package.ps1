param([string]$Destination=(Join-Path $PSScriptRoot '..\outputs'),[string]$WebViewSdk=(Join-Path $PSScriptRoot '..\work\webview2-sdk'))
$ErrorActionPreference='Stop'
$folder=Join-Path $Destination 'Man-hinh-phu-Native'
$null=New-Item "$folder/components","$folder/licenses" -ItemType Directory -Force
Copy-Item "$PSScriptRoot/bundle/Man-hinh-phu-Native.exe" "$folder/" -Force
foreach($file in 'Man-hinh-phu.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll'){
 Copy-Item -LiteralPath "$PSScriptRoot/bundle/components/$file" -Destination "$folder/components/$file" -Force
}
Copy-Item "$PSScriptRoot/README-native.md" "$folder/Huong-dan.md" -Force
Copy-Item "$PSScriptRoot/legacy/resources/BeVietnamPro/OFL.txt" "$folder/licenses/BeVietnamPro-OFL.txt" -Force
Copy-Item "$PSScriptRoot/legacy/resources/*-LICENSE.txt" "$folder/licenses" -Force
Copy-Item "$WebViewSdk/LICENSE.txt" "$folder/licenses/WebView2-LICENSE.txt" -Force
$base=if($env:CARGO_HOME){$env:CARGO_HOME}else{"$HOME/.cargo"}
$license=Get-Item "$base/registry/src/*/slint-1.19.1/LICENSES/LicenseRef-Slint-Royalty-free-2.0.md" | Select-Object -First 1
Copy-Item -LiteralPath $license.FullName -Destination "$folder/licenses/Slint.md" -Force
$archive=Join-Path $Destination 'Man-hinh-phu-Native-win-x64.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stream=[IO.File]::Open($archive,[IO.FileMode]::Create)
try{
 $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
 try{
    foreach($name in @('Man-hinh-phu-Native.exe','Huong-dan.md','components/Man-hinh-phu.exe','components/Microsoft.Web.WebView2.Core.dll','components/Microsoft.Web.WebView2.Wpf.dll','components/WebView2Loader.dll','licenses/BeVietnamPro-OFL.txt','licenses/PUW-Notch-LICENSE.txt','licenses/Softbuffer-LICENSE.txt','licenses/GhostyNav-LICENSE.txt','licenses/QRCoder-LICENSE.txt','licenses/Slint.md','licenses/WebView2-LICENSE.txt')){
      $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $folder $name),"Man-hinh-phu-Native/$name",[IO.Compression.CompressionLevel]::Optimal)
    }
 }finally{$zip.Dispose()}
}finally{$stream.Dispose()}
$test=[IO.Compression.ZipFile]::OpenRead($archive)
try{
 if($test.Entries.Count -ne 13){throw 'Unexpected package contents'}
 foreach($entry in $test.Entries){
    $sha=[Security.Cryptography.SHA256]::Create();$file=$entry.Open()
    try{$hash=[BitConverter]::ToString($sha.ComputeHash($file)).Replace('-','')}finally{$file.Dispose();$sha.Dispose()}
    if($hash -ne (Get-FileHash -LiteralPath (Join-Path $Destination $entry.FullName)).Hash){throw "Package check failed for $($entry.FullName)"}
 }
}finally{$test.Dispose()}
Get-Item $archive|Select-Object Name,Length
Get-FileHash $archive,"$folder/Man-hinh-phu-Native.exe" | Select-Object -ExpandProperty Hash
