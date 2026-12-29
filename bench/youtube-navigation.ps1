$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
$bin=(Resolve-Path "$PSScriptRoot/../bundle/components").Path
$out="$PSScriptRoot/out"
$env:WEBVIEW2_USER_DATA_FOLDER=Join-Path $out 'youtube-navigation-test'
$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS='--mute-audio'
$null=New-Item -ItemType Directory -Force $env:WEBVIEW2_USER_DATA_FOLDER
foreach($file in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','Man-hinh-phu.exe'){
 $asm=[Reflection.Assembly]::LoadFrom((Join-Path $bin $file))
}
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
function Field($object,$name){$object.GetType().GetField($name,$flags).GetValue($object)}
function Pump{
 $frame=[Windows.Threading.DispatcherFrame]::new()
 $tick=[Windows.Threading.DispatcherTimer]::new()
 $tick.Interval=[TimeSpan]::FromMilliseconds(85)
 $tick.add_Tick({$tick.Stop();$frame.Continue=$false})
 $tick.Start();[Windows.Threading.Dispatcher]::PushFrame($frame)
}
function WaitReady($test,$label){
 $watch=[Diagnostics.Stopwatch]::StartNew()
 do{Pump;if(&$test){"PASS $label";return}}while($watch.Elapsed.TotalSeconds -lt 18)
 throw "Timeout $label"
}
function ShowOffscreen($win){
 $win.ShowInTaskbar=$false;$win.ShowActivated=$false;$win.WindowStartupLocation='Manual'
 $win.Left=-15000;$win.Top=-15000
 $win.add_PreviewGotKeyboardFocus({param($sender,$e) $e.Handled=$true})
 $win.Show();$win.UpdateLayout()
}
function Buttons($node){
 if($node -is [Windows.Controls.Button]){$node;return}
 for($j=0;$j -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($node);$j++){
   Buttons ([Windows.Media.VisualTreeHelper]::GetChild($node,$j))
 }
}
function FindButton($win,$text){
 $matches=@(Buttons $win | Where-Object {$_.Content -eq $text -and $_.IsVisible})
 if($matches.Count -ne 1 -or $matches[0].ActualWidth -lt 53){throw "Missing or clipped $text"}
 return $matches[0]
}
function ClickButton($button){
 $button.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent));Pump
}
function SaveView($visual,$name){
 $visual.UpdateLayout()
 $bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new([int]$visual.ActualWidth,[int]$visual.ActualHeight,96,96,[Windows.Media.PixelFormats]::Pbgra32)
 $bmp.Render($visual)
 $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
 $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
 $stream=[IO.File]::Create("$out/$name.png")
 try{$encoder.Save($stream)}finally{$stream.Dispose()}
}
$qt=$asm.GetType('SecondScreen.QuickMusic')
$yt=$asm.GetType('SecondScreen.YouTubeSearchWindow')
$profile=$asm.GetType('SecondScreen.YouTubeProfile')
$remember=$profile.GetMethod('RememberAccount',[Reflection.BindingFlags]'NonPublic,Static')
$remember.Invoke($null,@($false))
$shelf=[Activator]::CreateInstance($asm.GetType('SecondScreen.MusicShelf'))
$script:selected='none'
$script:account=$false
$cb=[Action[string]]{param($value) $script:selected=$value}
function OpenQuick{
 $script:quick=[Activator]::CreateInstance($qt,@($shelf,$null,$cb))
 $qt.GetEvent('AccountRequested',$flags).GetAddMethod($true).Invoke($quick,@([Action]{$script:account=$true}))
 ShowOffscreen $quick
 $quick.Begin('',$false)
 1..4|ForEach-Object{Pump}
}
try{
 OpenQuick
 SaveView $quick.Content 'library117'
 $null=FindButton $quick 'Đăng nhập'
 ClickButton (FindButton $quick 'Trang chủ')
 if($script:selected -ne ''){throw 'Home action failed'}
 OpenQuick
 ClickButton (FindButton $quick 'Đăng nhập')
 if(!$script:account){throw 'Account action failed'}
 $remember.Invoke($null,@($true))
 OpenQuick
 $null=FindButton $quick 'Tài khoản'
 $quick.Close()
 $remember.Invoke($null,@($false))
 if($profile.GetField('environment',[Reflection.BindingFlags]'NonPublic,Static').GetValue($null)){throw 'Quick search started WebView2'}
 'PASS quick guest, home, account label and lazy WebView2'
 $web=[Activator]::CreateInstance($yt,@('',$cb))
 $yt.GetMethod('ShowLibrary',$flags).Invoke($web,$null)
 ShowOffscreen $web
 $view=Field $web results
 WaitReady {$view.CoreWebView2 -and $view.CoreWebView2.Source -like 'https://www.youtube.com/feed/you*'} 'library'
 if($view.CoreWebView2.Profile.ProfilePath -notlike "$env:WEBVIEW2_USER_DATA_FOLDER*"){throw 'Non-test profile'}
 $null=FindButton $web 'Đăng nhập'
 ClickButton (FindButton $web 'Trang chủ')
 WaitReady {$view.CoreWebView2.Source -eq 'https://www.youtube.com/'} 'YouTube home'
 ClickButton (FindButton $web 'Đăng nhập')
 WaitReady {([uri]$view.CoreWebView2.Source).Host -eq 'accounts.google.com'} 'Google sign-in navigation'
 ClickButton (FindButton $web 'Trang chủ')
 WaitReady {$view.CoreWebView2.Source -eq 'https://www.youtube.com/' -and (Field $web login).IsEnabled} 'return to Home'
}finally{
 if($quick -and $quick.IsVisible){$quick.Close()}
 if($web){$web.Close()}
}
