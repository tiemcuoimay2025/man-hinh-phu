Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!define APP "Màn hình phụ"
!define MAIN "Man-hinh-phu.exe"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\ManHinhPhu.MinhTamDoan"
!define WEBKEY "Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
!define DOCS "..\outputs\Man-hinh-phu-Native"
Name "${APP}"
OutFile "..\outputs\Man-hinh-phu-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\ManHinhPhu"
InstallDirRegKey HKCU "${ARP}" "InstallLocation"
RequestExecutionLevel user
ManifestDPIAware true
ManifestSupportedOS all
SetCompressor /SOLID lzma
SetCompressorDictSize 8
SetDatablockOptimize on
CRCCheck force
BrandingText "Minh Tâm Đoàn"
Caption "Cài đặt Màn hình phụ"
UninstallCaption "Gỡ Màn hình phụ"
!define VERSION "1.1.11"
VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1066 "ProductName" "${APP}"
VIAddVersionKey /LANG=1066 "FileDescription" "Cài đặt Màn hình phụ cho Windows x64"
VIAddVersionKey /LANG=1066 "CompanyName" "Minh Tâm Đoàn"
VIAddVersionKey /LANG=1066 "LegalCopyright" "© Minh Tâm Đoàn"
VIAddVersionKey /LANG=1066 "FileVersion" "${VERSION}.0"
VIAddVersionKey /LANG=1066 "ProductVersion" "${VERSION}"
Var WebInfo

!define MUI_ICON "legacy\resources\dashboard.ico"
!define MUI_UNICON "legacy\resources\dashboard.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "setup-brand.bmp"
!define MUI_WELCOMEFINISHPAGE_BITMAP_STRETCH FitControl
!define MUI_WELCOMEPAGE_TITLE "Cài đặt Màn hình phụ"
!define MUI_WELCOMEPAGE_TEXT "Theo dõi máy tính, thời tiết và hạn mức AI. Nghe nhạc, tập trung với Pomodoro và chia sẻ tệp qua mạng LAN bằng Notch Drop.$\r$\n$\r$\nỨng dụng sẽ được cài cho tài khoản Windows hiện tại và thêm vào menu Bắt đầu.$\r$\n$\r$\n$WebInfo"
!define MUI_WELCOMEPAGE_NEXTBUTTON "Cài đặt"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "Đã cài Màn hình phụ"
!define MUI_FINISHPAGE_TEXT "Hướng dẫn sẽ hiện khi bạn mở ứng dụng lần đầu. Nhấn F1 hoặc vào Cài đặt → Hướng dẫn để xem lại.$\r$\n$\r$\nĐể gửi tệp, kéo tệp lên Notch hoặc bấm mũi tên xuống trên Notch.$\r$\n$\r$\nMuốn thoát hẳn, nhấp phải biểu tượng cạnh đồng hồ Windows và chọn Thoát."
!define MUI_FINISHPAGE_RUN "$INSTDIR\${MAIN}"
!define MUI_FINISHPAGE_RUN_TEXT "Mở Màn hình phụ"
!define MUI_FINISHPAGE_SHOWREADME
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Tạo lối tắt trên màn hình nền"
!define MUI_FINISHPAGE_SHOWREADME_NOTCHECKED
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION DesktopLink
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Vietnamese"

Function .onInit
  SetShellVarContext current
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastBuild} 19041
    MessageBox MB_ICONSTOP|MB_OK "Cần Windows 10 phiên bản 2004 trở lên hoặc Windows 11, bản 64 bit." /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 528040
    MessageBox MB_ICONEXCLAMATION|MB_YESNO "Máy cần .NET Framework 4.8. Mở trang tải của Microsoft? Sau khi cài, chạy lại bộ cài này." /SD IDNO IDNO +2
    ExecShell "open" "https://dotnet.microsoft.com/download/dotnet-framework/net48"
    SetErrorLevel 3
    Abort
  ${EndIf}
  ReadRegStr $0 HKLM "${WEBKEY}" "pv"
  ${If} $0 == ""
  ${OrIf} $0 == "0.0.0.0"
    ReadRegStr $0 HKCU "${WEBKEY}" "pv"
  ${EndIf}
  ${If} $0 == ""
  ${OrIf} $0 == "0.0.0.0"
    StrCpy $WebInfo "Để nghe YouTube, cài thêm Microsoft Edge WebView2. Bạn có thể tải từ mục Hướng dẫn trong ứng dụng."
  ${Else}
    StrCpy $WebInfo "Bạn có thể dùng ngay các chỉ số máy tính. Các kết nối tài khoản và VPS là tùy chọn."
  ${EndIf}
FunctionEnd

Function DesktopLink
  IfFileExists "$DESKTOP\${APP}.lnk" done
  CreateShortcut "$DESKTOP\${APP}.lnk" "$INSTDIR\${MAIN}"
  IfErrors done
  WriteRegDWORD HKCU "${ARP}" "DesktopLink" 1
  done:
FunctionEnd

