; Установщик SiteAccess. Собирается скриптом installer\build.ps1 (он передаёт AppVersion, PublishDir и RuntimeFile).

#ifndef AppVersion
  #error Запускайте сборку через installer\build.ps1
#endif

#define AppName "SiteAccess"
#define AppExe "SiteWidget.exe"
; имя значения в HKCU\...\Run совпадает с тем, что использует само приложение (Settings.cs, Autostart)
#define RunValue "SiteWidget"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={{6C1E3B7A-52D4-4E0B-9C7F-2A8D5F41B9E3}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=anomal3
AppPublisherURL=https://github.com/anomal3/SiteAccess
AppSupportURL=https://github.com/anomal3/SiteAccess/issues
; ставим для текущего пользователя, без прав администратора (права попросит только установщик .NET)
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
AppMutex=SiteWidget.SingleInstance.7F3A
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=output
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.AutostartTask=Разрешить автозапуск программы вместе с Windows
english.AutostartTask=Start the program automatically with Windows
russian.AutostartGroup=Автозапуск:
english.AutostartGroup=Autostart:
russian.RuntimeMemo=Будет установлен компонент:%n      .NET 9 Desktop Runtime (x64)
english.RuntimeMemo=Required component to be installed:%n      .NET 9 Desktop Runtime (x64)
russian.RuntimePrompt=Для работы программы нужен .NET 9 Desktop Runtime, на этом компьютере его нет.%n%nСейчас откроется его установщик: нажмите в нём «Установить», дождитесь окончания и закройте окно. После этого установка SiteAccess продолжится.
english.RuntimePrompt=The program needs the .NET 9 Desktop Runtime, which is not installed.%n%nIts installer will open now: click Install, wait until it finishes and close it. SiteAccess setup will then continue.
russian.RuntimeWaiting=Установка .NET 9 Desktop Runtime…
english.RuntimeWaiting=Installing the .NET 9 Desktop Runtime…
russian.RuntimeFailed=.NET 9 Desktop Runtime не установлен, поэтому установка не может продолжиться. Нажмите «Назад» и «Установить», чтобы повторить.
english.RuntimeFailed=The .NET 9 Desktop Runtime was not installed, so setup cannot continue. Click Back and then Install to try again.

[Tasks]
Name: "autostart"; Description: "{cm:AutostartTask}"; GroupDescription: "{cm:AutostartGroup}"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
; установщик .NET лежит внутри нашего и распаковывается только при необходимости
Source: "redist\{#RuntimeFile}"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Registry]
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#RunValue}"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart
Root: HKCU; Subkey: "{#RunKey}"; ValueType: none; ValueName: "{#RunValue}"; Flags: deletevalue; Tasks: not autostart
; при удалении убираем автозапуск, даже если его включили позже из самой программы
Root: HKCU; Subkey: "{#RunKey}"; ValueType: none; ValueName: "{#RunValue}"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  RestartRequired: Boolean;

// приложению нужен именно 9.x: более новые .NET (10, 11) сами по себе его не запустят
function IsDesktopRuntimeInstalled: Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\9.*'), Found) then
  try
    repeat
      // папки предварительных версий (9.0.0-rc.1) не подходят
      if (Found.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) and (Pos('-', Found.Name) = 0) then
        Result := True;
    until not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoDirInfo;
  if MemoTasksInfo <> '' then
    Result := Result + NewLine + NewLine + MemoTasksInfo;
  if not IsDesktopRuntimeInstalled then
    Result := Result + NewLine + NewLine + CustomMessage('RuntimeMemo');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Params: String;
  Code: Integer;
begin
  Result := '';
  if IsDesktopRuntimeInstalled then
    Exit;

  SuppressibleMsgBox(CustomMessage('RuntimePrompt'), mbInformation, MB_OK, IDOK);
  ExtractTemporaryFile('{#RuntimeFile}');

  if WizardSilent then
    Params := '/install /quiet /norestart'
  else
    Params := '/install /norestart';

  WizardForm.PreparingLabel.Caption := CustomMessage('RuntimeWaiting');
  WizardForm.PreparingLabel.Visible := True;
  // ShellExec, а не Exec: установщик .NET сам запрашивает права администратора
  if ShellExec('', ExpandConstant('{tmp}\{#RuntimeFile}'), Params, '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then
    RestartRequired := Code = 3010;
  WizardForm.PreparingLabel.Visible := False;

  if not IsDesktopRuntimeInstalled then
    Result := CustomMessage('RuntimeFailed');
end;

function NeedRestart: Boolean;
begin
  Result := RestartRequired;
end;
