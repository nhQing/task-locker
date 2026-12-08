; Bộ cài TaskLocker (Inno Setup 6).
; Build: chạy build\publish.ps1 — script tự publish rồi gọi ISCC với /DAppVersion và /DSourceDir.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\app"
#endif

[Setup]
AppId={{6E1B4C2A-7F3C-4E9A-9B1D-2A9E7F3C2A9E}
AppName=TaskLocker
AppVersion={#AppVersion}
AppVerName=TaskLocker {#AppVersion}
AppPublisher=TaskLocker
DefaultDirName={localappdata}\Programs\TaskLocker
DefaultGroupName=TaskLocker
DisableProgramGroupPage=yes
; Cài cho người dùng hiện tại — không cần quyền Admin.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\publish
OutputBaseFilename=TaskLocker-Setup-{#AppVersion}
SetupIconFile=..\src\TaskLocker.App\Assets\TaskLocker.ico
UninstallDisplayIcon={app}\TaskLocker.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Không cho cài/gỡ khi TaskLocker đang chạy (trùng tên mutex single-instance của app).
AppMutex=Local\TaskLocker.Instance.7F3C2A9E
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Khởi động cùng Windows (chạy ngầm ở khay hệ thống)"; GroupDescription: "Tùy chọn:"
Name: "desktopicon"; Description: "Tạo biểu tượng trên Desktop"; GroupDescription: "Tùy chọn:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\TaskLocker"; Filename: "{app}\TaskLocker.exe"
Name: "{autodesktop}\TaskLocker"; Filename: "{app}\TaskLocker.exe"; Tasks: desktopicon

[Registry]
; Cùng khóa mà AppController/AutoStartManager dùng → bật/tắt trong app vẫn đồng bộ.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TaskLocker"; \
    ValueData: """{app}\TaskLocker.exe"" --tray"; Tasks: autostart; Flags: uninsdeletevalue

[UninstallDelete]
; Cấu hình người dùng (%AppData%\TaskLocker) được GIỮ LẠI khi gỡ — cài lại không mất danh sách khóa.

[Run]
Filename: "{app}\TaskLocker.exe"; Description: "Mở TaskLocker ngay"; Flags: nowait postinstall skipifsilent

[Code]
// Gỡ cài đặt: xoá mục khởi động kể cả khi người dùng bật nó từ trong app (không qua task "autostart").
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'TaskLocker');
end;