!macro CheckBusy
  IfFileExists "$INSTDIR\${MAIN}" 0 available
  retry:
  ClearErrors
  FileOpen $0 "$INSTDIR\${MAIN}" a
  IfErrors busy
  FileClose $0
  Goto available
  busy:
  MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Hãy nhấp phải biểu tượng Màn hình phụ cạnh đồng hồ Windows, chọn Thoát rồi bấm Thử lại." /SD IDCANCEL IDRETRY retry
  SetErrorLevel 4
  Abort
  available:
!macroend

Section "Màn hình phụ"
  ; Another portable copy can hold the app mutex without locking the install directory.
  checkRunning:
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\ManHinhPhuDashboard") p.r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Màn hình phụ đang chạy. Hãy lưu thay đổi, nhấp phải biểu tượng ứng dụng cạnh đồng hồ, chọn Thoát rồi bấm Thử lại để cập nhật." /SD IDCANCEL IDRETRY checkRunning
    SetErrorLevel 4
    Abort
  ${EndIf}
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\ManHinhPhuRustSlint") p.r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Chọn Thoát từ khay hệ thống của Màn hình phụ Native rồi bấm Thử lại." /SD IDCANCEL IDRETRY checkRunning
    SetErrorLevel 4
    Abort
  ${EndIf}
  !insertmacro CheckBusy
  SetOutPath "$INSTDIR"
  SetOverwrite on
  File /oname=Man-hinh-phu.exe "${DOCS}\Man-hinh-phu-Native.exe"
  File "${DOCS}\Huong-dan.md"
  File "Ket-noi-Claude.cmd"
  File "Ket-noi-VPS.cmd"
  File "legacy\resources\oracle_metrics.py"
  File "legacy\resources\man-hinh-phu-vps.service"
  SetOutPath "$INSTDIR\components"
  File "${DOCS}\components\Man-hinh-phu.exe"
  File "${DOCS}\components\Microsoft.Web.WebView2.Core.dll"
  File "${DOCS}\components\Microsoft.Web.WebView2.Wpf.dll"
  File "${DOCS}\components\WebView2Loader.dll"
  SetOutPath "$INSTDIR\licenses"
  File "${DOCS}\licenses\*.txt"
  File "${DOCS}\licenses\Slint.md"
  File /oname=NSIS-LICENSE.txt "${NSISDIR}\..\LICENSE"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "${ARP}" "DisplayName" "${APP}"
  WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${ARP}" "Publisher" "Minh Tâm Đoàn"
  WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\${MAIN},0"
  WriteRegStr HKCU "${ARP}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegDWORD HKCU "${ARP}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKCU "${ARP}" "EstimatedSize" "$0"
  IfFileExists "$SMPROGRAMS\${APP}.lnk" done
  CreateShortcut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${MAIN}"
  IfErrors done
  WriteRegDWORD HKCU "${ARP}" "MenuLink" 1
  done:
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  ReadRegStr $0 HKCU "${ARP}" "InstallLocation"
  StrCmp $0 "$INSTDIR" +3
  SetErrorLevel 5
  Abort
  !insertmacro CheckBusy
  IfFileExists "$INSTDIR\${MAIN}" 0 +2
  ExecWait '"$INSTDIR\components\Man-hinh-phu.exe" --remove-owned-startup'
  ReadRegDWORD $0 HKCU "${ARP}" "DesktopLink"
  StrCmp $0 1 0 +2
  Delete "$DESKTOP\${APP}.lnk"
  ReadRegDWORD $0 HKCU "${ARP}" "MenuLink"
  StrCmp $0 1 0 +2
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$INSTDIR\Man-hinh-phu.exe"
  Delete "$INSTDIR\components\Man-hinh-phu.exe"
  Delete "$INSTDIR\components\Microsoft.Web.WebView2.Core.dll"
  Delete "$INSTDIR\components\Microsoft.Web.WebView2.Wpf.dll"
  Delete "$INSTDIR\components\WebView2Loader.dll"
  RMDir "$INSTDIR\components"
  Delete "$INSTDIR\licenses\BeVietnamPro-OFL.txt"
  Delete "$INSTDIR\licenses\GhostyNav-LICENSE.txt"
  Delete "$INSTDIR\licenses\PUW-Notch-LICENSE.txt"
  Delete "$INSTDIR\licenses\Softbuffer-LICENSE.txt"
  Delete "$INSTDIR\licenses\QRCoder-LICENSE.txt"
  Delete "$INSTDIR\licenses\WebView2-LICENSE.txt"
  Delete "$INSTDIR\licenses\NSIS-LICENSE.txt"
  Delete "$INSTDIR\licenses\Slint.md"
  RMDir "$INSTDIR\licenses"
  Delete "$INSTDIR\Huong-dan.md"
  Delete "$INSTDIR\Ket-noi-Claude.cmd"
  Delete "$INSTDIR\Ket-noi-VPS.cmd"
  Delete "$INSTDIR\oracle_metrics.py"
  Delete "$INSTDIR\man-hinh-phu-vps.service"
  Delete "$INSTDIR\Uninstall.exe"
  SetOutPath "$TEMP"
  RMDir "$INSTDIR"
  DeleteRegKey HKCU "${ARP}"
SectionEnd
