var
  RunningAppPath, RunningLegacyPath: String;
  RunningAppHandle: THandle;
  RunningAppWindow: HWND;
  RunningAppPid: LongWord;

function EnumRunningWindows(Callback, Data: LongWord): Boolean;
  external 'EnumWindows@user32.dll stdcall';
function RunningWindowTitle(Window: HWND; Buffer: String; Capacity: Integer): Integer;
  external 'GetWindowTextW@user32.dll stdcall';
function RunningWindowThread(Window: HWND; var ProcessId: LongWord): LongWord;
  external 'GetWindowThreadProcessId@user32.dll stdcall';
function RunningWindowMarker(Window: HWND; Name: String): THandle;
  external 'GetPropW@user32.dll stdcall';
function OpenRunningApp(Access: LongWord; Inherit: Boolean; ProcessId: LongWord): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function RunningImagePath(Handle: THandle; Flags: LongWord; Buffer: String; var Capacity: LongWord): Boolean;
  external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function PostRunningClose(Window: HWND; Msg, WParam, LParam: LongWord): Boolean;
  external 'PostMessageW@user32.dll stdcall';
function WaitForRunningExit(Handle: THandle; Milliseconds: LongWord): LongWord;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseRunningHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function IsDeskPetWindow(Window: HWND): Boolean;
var Title: String; EndOfPrefix, Count: Integer;
begin
  Result := True;
  if RunningWindowMarker(Window, 'DeskPet.Installer.MainWindow') <> 0 then Exit;

  { Older installed releases expose the localized pet title but no window marker. }
  Title := StringOfChar(#0, 280);
  Count := RunningWindowTitle(Window, Title, Length(Title));
  SetLength(Title, Count);
  EndOfPrefix := Pos(' · ', Title);
  if EndOfPrefix = 0 then EndOfPrefix := Pos('・', Title);
  if EndOfPrefix > 0 then
    Result := Pos('|' + Copy(Title, 1, EndOfPrefix-1) + '|',
      '|桌面伙伴|桌面夥伴|大肥鱼桌宠|Desktop companion|Desktopbegleiter|Compañía de escritorio|Compagnon de bureau|Teman desktop|डेस्कटॉप साथी|Compañero de escritorio|Compagno desktop|デスクトップコンパニオン|DeskPet|Companhia de desktop|') > 0
  else Result := False;
end;

function FindRunningDeskPet(Window: HWND; Data: LongWord): Boolean;
var Candidate: THandle; ProcessId, Count: LongWord; Path: String;
begin
  Result := True;
  if not IsDeskPetWindow(Window) then Exit;
  if RunningWindowThread(Window, ProcessId) = 0 then Exit;
  Candidate := OpenRunningApp($00101000, False, ProcessId); { SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION }
  if Candidate = 0 then Exit;
  Count := 32768;
  Path := StringOfChar(#0, Count);
  if RunningImagePath(Candidate, 0, Path, Count) then begin
    SetLength(Path, Count);
    if (CompareText(Path, RunningAppPath) = 0) or (CompareText(Path, RunningLegacyPath) = 0) then begin
      RunningAppHandle := Candidate;
      RunningAppWindow := Window;
      RunningAppPid := ProcessId;
      Result := False;
      Exit;
    end;
  end;
  CloseRunningHandle(Candidate);
end;

function RequestRunningDeskPetExit: Boolean;
var InstalledDirectory: String; Owner: LongWord;
begin
  Result := False;
  if not RegQueryStringValue(HKCU, UninstallRegistryKey, 'Inno Setup: App Path', InstalledDirectory) or
    (InstalledDirectory = '') then Exit;
  InstalledDirectory := AddBackslash(ExpandFileName(InstalledDirectory));
  RunningAppPath := InstalledDirectory + '桌面伙伴.exe';
  RunningLegacyPath := InstalledDirectory + '大肥鱼桌宠.exe';
  RunningAppHandle := 0;
  EnumRunningWindows(CreateCallback(@FindRunningDeskPet), 0);
  if RunningAppHandle = 0 then Exit;
  try
    if WaitForRunningExit(RunningAppHandle, 0) = 0 then begin Result := True; Exit; end;
    if (RunningWindowThread(RunningAppWindow, Owner) = 0) or (Owner <> RunningAppPid) then Exit;
    if not PostRunningClose(RunningAppWindow, $10, 0, 0) then Exit; { WM_CLOSE }
    Result := WaitForRunningExit(RunningAppHandle, 15000) = 0;
  finally
    CloseRunningHandle(RunningAppHandle);
    RunningAppHandle := 0;
  end;
end;

function AllowSetupWithRunningApp: Boolean;
begin
  Result := True;
  if not CheckForMutexes('{#DeskPetAppMutex}') then Exit;
  Result := False;
  if WizardSilent or HasSetupArgument('/NOCLOSEAPPLICATIONS') then begin
    Log('桌面伙伴仍在运行，已停止安装。');
    Exit;
  end;
  if TaskDialogMsgBox('桌面伙伴正在运行',
    '点击「退出并继续」，安装程序会自动请求桌面伙伴保存并退出，然后继续安装。点击「取消」将退出安装程序。',
    mbConfirmation, MB_OKCANCEL, ['退出并继续', '取消'], 0) <> IDOK then Exit;

  if not CheckForMutexes('{#DeskPetAppMutex}') then begin Result := True; Exit; end;
  Result := RequestRunningDeskPetExit and not CheckForMutexes('{#DeskPetAppMutex}');
  if not Result then
    TaskDialogMsgBox('桌面伙伴还未退出',
      '安装尚未开始。请从桌面伙伴的托盘菜单退出，或等待任务保存完成后，再运行安装包。',
      mbInformation, MB_OK, ['关闭安装程序'], 0);
end;
