#ifndef RuntimeDir
  #error Build with BuildInstaller.ps1
#endif
#ifndef ProductVersion
  #error Missing ProductVersion
#endif
#ifndef RepositoryUrl
  #error Missing RepositoryUrl
#endif
#ifndef InstallerBaseName
  #error Missing InstallerBaseName
#endif
#define UninstallWizardFlags "/SILENT /DESKPETUNINSTALLUI /DESKPETUNINSTALLCONFIRM"
#define DeskPetAppMutex "Local\Dafeiyu.DeskPet.Installation"

[Setup]
AppId={{3B63C162-076E-4B2F-BDCC-2572664875A9}
AppName=桌面伙伴
AppVersion={#ProductVersion}
AppPublisher=彧晟Eason
AppPublisherURL={#RepositoryUrl}
AppSupportURL={#RepositoryUrl}/issues
AppUpdatesURL={#RepositoryUrl}/releases/latest
DefaultDirName={localappdata}\Programs\EbaoDeskPet
UsePreviousAppDir=yes
DisableDirPage=no
DefaultGroupName=桌面伙伴
UsePreviousGroup=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible and not arm64
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
AppMutex={#DeskPetAppMutex}
CloseApplications=no
RestartApplications=no
OutputDir={#OutputDir}
OutputBaseFilename={#InstallerBaseName}
SetupIconFile=..\assets\pet.ico
UninstallDisplayIcon={app}\桌面伙伴.exe
UninstallDisplayName=桌面伙伴
VersionInfoVersion={#AssemblyVersion}
VersionInfoProductName=桌面伙伴
VersionInfoDescription=桌面伙伴安装程序
VersionInfoCompany=彧晟Eason
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
DisableWelcomePage=yes
DisableReadyPage=yes
Uninstallable=yes
#ifdef DeskPetSignedBuild
SignTool=DeskPetPublisher
SignedUninstaller=yes
SignedUninstallerDir={#SignedUninstallersDir}
#endif

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："; Flags: unchecked

[Files]
#include RuntimeFiles
; InitializeWizard extracts these before the window is shown. Keep their
; storage separate from the large runtime payload preceding them. PNG is already
; compressed: store these small UI assets directly for immediate random access.
Source: "assets\*.png"; Flags: dontcopy solidbreak nocompression
Source: "..\assets\deskpet-logo.png"; Flags: dontcopy solidbreak nocompression
; The uninstaller reads these before Inno removes the installed files.
Source: "assets\e-bao-panel.png"; DestDir: "{app}\uninstall-ui"; Flags: ignoreversion solidbreak nocompression
Source: "..\assets\deskpet-logo.png"; DestDir: "{app}\uninstall-ui"; Flags: ignoreversion nocompression

[InstallDelete]
Type: files; Name: "{app}\大肥鱼桌宠.exe"
Type: files; Name: "{app}\大肥鱼桌宠.exe.config"

[Icons]
Name: "{group}\桌面伙伴"; Filename: "{app}\桌面伙伴.exe"; WorkingDir: "{app}"
Name: "{group}\卸载桌面伙伴"; Filename: "{uninstallexe}"; Parameters: "{#UninstallWizardFlags}"
Name: "{autodesktop}\桌面伙伴"; Filename: "{app}\桌面伙伴.exe"; WorkingDir: "{app}"; Tasks: desktopicon; Check: CreateSilentDesktopIcon; Flags: uninsneveruninstall

[Code]
var
  PreviousIconGroup: String;
  RetiredPaths: TStringList;
  RetiredSuccess: Boolean;

#include "VersionGuard.iss"
#include "UnicodeShortcut.iss"
#include "FinishOptions.iss"
#include "InstallerUi.iss"
#include "RetireRuntime.iss"
#include "UninstallUi.iss"
#include "RunningApp.iss"
#include "InstallerDownloads.iss"

procedure InitializeWizard;
begin
  InitializeInstallerUi;
end;

procedure RemoveLegacyShortcut(Path, Target: String);
var Shortcut: TUnicodeShortcut;
begin
  if ReadUnicodeShortcut(Path, Shortcut) then
    if CompareText(Shortcut.Target, Target) = 0 then DeleteFile(Path);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  RegisteredCommand, LegacyCommand, NewCommand: String;
begin
  if CurStep = ssInstall then begin
    WasInstalled := FileExists(ExpandConstant('{app}\桌面伙伴.exe')) or FileExists(ExpandConstant('{app}\大肥鱼桌宠.exe'));
    RetireKnownFiles;
    RegQueryStringValue(HKCU, UninstallRegistryKey, 'Inno Setup: Icon Group', PreviousIconGroup);
  end;
  if CurStep = ssPostInstall then
  begin
    RegisterUninstallWizard;
    LegacyCommand := '"' + ExpandConstant('{app}\大肥鱼桌宠.exe') + '" --startup';
    NewCommand := '"' + ExpandConstant('{app}\桌面伙伴.exe') + '" --startup';
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DafeiyuDeskPet', RegisteredCommand) then
      if CompareText(RegisteredCommand, LegacyCommand) = 0 then
        RegWriteStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DafeiyuDeskPet', NewCommand);
    RemoveLegacyShortcut(ExpandConstant('{userprograms}\大肥鱼桌面伙伴\大肥鱼桌面伙伴.lnk'), ExpandConstant('{app}\大肥鱼桌宠.exe'));
    RemoveLegacyShortcut(ExpandConstant('{userprograms}\大肥鱼桌面伙伴\卸载大肥鱼桌面伙伴.lnk'), ExpandConstant('{app}\unins000.exe'));
    RemoveLegacyShortcut(ExpandConstant('{autodesktop}\大肥鱼桌面伙伴.lnk'), ExpandConstant('{app}\大肥鱼桌宠.exe'));
    if PreviousIconGroup <> '' then
    begin
      RemoveLegacyShortcut(AddBackslash(ExpandConstant('{userprograms}')) + AddBackslash(PreviousIconGroup) + '大肥鱼桌面伙伴.lnk', ExpandConstant('{app}\大肥鱼桌宠.exe'));
      RemoveLegacyShortcut(AddBackslash(ExpandConstant('{userprograms}')) + AddBackslash(PreviousIconGroup) + '卸载大肥鱼桌面伙伴.lnk', ExpandConstant('{app}\unins000.exe'));
    end;
    RetiredSuccess := True;
    InstallSelectedDownloads;
  end;
end;

function InitializeSetup(): Boolean;
begin
  RetiredPaths := TStringList.Create;
  Result := IsDotNetInstalled(net48, 0);
  if not Result then
    SuppressibleMsgBox('请先安装 Microsoft .NET Framework 4.8 或更新版本，再运行此安装包。', mbError, MB_OK, IDOK)
  else Result := AllowSetupWithRunningApp;
end;

function InitializeUninstall: Boolean;
begin
  Result := InitializeUninstallWizard;
  if Result then Result := PreserveCustomDesktopLink;
end;

procedure DeinitializeUninstall;
begin
  try
    CleanupCustomDesktopLinkBackup;
  finally
    DestroyUninstallWizard;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  RegisteredCommand, ExpectedCommand: String;
begin
  if CurUninstallStep = usPostUninstall then RestoreCustomDesktopLink;
  if CurUninstallStep = usDone then ShowUninstallCompletion;
  if CurUninstallStep = usUninstall then
  begin
    if OwnedDesktopLink then DeleteFile(DesktopLink);
    ExpectedCommand := '"' + ExpandConstant('{app}\桌面伙伴.exe') + '" --startup';
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DafeiyuDeskPet', RegisteredCommand) then
      if CompareText(RegisteredCommand, ExpectedCommand) = 0 then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DafeiyuDeskPet');
  end;
end;
