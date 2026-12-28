param([string]$WebViewSdk=(Join-Path $PSScriptRoot '..\work\webview2-sdk'),
      [string]$QrSdk=(Join-Path $PSScriptRoot '..\work\qr-sdk'))
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try{
 if(!(Test-Path "$WebViewSdk\lib\net462\Microsoft.Web.WebView2.Core.dll")){throw 'Provide the extracted Microsoft.Web.WebView2 1.0.4402.50 SDK with -WebViewSdk.'}
 if(!(Test-Path "$QrSdk\lib\net40\QRCoder.dll")){throw 'Provide the extracted QRCoder 1.6.0 package with -QrSdk.'}
 if(!(Test-Path ui/calendar.bin)){& .\calendar.ps1}
 cargo build --release --locked
 if($LASTEXITCODE){throw 'Rust release build failed'}
 & .\legacy\build.ps1 -WebViewSdkFolder $WebViewSdk -QrSdkFolder $QrSdk
 $null=New-Item bundle/components -ItemType Directory -Force
 Copy-Item target/release/man-hinh-phu-native.exe bundle/Man-hinh-phu-Native.exe -Force
 foreach($file in 'Man-hinh-phu.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll'){
    Copy-Item -LiteralPath "legacy/$file" -Destination "bundle/components/$file" -Force
 }
 & .\package.ps1 -WebViewSdk $WebViewSdk
}finally{Pop-Location}
