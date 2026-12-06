; MechCtrl 安装脚本（Inno Setup 6）
; 用法：ISCC /DAppVersion=0.1.0 /DSourceDir=<publish 目录> /DOutputDir=<输出目录> installer.iss

#define AppName "MechCtrl"
#define AppExeName "MechCtrl.EcProbe.exe"

#ifndef AppVersion
  #define AppVersion "0.2.7"
#endif
#ifndef SourceDir
  #define SourceDir "."
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif

[Setup]
AppId={{A3F1C7D2-5E8B-4B6A-9D24-7C1E8F3A5B60}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=DSUK
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
OutputDir={#OutputDir}
OutputBaseFilename=MechCtrl-{#AppVersion}-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}
MinVersion=10.0.17763
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startupicon"; Description: "开机自动启动"; GroupDescription: "启动项"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\卸载 {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "pnputil.exe"; Parameters: "/add-driver ""{app}\driver\UWACPIDriver.inf"" /install"; Flags: runhidden; StatusMsg: "正在安装 EC 通信驱动(UWACPIDriver)..."; Check: DriverInfPresent
Filename: "schtasks.exe"; Parameters: "/Create /TN ""MechCtrl"" /TR ""\""{app}\{#AppExeName}\"" --minimized"" /SC ONLOGON /RL HIGHEST /F"; Flags: runhidden; Tasks: startupicon; StatusMsg: "正在创建开机自启计划任务…"
Filename: "schtasks.exe"; Parameters: "/Delete /TN ""MechCtrl"" /F"; Flags: runhidden; Tasks: not startupicon
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "schtasks.exe"; Parameters: "/Delete /TN ""MechCtrl"" /F"; Flags: runhidden; RunOnceId: "DeleteStartupTask"

[Code]
const
  DotnetUrl = 'https://dotnet.microsoft.com/download/dotnet/10.0';
  WinAppRuntimeUrl = 'https://aka.ms/windowsappsdk/1.8/latest/windowsappruntimeinstall-x64.exe';

function RunProbe(const Script: String): String;
var
  ResultCode: Integer;
  Report: String;
  Output: AnsiString;
begin
  Report := ExpandConstant('{tmp}\mechctrl-rt.txt');
  if FileExists(Report) then DeleteFile(Report);
  if not Exec('powershell.exe',
    '-NoProfile -ExecutionPolicy Bypass -Command "' + Script + ' | Out-File -Encoding ascii -FilePath ''' + Report + '''"',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := '';
    exit;
  end;
  if FileExists(Report) and LoadStringFromFile(Report, Output) then
    Result := Trim(String(Output))
  else
    Result := '';
end;

function DriverInfPresent: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\driver\UWACPIDriver.inf'));
end;

function HasDotnet10(): Boolean;
begin
  Result := Pos('10.', RunProbe('(dotnet --list-runtimes | Select-String ''Microsoft.WindowsDesktop.App 10\.'' | Select-Object -First 1)')) > 0;
end;

function HasWindowsAppRuntime(): Boolean;
begin
  Result := RunProbe('$(if (Get-AppxPackage Microsoft.WindowsAppRuntime.1.8 -ErrorAction SilentlyContinue) { ''FOUND'' } else { ''MISSING'' })') = 'FOUND';
end;

function InitializeSetup(): Boolean;
var
  Missing: String;
begin
  Missing := '';
  if not HasDotnet10() then
    Missing := Missing + '  - .NET 桌面运行时 10.0（x64）：' + DotnetUrl + #13#10;
  if not HasWindowsAppRuntime() then
    Missing := Missing + '  - Windows App Runtime 1.8（x64）：' + WinAppRuntimeUrl + #13#10;

  if Missing <> '' then
  begin
    if MsgBox('检测到缺少以下运行环境，MechCtrl 需要它们才能启动（均须为 x64）：' + #13#10#13#10 +
              Missing + #13#10 +
              '是否仍要继续安装？（可稍后自行安装上述运行环境）',
              mbConfirmation, MB_YESNO) = IDNO then
    begin
      Result := False;
      exit;
    end;
  end;
  Result := True;
end;
