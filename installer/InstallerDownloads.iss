type
  TDownloadLaunch = record
    Size, Mask: Cardinal;
    Parent: HWND;
    Verb, FileName, Arguments, Directory: String;
    ShowCommand: Integer;
    Instance: THandle;
    IdList: LongWord;
    ClassName: String;
    ClassKey: THandle;
    HotKey: Cardinal;
    Monitor, Process: THandle;
  end;
  TDownloadMessage = record
    Window: HWND;
    Msg, WParam, LParam, Timestamp: LongWord;
    X, Y: Integer;
    PrivateData: LongWord;
  end;

function LaunchDownloadProcess(var Launch: TDownloadLaunch): Boolean;
  external 'ShellExecuteExW@shell32.dll stdcall';
function DownloadExitCode(Process: THandle; var ExitCode: Integer): Boolean;
  external 'GetExitCodeProcess@kernel32.dll stdcall';
function ReadDownloadMessage(var Message: TDownloadMessage; Window: HWND; First, Last, Remove: Cardinal): Boolean;
  external 'PeekMessageW@user32.dll stdcall';
function HandleDownloadDialogKey(Window: HWND; var Message: TDownloadMessage): Boolean;
  external 'IsDialogMessageW@user32.dll stdcall';
function TranslateDownloadMessage(var Message: TDownloadMessage): Boolean;
  external 'TranslateMessage@user32.dll stdcall';
function DispatchDownloadMessage(var Message: TDownloadMessage): Longint;
  external 'DispatchMessageW@user32.dll stdcall';

function RunDownloadProcess(Arguments: String; var ExitCode: Integer): Boolean;
var Launch: TDownloadLaunch; Message: TDownloadMessage; WaitResult: LongWord;
begin
  Result := False;
  Launch.Size := SizeOf(Launch);
  Launch.Mask := $40 or $100 or $400; { process handle, synchronous launch, no shell error dialog }
  Launch.Parent := WizardForm.Handle;
  Launch.Verb := 'open';
  Launch.FileName := ExpandConstant('{app}\桌面伙伴.exe');
  Launch.Arguments := Arguments;
  Launch.Directory := ExpandConstant('{app}');
  Launch.ShowCommand := SW_HIDE;
  if not LaunchDownloadProcess(Launch) or (Launch.Process = 0) then Exit;

  try
    { Inno's blocking Exec disables wizard input while waiting for a child. }
    WaitResult := WaitForRunningExit(Launch.Process, 0);
    while WaitResult = $102 do begin
      while ReadDownloadMessage(Message, WizardForm.Handle, 0, 0, 1) do begin
        if (Message.Msg < $100) or (Message.Msg > $109) or
          not HandleDownloadDialogKey(WizardForm.Handle, Message) then begin
          TranslateDownloadMessage(Message);
          DispatchDownloadMessage(Message);
        end;
      end;
      SpinnerFrame := (SpinnerFrame + 1) mod 12;
      UpdateDownloadStatus;
      WaitResult := WaitForRunningExit(Launch.Process, 100);
    end;
    if WaitResult = 0 then Result := DownloadExitCode(Launch.Process, ExitCode);
  finally
    CloseRunningHandle(Launch.Process);
  end;
end;

procedure InstallSelectedDownloads;
var CompanionChoice, CopilotChoice, Arguments: String; ExitCode: Integer;
begin
  if WizardSilent then Exit;
  if not DownloadCompanions.Checked and not DownloadCopilot.Checked then Exit;

  CompanionChoice := '0'; CopilotChoice := '0';
  if DownloadCompanions.Checked then CompanionChoice := '1';
  if DownloadCopilot.Checked then CopilotChoice := '1';

  DownloadDirectory := AddBackslash(ExpandConstant('{tmp}')) + 'deskpet-addons';
  if not ForceDirectories(DownloadDirectory) then begin
    DownloadsIncomplete := True;
    Log('Could not prepare setup add-on status directory.');
    Exit;
  end;

  DownloadsActive := True;
  HighlightInstallerStep(2);
  UiTitle.Caption := '安装可选内容';
  UiLead.Caption := '桌面伙伴已安装，正在准备你选择的内容。';
  UpdateDownloadStatus;
  DownloadPanel.Visible := True;
  DownloadPanel.BringToFront;
  WizardForm.CancelButton.Visible := False;
  SkipDownloads.Visible := True;
  SkipDownloads.BringToFront;
  WizardForm.ActiveControl := SkipDownloads;
  RefreshStyledButtons;

  try
    Arguments := '--install-addons "' + DownloadDirectory + '" ' + CompanionChoice + ' ' + CopilotChoice;
    ExitCode := -1;
    if RunDownloadProcess(Arguments, ExitCode) then
      DownloadsIncomplete := ExitCode <> 0
    else
      DownloadsIncomplete := True;
    Log('Setup add-ons result: ' + IntToStr(ExitCode));
  finally
    DownloadsActive := False;
    SkipDownloads.Visible := False;
    DownloadPanel.Visible := False;
  end;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if not DownloadsActive then Exit;
  Cancel := False;
  Confirm := False;
  SkipDownloadsClick(WizardForm.CancelButton);
end;
