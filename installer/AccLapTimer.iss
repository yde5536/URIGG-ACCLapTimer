; URIGG 랩노트 설치 파일 (Inno Setup 6)
; 직접 컴파일하지 말고 scripts\build-installer.ps1 을 쓰세요: 앱을 먼저 게시(publish)하고 버전을 넘겨 줍니다.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\build\publish"
#endif

#define AppName "URIGG 랩노트"
; 1.12.3까지 쓰던 이름. 업데이트할 때 옛 바로 가기를 지우는 데만 쓴다
#define OldName "ACC 랩타임 기록기"
#define AppExe "AccLapTimer.exe"

[Setup]
; AppId는 업데이트·제거 때 같은 프로그램으로 알아보는 값이라 바꾸면 안 된다
AppId={{6F3C2A1E-8B4D-4E7A-9C1F-ACC1A9713E01}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=URIGG
AppPublisherURL=https://github.com/yde5536/URIGG-ACCLapTimer
AppSupportURL=https://github.com/yde5536/URIGG-ACCLapTimer/issues
AppUpdatesURL=https://github.com/yde5536/URIGG-ACCLapTimer/releases
; 관리자 권한 없이 현재 사용자에게 설치 (자동 실행도 사용자 Run 키를 쓴다)
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\AccLapTimer
DisableProgramGroupPage=yes
DefaultGroupName={#AppName}
; 예전 이름의 시작 메뉴 폴더를 이어 쓰지 않게 한다
UsePreviousGroup=no
OutputDir=..\build
OutputBaseFilename=AccLapTimer_{#AppVersion}_x64-setup
SetupIconFile=..\AccLapTimer\AccLapTimer.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 실행 중이면 닫고 덮어쓴다 (업데이트 설치)
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕화면에 바로 가기 만들기"; GroupDescription: "추가 작업:"

[InstallDelete]
Type: files; Name: "{autoprograms}\{#OldName}\{#OldName}.lnk"
Type: dirifempty; Name: "{autoprograms}\{#OldName}"
Type: files; Name: "{autodesktop}\{#OldName}.lnk"; Tasks: desktopicon

[Files]
Source: "{#PublishDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
; 이미 있으면 그대로 둔다: 지우고 새로 만들면 Windows가 새 아이콘으로 보고 바탕화면 왼쪽 위로 옮긴다
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon; Check: NoDesktopIcon

[Code]
function NoDesktopIcon: Boolean;
begin
  Result := not FileExists(ExpandConstant('{autodesktop}\{#AppName}.lnk'));
end;

[Registry]
; 앱 설정에서 켠 "Windows 시작 시 자동 실행"을 제거할 때 함께 지운다 (값을 새로 만들지는 않는다)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "AccLapTimer"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "{#AppName} 실행"; Flags: nowait postinstall skipifsilent
; 앱 안에서 자동 업데이트할 때는 조용히(/SILENT) 설치되므로, 끝나면 새 버전을 바로 다시 띄운다
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: WizardSilent

[UninstallRun]
; Claude 앱에 연결해 두었으면 그 연결도 지운다 (다른 연결은 그대로 둔다)
Filename: "{app}\{#AppExe}"; Parameters: "--claude-unlink"; Flags: runhidden waituntilterminated; RunOnceId: "ClaudeUnlink"

[UninstallDelete]
; Claude 앱이 쓰도록 복사해 둔 실행 파일
Type: filesandordirs; Name: "{localappdata}\AccLapTimer\Claude"

; 랩 기록(문서\ACC 랩타임 기록기\laps.db)과 설정(%APPDATA%\AccLapTimer)은 제거해도 남긴다.
; 다시 설치하면 기록을 그대로 이어 쓸 수 있게 하려고.
