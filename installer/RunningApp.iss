function NextRunningWindow(Parent, Previous: HWND; ClassName, Caption: LongWord): HWND;
  external 'FindWindowExW@user32.dll stdcall';
function ReadRunningWindowText(Window: HWND; Msg, Capacity: LongWord; Buffer: String;
  Flags, Timeout: LongWord; var Count: LongWord): LongWord;
  external 'SendMessageTimeoutW@user32.dll stdcall';
function RunningWindowThread(Window: HWND; var ProcessId: LongWord): LongWord;
  external 'GetWindowThreadProcessId@user32.dll stdcall';
function RunningWindowMarker(Window: HWND; Name: String): THandle;
  external 'GetPropW@user32.dll stdcall';
function RunningWindowIsVisible(Window: HWND): LongWord;
  external 'IsWindowVisible@user32.dll stdcall';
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
function OpenRunningImageFile(Path: String; Access, ShareMode, Security, Creation, Flags, TemplateFile: LongWord): THandle;
  external 'CreateFileW@kernel32.dll stdcall';
function ResolvedRunningImageFile(Handle: THandle; Buffer: String; Capacity, Flags: LongWord): LongWord;
  external 'GetFinalPathNameByHandleW@kernel32.dll stdcall';

function ResolveRunningImagePath(Path: String): String;
var FileHandle: THandle; Buffer: String; Count: LongWord;
begin
  Result := '';
  FileHandle := OpenRunningImageFile(Path, 0, 7, 0, 3, 0, 0); { Share read/write/delete, OPEN_EXISTING }
  if FileHandle = THandle($FFFFFFFF) then Exit;
  try
    Buffer := StringOfChar(#0, 32768);
    Count := ResolvedRunningImageFile(FileHandle, Buffer, Length(Buffer), 0);
    if (Count > 0) and (Count < Length(Buffer)) then begin
      SetLength(Buffer, Count);
      Result := Buffer;
    end;
  finally
    CloseRunningHandle(FileHandle);
  end;
end;

function IsDeskPetWindow(Window: HWND): Boolean;
var Title: String; EndOfPrefix: Integer; Count: LongWord;
begin
  Result := True;
  if RunningWindowMarker(Window, 'DeskPet.Installer.MainWindow') <> 0 then Exit;

  { Read the verified process directly. GetWindowText's cached cross-process
    caption can be empty even when the window answers WM_GETTEXT. }
  Result := False;
  Title := StringOfChar(#0, 280);
  Count := 0;
  if ReadRunningWindowText(Window, $D, Length(Title), Title, $23, 250, Count) = 0 then Exit;
  if (Count = 0) or (Count >= Length(Title)) then Exit;
  SetLength(Title, Count);
  EndOfPrefix := Pos(' · ', Title);
  if EndOfPrefix = 0 then EndOfPrefix := Pos('・', Title);
  if EndOfPrefix > 0 then
    Result := Pos('|' + Copy(Title, 1, EndOfPrefix-1) + '|',
      '|桌面伙伴|桌面夥伴|大肥鱼桌宠|Desktop companion|Desktopbegleiter|Compañía de escritorio|Compagnon de bureau|Teman desktop|डेस्कटॉप साथी|Compañero de escritorio|Compagno desktop|デスクトップコンパニオン|DeskPet|Companhia de desktop|') > 0
  else Result := False;
end;

function IsRegisteredRunningImage(Handle: THandle; CurrentPath, LegacyPath: String): Boolean;
var Count: LongWord; Path, ResolvedPath, Name: String;
begin
  Result := False;
  Count := 32768;
  Path := StringOfChar(#0, Count);
  if not RunningImagePath(Handle, 0, Path, Count) then Exit;
  SetLength(Path, Count);
  Result := (CompareText(Path, CurrentPath) = 0) or (CompareText(Path, LegacyPath) = 0);
  if Result then Exit;
  Name := ExtractFileName(Path);
  if (CompareText(Name, ExtractFileName(CurrentPath)) <> 0) and
    (CompareText(Name, ExtractFileName(LegacyPath)) <> 0) then Exit;
  ResolvedPath := ResolveRunningImagePath(Path);
  Result := (ResolvedPath <> '') and ((CompareText(ResolvedPath, ResolveRunningImagePath(CurrentPath)) = 0) or
    (CompareText(ResolvedPath, ResolveRunningImagePath(LegacyPath)) = 0));
  if not Result then Log('Skipped a DeskPet executable outside the registered directory: ' + Path);
end;

function FindRunningDeskPet(Directory: String; var Window: HWND; var ProcessId: LongWord): THandle;
var Candidate, VisibleProcess: THandle; VisibleWindow: HWND; VisiblePid: LongWord;
  CurrentPath, LegacyPath: String; I: Integer; MultipleVisibleWindows: Boolean;
begin
  Result := 0;
  CurrentPath := Directory + '桌面伙伴.exe';
  LegacyPath := Directory + '大肥鱼桌宠.exe';
  Window := 0;
  VisibleProcess := 0;
  MultipleVisibleWindows := False;
  try
    for I := 1 to 4096 do begin
      Window := NextRunningWindow(0, Window, 0, 0);
      if Window = 0 then Break;
      if RunningWindowThread(Window, ProcessId) <> 0 then begin
        Candidate := OpenRunningApp($00101000, False, ProcessId); { SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION }
        if Candidate <> 0 then begin
          if IsRegisteredRunningImage(Candidate, CurrentPath, LegacyPath) then begin
            if IsDeskPetWindow(Window) then begin Result := Candidate; Exit; end;
            if (RunningWindowIsVisible(Window) <> 0) and
              ((StyleGetLong(Window, -16) and $00C00000) = $00C00000) then begin { WS_CAPTION }
              if VisibleProcess = 0 then begin
                VisibleProcess := Candidate;
                VisibleWindow := Window;
                VisiblePid := ProcessId;
                Candidate := 0;
              end else MultipleVisibleWindows := True;
            end;
          end;
          if Candidate <> 0 then CloseRunningHandle(Candidate);
        end;
      end;
    end;
    { Some older or noninteractive desktops do not expose the main title.
      Fall back only when a single visible captioned window belongs to the verified image. }
    if (VisibleProcess <> 0) and not MultipleVisibleWindows then begin
      Window := VisibleWindow;
      ProcessId := VisiblePid;
      Result := VisibleProcess;
      VisibleProcess := 0;
      Log('Using the only visible window of the registered DeskPet executable.');
    end;
  finally
    if VisibleProcess <> 0 then CloseRunningHandle(VisibleProcess);
  end;
end;

function RequestRunningDeskPetExit: Boolean;
var InstalledDirectory: String; Handle: THandle; Window: HWND; ProcessId, Owner: LongWord;
begin
  Result := False;
  if not RegQueryStringValue(HKCU, UninstallRegistryKey, 'Inno Setup: App Path', InstalledDirectory) or
    (InstalledDirectory = '') then begin Log('The registered DeskPet installation directory is unavailable.'); Exit; end;
  InstalledDirectory := AddBackslash(ExpandFileName(InstalledDirectory));
  Handle := FindRunningDeskPet(InstalledDirectory, Window, ProcessId);
  if Handle = 0 then begin Log('No DeskPet window matched the registered directory: ' + InstalledDirectory); Exit; end;
  try
    if WaitForRunningExit(Handle, 0) = 0 then begin Result := True; Exit; end;
    if (RunningWindowThread(Window, Owner) = 0) or (Owner <> ProcessId) then begin
      Log('The verified DeskPet window changed before shutdown.'); Exit;
    end;
    if not PostRunningClose(Window, $10, 0, 0) then begin { WM_CLOSE }
      Log('Windows rejected the DeskPet close request.'); Exit;
    end;
    Result := WaitForRunningExit(Handle, 15000) = 0;
    if not Result then Log('The DeskPet process did not finish closing within 15 seconds.');
  finally
    CloseRunningHandle(Handle);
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
