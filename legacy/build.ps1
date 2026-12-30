param(
    [string]$ResourceFolder = (Join-Path $PSScriptRoot 'resources'),
    [string]$WebViewSdkFolder = (Join-Path $PSScriptRoot '..\..\work\webview2-sdk'),
    [string]$QrSdkFolder = (Join-Path $PSScriptRoot '..\..\work\qr-sdk'),
    [switch]$VideoFrameTest
)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$references = @('System.Net.Http','System.Xaml','WindowsBase','PresentationCore','PresentationFramework','UIAutomationClient','UIAutomationTypes','System.Runtime','System.Runtime.WindowsRuntime','System.Runtime.InteropServices.WindowsRuntime') | ForEach-Object {
    $assemblyName = $_
    foreach ($architecture in @('GAC_64','GAC_MSIL')) {
        $folder = Join-Path $env:WINDIR "Microsoft.NET\assembly\$architecture\$assemblyName"
        if (Test-Path -LiteralPath $folder) {
            $assembly = Get-ChildItem -LiteralPath $folder -Recurse -File -Filter "$assemblyName.dll" | Select-Object -First 1
            if ($assembly) {
                '/r:' + $assembly.FullName
                break
            }
        }
    }
}
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter 'Dashboard*.cs' | ForEach-Object FullName
$manifest = '/win32manifest:' + (Join-Path $PSScriptRoot 'dashboard.manifest')
$destination = $PSScriptRoot
if ($VideoFrameTest) {
    $destination = (New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot '..\bench\out\frames')).FullName
    $sources += (Join-Path $PSScriptRoot '..\bench\VideoFrames.cs'), '/main:SecondScreen.VideoFrames'
}
$output = '/out:' + (Join-Path $destination 'Man-hinh-phu.exe')
$metrics = '/resource:' + (Join-Path $ResourceFolder 'oracle_metrics.py') + ',OracleMetrics'
$service = '/resource:' + (Join-Path $ResourceFolder 'man-hinh-phu-vps.service') + ',OracleService'
$winMetrics = '/resource:' + (Join-Path $ResourceFolder 'windows_metrics.ps1') + ',WindowsMetrics'
$icon = Join-Path $ResourceFolder 'dashboard.ico'
$nativeIcon = '/win32icon:' + $icon
$appIcon = '/resource:' + $icon + ',DashboardIcon'
$coffeeQr = '/resource:' + (Join-Path $ResourceFolder 'coffee-vietqr.png') + ',CoffeeVietQR'
$notchLicense = '/resource:' + (Join-Path $ResourceFolder 'GhostyNav-LICENSE.txt') + ',GhostyNavLicense'
$wpfResourcePath = Join-Path $PSScriptRoot 'Man-hinh-phu.g.resources'
$fontFolder = Join-Path $ResourceFolder 'BeVietnamPro'
$fontResources = [System.Resources.ResourceWriter]::new($wpfResourcePath)
try {
    foreach ($name in 'BeVietnamPro-Regular.ttf', 'BeVietnamPro-SemiBold.ttf', 'OFL.txt') {
        $stream = [IO.File]::OpenRead((Join-Path $fontFolder $name))
        $fontResources.AddResource(('fonts/' + $name.ToLowerInvariant()), $stream, $true)
    }
} finally {
    $fontResources.Dispose()
}
$wpfResources = '/resource:' + $wpfResourcePath
$webViewAssemblies = @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll') | ForEach-Object {
    (Resolve-Path -LiteralPath (Join-Path $WebViewSdkFolder ('lib\net462\' + $_))).Path
}
$webViewReferences = $webViewAssemblies | ForEach-Object { '/r:' + $_ }
$kitMetadata = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\UnionMetadata'
$winmd = Get-ChildItem -LiteralPath $kitMetadata -Directory | Where-Object Name -Match '^\d+\.\d+\.\d+\.\d+$' |
    Sort-Object { [version]$_.Name } -Descending | ForEach-Object { Get-Item -LiteralPath (Join-Path $_.FullName 'Windows.winmd') -ErrorAction SilentlyContinue } |
    Select-Object -First 1
if (-not $winmd) { throw 'Windows SDK metadata not found: Windows.winmd' }
$winrtReference = '/r:' + $winmd.FullName
$qrDll = Join-Path $QrSdkFolder 'lib\net40\QRCoder.dll'
$dropResources = @(('/r:' + $qrDll), ('/resource:' + $qrDll + ',NotchQr'), ('/resource:' + (Join-Path $ResourceFolder 'NotchDrop.html') + ',DropPage'), ('/resource:' + (Join-Path $ResourceFolder 'QRCoder-LICENSE.txt') + ',QrLicense'))
& (Join-Path $framework 'csc.exe') @dropResources /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 $manifest $output $metrics $service $winMetrics $nativeIcon $appIcon $coffeeQr $notchLicense $wpfResources @references @webViewReferences $winrtReference @sources
if ($LASTEXITCODE -ne 0) { throw "C# build failed ($LASTEXITCODE)" }
$loader = Join-Path $WebViewSdkFolder 'runtimes\win-x64\native\WebView2Loader.dll'
foreach ($dependency in $webViewAssemblies + $loader) { Copy-Item -LiteralPath $dependency -Destination $destination -Force }
