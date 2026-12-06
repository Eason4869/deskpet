{ Native Inno pages retain their directory validation, disk-space checking,
  browse dialog, progress/status and cancellation. Artwork is presentation only. }
type
  TDownloadRow = record
    Status: TLabel;
    Icon: TBitmapImage;
    State: Integer;
  end;

var
  HeroPanel, HeaderPanel: TPanel;
  HeroImage, HeaderLogo, SuccessImage: TBitmapImage;
  ProgressTrack: TBitmapImage;
  ProgressFill: TPanel;
  CompletionDivider: TBitmapImage;
  CompletionQuiet: TLabel;
  HeroName, UiTitle, UiLead, UiHint: TLabel;
  UiPercent: TNewStaticText;
  UiPercentSign, InstallTarget, StageStatus: TLabel;
  ResetDirectory: TNewButton;
  RoleDots: array[0..4] of TBitmapImage;
  DotSurface, ActiveDotSurface: TPngImage;
  RoleBitmaps: array[0..4] of TBitmap;
  HeroFadeFrom, HeroFadeFrame: TBitmap;
  HeroFadeTimer, HeroFadeCallback, HeroLastFrameTick: LongWord;
  HeroFadeElapsed: Cardinal;
  HeroTargetRole: Integer;
  CurrentRole: Integer;
  ProgressSpinner, CompletedStageIcon: TBitmapImage;
  SpinnerFrames: array[0..11] of TPngImage;
  SpinnerFrame: Integer;
  CarouselTimer: LongWord;
  UiClosing: Boolean;
  NativeSized: Boolean;
  CarouselElapsed: Integer;
  StepLabels: array[0..3] of TLabel;
  DownloadCompanions, DownloadCopilot: TNewCheckBox;
  DownloadPanel: TPanel;
  CompanionRow, CopilotRow: TDownloadRow;
  SkipDownloads: TNewButton;
  DownloadDirectory: String;
  DownloadsActive, DownloadsSkipped, DownloadsIncomplete: Boolean;
  MinimizeButton, CloseButton: TNewButton;
  FinishCheckboxCallback: LongWord;
  FinishCheckboxWindows: array[0..1] of HWND;

#include "NativeStyle.iss"

function SetCarouselTimer(Window: HWND; Id: LongWord; Interval: Cardinal; Callback: LongWord): LongWord;
  external 'SetTimer@user32.dll stdcall';
function KillCarouselTimer(Window: HWND; Id: LongWord): Boolean;
  external 'KillTimer@user32.dll stdcall';
function HeroTickCount: LongWord; external 'GetTickCount@kernel32.dll stdcall';
function HeroAnimationsEnabled(Action, Param: Cardinal; var Enabled: LongWord; Flags: Cardinal): Boolean;
  external 'SystemParametersInfoW@user32.dll stdcall';
function BlendHero(Destination: LongWord; X, Y, Width, Height: Integer; Source: LongWord;
  SourceX, SourceY, SourceWidth, SourceHeight: Integer; Blend: LongWord): Boolean;
  external 'AlphaBlend@msimg32.dll stdcall';
function CopyHero(Destination: LongWord; X, Y, Width, Height: Integer; Source: LongWord;
  SourceX, SourceY: Integer; RasterOp: LongWord): Boolean;
  external 'BitBlt@gdi32.dll stdcall';

type
  TFinishCheckboxSize = record Width, Height: Integer; end;
  TFinishCheckboxRect = record Left, Top, Right, Bottom: Integer; end;

function FinishCheckboxClientRect(Window: HWND; var Area: TFinishCheckboxRect): Boolean;
  external 'GetClientRect@user32.dll stdcall';
function OpenFinishCheckboxTheme(Window: HWND; ClassName: String): THandle;
  external 'OpenThemeData@uxtheme.dll stdcall';
function CloseFinishCheckboxTheme(Theme: THandle): Longint;
  external 'CloseThemeData@uxtheme.dll stdcall';
function MeasureFinishCheckboxGlyph(Theme, DC: THandle; Part, State: Integer; Area: LongWord;
  SizeKind: Integer; var Glyph: TFinishCheckboxSize): Longint;
  external 'GetThemePartSize@uxtheme.dll stdcall';

function FinishCheckboxGlyphHit(Window: HWND; LParam: LongWord): Boolean;
var Area: TFinishCheckboxRect; Glyph: TFinishCheckboxSize; Theme: THandle; X, Y, Top: Integer;
begin
  Result := False;
  if not FinishCheckboxClientRect(Window, Area) then Exit;
  Glyph.Width := ScaleX(13); Glyph.Height := ScaleY(13);
  Theme := OpenFinishCheckboxTheme(Window, 'Button');
  if Theme <> 0 then begin
    { BP_CHECKBOX / CBS_UNCHECKEDNORMAL, at the actual button's theme DPI. }
    if MeasureFinishCheckboxGlyph(Theme, 0, 3, 1, 0, 1, Glyph) <> 0 then begin
      Glyph.Width := ScaleX(13);
      Glyph.Height := ScaleY(13);
    end;
    CloseFinishCheckboxTheme(Theme);
  end;
  X := Integer(LParam and $FFFF); Y := Integer((LParam shr 16) and $FFFF);
  Top := (Area.Bottom - Glyph.Height) div 2;
  Result := (X < Glyph.Width) and (Y >= Top) and (Y < Top + Glyph.Height);
end;

function FinishCheckboxProc(Window: HWND; Msg, WParam, LParam, Id, Data: LongWord): Longint;
begin
  if Msg = $82 then begin { WM_NCDESTROY }
    StyleRemoveSubclass(Window, FinishCheckboxCallback, Id);
    FinishCheckboxWindows[Integer(Data)] := 0;
  end;
  if (Msg = $201) or (Msg = $202) or (Msg = $203) then
    if not FinishCheckboxGlyphHit(Window, LParam) then begin
      { Release a native press dragged off the square without generating a click. }
      if Msg = $202 then SendMessage(Window, $1F, 0, 0);
      Result := 0;
      Exit;
    end;
  Result := StyleDefaultSubclass(Window, Msg, WParam, LParam);
end;

procedure LimitFinishCheckboxClicks;
begin
  if FinishCheckboxCallback = 0 then FinishCheckboxCallback := CreateCallback(@FinishCheckboxProc);
  FinishCheckboxWindows[0] := FinishDesktop.Handle;
  FinishCheckboxWindows[1] := FinishStartup.Handle;
  StyleSubclass(FinishCheckboxWindows[0], FinishCheckboxCallback, 1, 0);
  StyleSubclass(FinishCheckboxWindows[1], FinishCheckboxCallback, 1, 1);
end;

function UiLabel(Parent: TWinControl; Caption: String; X, Y, Width, Height, Size: Integer): TLabel;
begin
  Result := TLabel.Create(Parent);
  Result.Parent := Parent;
  Result.SetBounds(ScaleX(X), ScaleY(Y), ScaleX(Width), ScaleY(Height));
  Result.AutoSize := False; Result.WordWrap := True;
  Result.Transparent := True;
  Result.Caption := Caption; Result.Font.Height := -ScaleY(Round(Size * 4.0 / 3.0));
  Result.Font.Color := $00492D20;
end;

procedure UpdateRoleCaption(Index: Integer);
var I, X, Width: Integer;
begin
  CurrentRole := Index;
  case Index of
    0: HeroName.Caption := 'E包';
    1: HeroName.Caption := '大肥鱼';
    2: HeroName.Caption := '马尔芙';
    3: HeroName.Caption := '小贝';
    4: HeroName.Caption := '咕嘎';
  end;
  X := 134;
  for I := 0 to 4 do begin
    Width := 7;
    if I = Index then begin
      Width := 23; RoleDots[I].PngImage.Assign(ActiveDotSurface);
    end else RoleDots[I].PngImage.Assign(DotSurface);
    RoleDots[I].SetBounds(ScaleX(X), ScaleY(496), ScaleX(Width), ScaleY(7));
    X := X + Width + 10;
  end;
end;

procedure StopHeroFade;
begin
  if HeroFadeTimer <> 0 then begin
    KillCarouselTimer(0, HeroFadeTimer); HeroFadeTimer := 0;
  end;
end;

procedure CopyHeroBitmap(Destination, Source: TBitmap);
begin
  CopyHero(Destination.Canvas.Handle, 0, 0, Source.Width, Source.Height,
    Source.Canvas.Handle, 0, 0, $CC0020);
end;

procedure LoadRoleBitmap(Index: Integer);
var Name: String; Portrait: TPngImage;
begin
  if RoleBitmaps[Index] <> nil then Exit;
  case Index of
    0: Name := 'e-bao';
    1: Name := 'dafeiyu';
    2: Name := 'marfu';
    3: Name := 'xiaobei';
    4: Name := 'gugugaga';
  end;
  ExtractTemporaryFile(Name + '-panel.png');
  Portrait := TPngImage.Create;
  try
    Portrait.LoadFromFile(ExpandConstant('{tmp}\') + Name + '-panel.png');
    RoleBitmaps[Index] := TBitmap.Create;
    RoleBitmaps[Index].Width := Portrait.Width;
    RoleBitmaps[Index].Height := Portrait.Height;
    CopyHero(RoleBitmaps[Index].Canvas.Handle, 0, 0, Portrait.Width, Portrait.Height,
      Portrait.Canvas.Handle, 0, 0, $CC0020);
  finally
    Portrait.Free;
  end;
end;

procedure PublishHeroFrame(Frame: TBitmap);
begin
  HeroImage.Bitmap.Assign(Frame);
end;

procedure FinishHeroFade;
begin
  StopHeroFade;
  PublishHeroFrame(RoleBitmaps[HeroTargetRole]);
  if CurrentRole <> HeroTargetRole then UpdateRoleCaption(HeroTargetRole);
end;

procedure HeroFadeTick(Window: HWND; Msg: Cardinal; Id: LongWord; Time: Cardinal);
var FrameInterval: Cardinal; Progress: Double; Opacity, Width, Height: Integer;
begin
  if UiClosing or (Id <> HeroFadeTimer) or not WizardForm.Enabled then Exit;
  FrameInterval := 33;
  if Time >= HeroLastFrameTick then FrameInterval := Time - HeroLastFrameTick;
  HeroLastFrameTick := Time;
  { A delayed message during extraction should not skip all blended frames. }
  if FrameInterval > 66 then FrameInterval := 66;
  HeroFadeElapsed := HeroFadeElapsed + FrameInterval;
  if HeroFadeElapsed >= 240 then begin FinishHeroFade; Exit; end;
  Progress := HeroFadeElapsed / 240.0;
  Opacity := Round(255 * Progress * Progress * (3 - 2 * Progress));
  Width := HeroFadeFrame.Width; Height := HeroFadeFrame.Height;
  { Compose a complete opaque frame before publishing it to the preview. }
  CopyHeroBitmap(HeroFadeFrame, HeroFadeFrom);
  if not BlendHero(HeroFadeFrame.Canvas.Handle, 0, 0, Width, Height,
    RoleBitmaps[HeroTargetRole].Canvas.Handle, 0, 0, Width, Height, LongWord(Opacity) shl 16) then begin
    FinishHeroFade; Exit;
  end;
  PublishHeroFrame(HeroFadeFrame);
  if (HeroFadeElapsed >= 120) and (CurrentRole <> HeroTargetRole) then UpdateRoleCaption(HeroTargetRole);
end;

procedure SelectRole(Index: Integer);
var Enabled: LongWord;
begin
  if Index = HeroTargetRole then Exit;
  LoadRoleBitmap(Index);
  HeroTargetRole := Index;
  Enabled := 1;
  if HeroAnimationsEnabled($1042, 0, Enabled, 0) and (Enabled = 0) then begin
    FinishHeroFade; Exit;
  end;
  { An interrupted fade continues from the frame already on screen. }
  CopyHeroBitmap(HeroFadeFrom, HeroImage.Bitmap);
  HeroLastFrameTick := HeroTickCount;
  HeroFadeElapsed := 0;
  if HeroFadeTimer = 0 then
    HeroFadeTimer := SetCarouselTimer(0, 0, 33, HeroFadeCallback);
  if HeroFadeTimer = 0 then FinishHeroFade;
end;

procedure UpdateDownloadRow(var Row: TDownloadRow; Selected: Boolean; FileName: String);
var Data: AnsiString; State, Value: Integer;
begin
  if not Selected then begin
    Row.Status.Caption := '未选择';
    Row.Icon.Visible := False;
    Exit;
  end;

  State := Row.State;
  if LoadStringFromLockedFile(AddBackslash(DownloadDirectory) + FileName, Data) then begin
    Value := StrToIntDef(String(Data), State);
    if (Value >= -4) and (Value <= 100) then State := Value;
  end;
  case State of
    -4: Row.Status.Caption := '已跳过';
    -3: Row.Status.Caption := '未完成，可稍后重试';
    -2: Row.Status.Caption := '正在获取并安装…';
    -1: Row.Status.Caption := '正在准备…';
    0..99: Row.Status.Caption := '正在下载并安装… ' + IntToStr(State) + '%';
    100: Row.Status.Caption := '已安装';
  end;

  if State = 100 then begin
    if Row.State <> 100 then Row.Icon.PngImage.Assign(CompletedStageIcon.PngImage);
  end else if State >= -2 then
    Row.Icon.PngImage.Assign(SpinnerFrames[SpinnerFrame]);
  Row.Icon.Visible := State >= -2;
  Row.State := State;
end;

procedure UpdateDownloadStatus;
begin
  UpdateDownloadRow(CompanionRow, DownloadCompanions.Checked, 'companions');
  UpdateDownloadRow(CopilotRow, DownloadCopilot.Checked, 'copilot');
end;

procedure SkipDownloadsClick(Sender: TObject);
begin
  if not DownloadsActive or DownloadsSkipped then Exit;
  if not SaveStringToFile(AddBackslash(DownloadDirectory) + 'skip', '1', False) then Exit;
  DownloadsSkipped := True;
  SkipDownloads.Enabled := False;
  SkipDownloads.Caption := '正在跳过…';
  RefreshStyledButtons;
end;

procedure CarouselTick(Window: HWND; Msg: Cardinal; Id: LongWord; Time: Cardinal);
begin
  if UiClosing or (CarouselTimer = 0) then Exit;
  { Do not animate through modal path / cancellation / error dialogs. }
  RefreshStyledButtons;
  if WizardForm.Enabled then begin
    if (WizardForm.CurPageID = wpInstalling) and not DownloadsActive and (ProgressSpinner <> nil) then begin
      SpinnerFrame := (SpinnerFrame + 1) mod 12;
      ProgressSpinner.PngImage.Assign(SpinnerFrames[SpinnerFrame]);
    end;
    CarouselElapsed := CarouselElapsed + 100;
    if CarouselElapsed >= 4500 then begin SelectRole((CurrentRole + 1) mod 5); CarouselElapsed := 0; end;
  end;
end;

procedure StopInstallerUi;
var I: Integer;
begin
  UiClosing := True;
  StopHeroFade;
  if CarouselTimer <> 0 then begin
    KillCarouselTimer(0, CarouselTimer); CarouselTimer := 0;
  end;
  for I := 0 to 4 do
    if RoleBitmaps[I] <> nil then RoleBitmaps[I].Free;
  if HeroFadeFrom <> nil then HeroFadeFrom.Free;
  if HeroFadeFrame <> nil then HeroFadeFrame.Free;
  if DotSurface <> nil then DotSurface.Free;
  if ActiveDotSurface <> nil then ActiveDotSurface.Free;
  for I := 0 to 11 do
    if SpinnerFrames[I] <> nil then SpinnerFrames[I].Free;
  for I := 0 to 1 do
    if (FinishCheckboxWindows[I] <> 0) and StyleIsWindow(FinishCheckboxWindows[I]) then
      StyleRemoveSubclass(FinishCheckboxWindows[I], FinishCheckboxCallback, 1);
  StopNativeStyle;
end;

procedure MinimizeClick(Sender: TObject);
begin
  StyleShowWindow(WizardForm.Handle, 6);
end;

procedure CloseClick(Sender: TObject);
begin
  if DownloadsActive then SkipDownloadsClick(Sender)
  else if WizardForm.CurPageID = wpFinished then FinishLaterClick(Sender)
  else WizardForm.CancelButton.OnClick(WizardForm.CancelButton);
end;

procedure RoundInstallerWindow(Sender: TObject);
begin
  RoundWizardFrame(WizardForm);
end;

procedure ResetDirectoryClick(Sender: TObject);
begin
  WizardForm.DirEdit.Text := ExpandConstant('{localappdata}\Programs\EbaoDeskPet');
  WizardForm.ActiveControl := WizardForm.DirEdit;
end;

procedure HighlightInstallerStep(ActiveStep: Integer);
var I: Integer;
begin
  for I := 0 to 3 do begin
    StepLabels[I].Font.Color := $00A8968C; StepLabels[I].Font.Style := [];
    if I = ActiveStep then begin StepLabels[I].Font.Color := $00ED6845; StepLabels[I].Font.Style := [fsBold]; end;
    if I < ActiveStep then StepLabels[I].Font.Color := $00748242;
  end;
end;

procedure CreateDownloadRow(var Row: TDownloadRow; Caption: String; Top: Integer);
var Title: TLabel;
begin
  Row.State := -1;
  Row.Icon := TBitmapImage.Create(WizardForm);
  Row.Icon.Parent := DownloadPanel;
  Row.Icon.SetBounds(0, ScaleY(Top+5), ScaleX(19), ScaleY(19));
  Row.Icon.Stretch := True;
  Row.Icon.BackColor := clWhite;
  Row.Icon.Visible := False;
  Title := UiLabel(DownloadPanel, Caption, 26, Top, 224, 30, 11);
  Title.Font.Style := [fsBold];
  Row.Status := UiLabel(DownloadPanel, '', 250, Top+1, 310, 28, 10);
  Row.Status.Alignment := taRightJustify;
  Row.Status.Font.Color := $0090786C;
end;

procedure InitializeInstallPage;
var I: Integer; Name: String; LabelControl: TLabel; StageIcon: TBitmapImage;
begin
  if ProgressFill <> nil then Exit;
  { Finish reading the carousel artwork before the application archive is
    opened for installation. }
  for I := 1 to 4 do LoadRoleBitmap(I);
  ExtractTemporaryFile('success.png');
  SuccessImage.PngImage.LoadFromFile(ExpandConstant('{tmp}\success.png'));
  WizardForm.StatusLabel.SetBounds(0, ScaleY(14), ScaleX(430), ScaleY(36)); WizardForm.StatusLabel.Font.Size := 10; WizardForm.StatusLabel.Font.Color := $00492D20;
  WizardForm.FilenameLabel.Visible := False;
  LabelControl := UiLabel(WizardForm.InstallingPage, '正在解压并写入文件…', 0, 87, 560, 28, 9); LabelControl.Font.Color := $00A89081;
  WizardForm.ProgressGauge.Visible := False;
  ExtractTemporaryFile('progress-track.png');
  ProgressTrack := TBitmapImage.Create(WizardForm); ProgressTrack.Parent := WizardForm.InstallingPage;
  ProgressTrack.SetBounds(0, ScaleY(63), ScaleX(560), ScaleY(9)); ProgressTrack.Stretch := True;
  ProgressTrack.PngImage.LoadFromFile(ExpandConstant('{tmp}\progress-track.png')); ProgressTrack.BackColor := clWhite;
  ProgressFill := TPanel.Create(WizardForm); ProgressFill.Parent := WizardForm.InstallingPage;
  ProgressFill.SetBounds(0, ScaleY(63), 1, ScaleY(9)); ProgressFill.ParentBackground := False;
  ProgressFill.BevelOuter := bvNone; ProgressFill.Color := $00ED6845; ProgressFill.Visible := False;
  UiPercent := TNewStaticText.Create(WizardForm); UiPercent.Parent := WizardForm.InstallingPage;
  UiPercent.AutoSize := True; UiPercent.SetBounds(ScaleX(454), 0, ScaleX(86), ScaleY(52)); UiPercent.Caption := '0'; UiPercent.Font.Height := -ScaleY(35); UiPercent.Font.Color := $00ED6845; UiPercent.Color := clWhite;
  UiPercentSign := UiLabel(WizardForm.InstallingPage, '%', 542, 19, 18, 30, 13); UiPercentSign.Font.Color := $00ED6845;
  LabelControl := UiLabel(WizardForm.InstallingPage, '检查安装环境', 26, 130, 534, 28, 10); LabelControl.Font.Color := $00918070;
  StageStatus := UiLabel(WizardForm.InstallingPage, '已完成', 440, 130, 120, 28, 8); StageStatus.Alignment := taRightJustify; StageStatus.Font.Color := $00B29B8D;
  LabelControl := UiLabel(WizardForm.InstallingPage, '安装程序与角色资源', 26, 169, 534, 28, 10); LabelControl.Font.Color := $00704931;
  StageStatus := UiLabel(WizardForm.InstallingPage, '进行中', 440, 169, 120, 28, 8); StageStatus.Alignment := taRightJustify; StageStatus.Font.Color := $00B29B8D;
  LabelControl := UiLabel(WizardForm.InstallingPage, '完成安装校验', 26, 208, 534, 28, 10); LabelControl.Font.Color := $00B5A49A;
  for I := 0 to 2 do begin
    Name := 'stage-' + IntToStr(I); ExtractTemporaryFile(Name + '.png');
    StageIcon := TBitmapImage.Create(WizardForm); StageIcon.Parent := WizardForm.InstallingPage;
    StageIcon.SetBounds(0, ScaleY(130+I*39), ScaleX(19), ScaleY(19)); StageIcon.Stretch := True;
    StageIcon.PngImage.LoadFromFile(ExpandConstant('{tmp}\') + Name + '.png'); StageIcon.BackColor := clWhite;
    if I = 0 then CompletedStageIcon := StageIcon;
    if I = 1 then ProgressSpinner := StageIcon;
  end;
  for I := 0 to 11 do begin
    Name := 'stage-spinner-' + IntToStr(I); ExtractTemporaryFile(Name + '.png');
    SpinnerFrames[I] := TPngImage.Create;
    SpinnerFrames[I].LoadFromFile(ExpandConstant('{tmp}\') + Name + '.png');
  end;
  UiHint := UiLabel(WizardForm.InstallingPage, '更新后将继续使用你上次选择的伙伴。', 0, 264, 548, 36, 9); UiHint.Font.Color := $00A48C7C;

  DownloadPanel := TPanel.Create(WizardForm); DownloadPanel.Parent := WizardForm.InstallingPage;
  DownloadPanel.SetBounds(0, 0, ScaleX(560), ScaleY(312));
  DownloadPanel.Color := clWhite; DownloadPanel.ParentBackground := False; DownloadPanel.BevelOuter := bvNone;
  DownloadPanel.Visible := False;
  CreateDownloadRow(CompanionRow, '全量角色包', 35);
  CreateDownloadRow(CopilotRow, 'GitHub Copilot 运行组件', 105);
  LabelControl := UiLabel(DownloadPanel, '下载需要网络连接。已安装的内容可以继续使用。', 0, 181, 560, 27, 9);
  LabelControl.Font.Color := $0090786C;

  InstallTarget := UiLabel(WizardForm, '', 400, 578, 400, 25, 8); InstallTarget.Font.Color := $00AA968B; InstallTarget.Visible := False;
  InstallTarget.WordWrap := False; InstallTarget.ShowHint := True;
end;

procedure InitializeCompletionPage;
var LabelControl: TLabel;
begin
  WizardForm.FinishedHeadingLabel.Visible := False; WizardForm.FinishedLabel.Visible := False;
  WizardForm.WizardBitmapImage2.Visible := False; WizardForm.RunList.Visible := False;
  SuccessImage := TBitmapImage.Create(WizardForm); SuccessImage.Parent := WizardForm;
  SuccessImage.SetBounds(ScaleX(400), ScaleY(130), ScaleX(56), ScaleY(56)); SuccessImage.Stretch := True; SuccessImage.Visible := False;
  SuccessImage.BackColor := clWhite;
  LabelControl := UiLabel(WizardForm.FinishedPage, '按你的习惯，做两个小设置', 0, 0, 548, 24, 9); LabelControl.Font.Color := $0090786C;
  FinishDesktop := TNewCheckBox.Create(WizardForm); FinishDesktop.Parent := WizardForm.FinishedPage;
  FinishDesktop.SetBounds(0, ScaleY(35), ScaleX(548), ScaleY(24)); FinishDesktop.Caption := '  创建桌面快捷方式';
  FinishDesktop.Font.Size := 10; FinishDesktop.Font.Color := $00492D20;
  FinishDesktop.Font.Height := -ScaleY(13);
  FinishStartup := TNewCheckBox.Create(WizardForm); FinishStartup.Parent := WizardForm.FinishedPage;
  FinishStartup.SetBounds(0, ScaleY(72), ScaleX(548), ScaleY(24)); FinishStartup.Caption := '  开机时启动桌面伙伴';
  FinishStartup.Font.Size := 10; FinishStartup.Font.Color := $00492D20;
  FinishStartup.Font.Height := -ScaleY(13);
  FinishNotice := UiLabel(WizardForm.FinishedPage, '', 0, 108, 548, 28, 8); FinishNotice.Font.Color := $00A89081;
  CompletionQuiet := UiLabel(WizardForm, '更新后，将继续使用你上次选择的伙伴。', 400, 479, 558, 25, 9); CompletionQuiet.Font.Color := $00A48C7C; CompletionQuiet.Visible := False;
  CompletionDivider := TBitmapImage.Create(WizardForm); CompletionDivider.Parent := WizardForm;
  CompletionDivider.SetBounds(ScaleX(400), ScaleY(301), ScaleX(558), ScaleY(1)); CompletionDivider.Stretch := True;
  CompletionDivider.PngImage.LoadFromFile(ExpandConstant('{tmp}\divider.png')); CompletionDivider.Visible := False;
  FinishLater := TNewButton.Create(WizardForm); FinishLater.Parent := WizardForm;
  FinishLater.SetBounds(ScaleX(400), ScaleY(562), ScaleX(124), ScaleY(46)); FinishLater.Caption := '完成，稍后启动'; FinishLater.OnClick := @FinishLaterClick;
  FinishLater.Visible := False; StyleButton(FinishLater, 3);
end;

procedure InitializeInstallerUi;
var I: Integer; LabelControl: TLabel; PathBorder, InfoBox, Divider: TBitmapImage;
begin
  if WizardSilent then Exit;
  LaunchOnFinish := True;
  WizardForm.BorderStyle := bsNone;
  WizardForm.ClientWidth := ScaleX(1000);
  WizardForm.ClientHeight := ScaleY(636);
  WizardForm.Color := clWhite;
  WizardForm.Font.Name := 'Microsoft YaHei UI';
  WizardForm.MainPanel.Visible := False;
  WizardForm.Bevel.Visible := False;
  WizardForm.Bevel1.Visible := False;
  WizardForm.OuterNotebook.SetBounds(ScaleX(400), ScaleY(224), ScaleX(560), ScaleY(312));
  WizardForm.InnerNotebook.SetBounds(0, 0, ScaleX(560), ScaleY(312));
  WizardForm.OuterNotebook.Anchors := [akLeft, akTop, akRight, akBottom];
  WizardForm.InnerNotebook.Anchors := [akLeft, akTop, akRight, akBottom];

  HeaderPanel := TPanel.Create(WizardForm); HeaderPanel.Parent := WizardForm;
  HeaderPanel.SetBounds(0, 0, WizardForm.ClientWidth, ScaleY(54));
  HeaderPanel.Anchors := [akLeft, akTop, akRight]; HeaderPanel.BevelOuter := bvNone; HeaderPanel.ParentBackground := False; HeaderPanel.Color := clWhite;
  ExtractTemporaryFile('deskpet-logo.png');
  HeaderLogo := TBitmapImage.Create(WizardForm); HeaderLogo.Parent := HeaderPanel;
  HeaderLogo.SetBounds(ScaleX(22), ScaleY(11), ScaleX(30), ScaleY(30)); HeaderLogo.Stretch := True;
  HeaderLogo.PngImage.LoadFromFile(ExpandConstant('{tmp}\deskpet-logo.png'));
  HeaderLogo.BackColor := clWhite;
  LabelControl := UiLabel(HeaderPanel, '桌面伙伴 · 安装向导', 63, 17, 205, 24, 10);
  LabelControl.Font.Style := [fsBold];
  LabelControl := UiLabel(HeaderPanel, '{#ProductVersion}', 198, 19, 260, 24, 8); LabelControl.Font.Color := $00A59085;
  Divider := TBitmapImage.Create(WizardForm); Divider.Parent := WizardForm;
  Divider.SetBounds(0, ScaleY(54), WizardForm.ClientWidth, ScaleY(1)); Divider.Stretch := True;
  ExtractTemporaryFile('divider.png'); Divider.PngImage.LoadFromFile(ExpandConstant('{tmp}\divider.png'));
  MinimizeButton := TNewButton.Create(WizardForm); MinimizeButton.Parent := HeaderPanel;
  MinimizeButton.SetBounds(ScaleX(908), ScaleY(8), ScaleX(38), ScaleY(38)); MinimizeButton.Caption := '−'; MinimizeButton.OnClick := @MinimizeClick; StyleButton(MinimizeButton, 4);
  CloseButton := TNewButton.Create(WizardForm); CloseButton.Parent := HeaderPanel;
  CloseButton.SetBounds(ScaleX(950), ScaleY(8), ScaleX(38), ScaleY(38)); CloseButton.Caption := '×'; CloseButton.OnClick := @CloseClick; StyleButton(CloseButton, 5);

  HeroPanel := TPanel.Create(WizardForm); HeroPanel.Parent := WizardForm;
  HeroPanel.SetBounds(0, ScaleY(54), ScaleX(360), WizardForm.ClientHeight - ScaleY(54));
  HeroPanel.Anchors := [akLeft, akTop, akBottom]; HeroPanel.BevelOuter := bvNone; HeroPanel.ParentBackground := False; HeroPanel.Color := $00FFF4ED;
  { WS_EX_COMPOSITED buffers the preview and overlaid name/dots together. }
  StyleSetLong(HeroPanel.Handle, -20, StyleGetLong(HeroPanel.Handle, -20) or $02000000);
  LabelControl := UiLabel(HeroPanel, '让陪伴，来到桌面', 24, 28, 312, 32, 16); LabelControl.Alignment := taCenter; LabelControl.Font.Style := [fsBold];
  LabelControl := UiLabel(HeroPanel, '五位伙伴，等你认识', 24, 66, 312, 24, 9); LabelControl.Alignment := taCenter; LabelControl.Font.Color := $00AB8876;
  HeroImage := TBitmapImage.Create(WizardForm); HeroImage.Parent := HeroPanel;
  HeroImage.Align := alClient;
  HeroImage.Stretch := True; HeroImage.BackColor := HeroPanel.Color;
  HeroImage.SendToBack;
  LoadRoleBitmap(0);
  HeroFadeFrom := TBitmap.Create;
  HeroFadeFrame := TBitmap.Create;
  HeroFadeFrame.Width := RoleBitmaps[0].Width; HeroFadeFrame.Height := RoleBitmaps[0].Height;
  HeroFadeFrom.Width := HeroFadeFrame.Width; HeroFadeFrom.Height := HeroFadeFrame.Height;
  HeroName := UiLabel(HeroPanel, '', 24, 452, 312, 30, 14); HeroName.Alignment := taCenter; HeroName.Font.Style := [fsBold];
  DotSurface := ReadSurface('dot'); ActiveDotSurface := ReadSurface('dot-active');
  for I := 0 to 4 do begin
    RoleDots[I] := TBitmapImage.Create(HeroPanel); RoleDots[I].Parent := HeroPanel;
    RoleDots[I].Stretch := True;
  end;
  PublishHeroFrame(RoleBitmaps[0]);
  UpdateRoleCaption(0);

  StepLabels[0] := UiLabel(WizardForm, '安装准备', 400, 88, 70, 23, 9);
  LabelControl := UiLabel(WizardForm, '────', 459, 88, 35, 23, 9); LabelControl.Font.Color := $00EFE3DC;
  StepLabels[1] := UiLabel(WizardForm, '安装', 504, 88, 30, 23, 9);
  LabelControl := UiLabel(WizardForm, '────', 538, 88, 35, 23, 9); LabelControl.Font.Color := $00EFE3DC;
  StepLabels[2] := UiLabel(WizardForm, '可选内容', 583, 88, 72, 23, 9);
  LabelControl := UiLabel(WizardForm, '────', 642, 88, 35, 23, 9); LabelControl.Font.Color := $00EFE3DC;
  StepLabels[3] := UiLabel(WizardForm, '完成', 687, 88, 40, 23, 9);
  UiTitle := UiLabel(WizardForm, '', 400, 130, 560, 40, 20); UiTitle.Font.Style := [fsBold];
  UiLead := UiLabel(WizardForm, '', 400, 177, 560, 28, 10); UiLead.Font.Color := $0090786C;
  WizardForm.SelectDirLabel.Visible := False; WizardForm.SelectDirBrowseLabel.Visible := False;
  WizardForm.SelectDirBitmapImage.Visible := False;
  LabelControl := UiLabel(WizardForm.SelectDirPage, '安装位置', 0, 6, 320, 24, 10); LabelControl.Font.Style := [fsBold];
  ResetDirectory := TNewButton.Create(WizardForm); ResetDirectory.Parent := WizardForm.SelectDirPage;
  ResetDirectory.SetBounds(ScaleX(450), 0, ScaleX(110), ScaleY(30)); ResetDirectory.Caption := '恢复默认'; ResetDirectory.OnClick := @ResetDirectoryClick; StyleButton(ResetDirectory, 3);
  ExtractTemporaryFile('path-field.png');
  PathBorder := TBitmapImage.Create(WizardForm); PathBorder.Parent := WizardForm.SelectDirPage;
  PathBorder.SetBounds(0, ScaleY(36), ScaleX(439), ScaleY(45)); PathBorder.Stretch := True; PathBorder.PngImage.LoadFromFile(ExpandConstant('{tmp}\path-field.png'));
  WizardForm.DirEdit.BorderStyle := bsNone; WizardForm.DirEdit.Color := $00FFFCFA;
  WizardForm.DirEdit.Font.Height := -ScaleY(13);
  WizardForm.DirEdit.SetBounds(ScaleX(12), ScaleY(49), ScaleX(415), ScaleY(24));
  WizardForm.DirBrowseButton.SetBounds(ScaleX(449), ScaleY(36), ScaleX(110), ScaleY(45)); WizardForm.DirBrowseButton.Caption := '浏览文件夹…'; StyleButton(WizardForm.DirBrowseButton, 0);
  LabelControl := UiLabel(WizardForm.SelectDirPage, '可直接输入或粘贴路径，也可以浏览文件夹选择。', 0, 90, 560, 30, 8); LabelControl.Font.Color := $00A89081;
  ExtractTemporaryFile('info-box.png');
  InfoBox := TBitmapImage.Create(WizardForm); InfoBox.Parent := WizardForm.SelectDirPage;
  InfoBox.SetBounds(0, ScaleY(245), ScaleX(560), ScaleY(45)); InfoBox.Stretch := True; InfoBox.PngImage.LoadFromFile(ExpandConstant('{tmp}\info-box.png'));
  LabelControl := UiLabel(WizardForm.SelectDirPage, '更新会保留你的设置、聊天记录和已选择的伙伴。', 44, 259, 500, 24, 9); LabelControl.Font.Color := $009C8070;
  DownloadCompanions := TNewCheckBox.Create(WizardForm); DownloadCompanions.Parent := WizardForm.SelectDirPage;
  DownloadCompanions.SetBounds(0, ScaleY(126), ScaleX(480), ScaleY(25));
  DownloadCompanions.Caption := '  下载全量角色包'; DownloadCompanions.Checked := True;
  DownloadCompanions.Font.Height := -ScaleY(14); DownloadCompanions.Font.Color := $00492D20;
  LabelControl := UiLabel(WizardForm.SelectDirPage, '包含五位伙伴的完整动作和节日衣装，下载约 1.5 GB。', 25, 154, 530, 22, 8); LabelControl.Font.Color := $0090786C;
  DownloadCopilot := TNewCheckBox.Create(WizardForm); DownloadCopilot.Parent := WizardForm.SelectDirPage;
  DownloadCopilot.SetBounds(0, ScaleY(178), ScaleX(480), ScaleY(25));
  DownloadCopilot.Caption := '  安装运行依赖'; DownloadCopilot.Checked := True;
  DownloadCopilot.Font.Height := -ScaleY(14); DownloadCopilot.Font.Color := $00492D20;
  LabelControl := UiLabel(WizardForm.SelectDirPage, '安装 GitHub Copilot 运行组件，使用 GitHub Copilot 时需要。', 25, 206, 530, 22, 8); LabelControl.Font.Color := $0090786C;
  WizardForm.DiskSpaceLabel.Parent := WizardForm;
  WizardForm.DiskSpaceLabel.SetBounds(ScaleX(400), ScaleY(578), ScaleX(410), ScaleY(20)); WizardForm.DiskSpaceLabel.Font.Size := 8; WizardForm.DiskSpaceLabel.Font.Color := $00AA968B;
  InitializeCompletionPage;
  WizardForm.NextButton.SetBounds(ScaleX(849), ScaleY(562), ScaleX(110), ScaleY(46)); StyleButton(WizardForm.NextButton, 1);
  WizardForm.CancelButton.SetBounds(ScaleX(849), ScaleY(562), ScaleX(110), ScaleY(46)); WizardForm.CancelButton.Caption := '取消安装'; StyleButton(WizardForm.CancelButton, 0);
  SkipDownloads := TNewButton.Create(WizardForm); SkipDownloads.Parent := WizardForm;
  SkipDownloads.SetBounds(ScaleX(799), ScaleY(562), ScaleX(160), ScaleY(46));
  SkipDownloads.Caption := '跳过剩余下载'; SkipDownloads.OnClick := @SkipDownloadsClick;
  SkipDownloads.Visible := False; StyleButton(SkipDownloads, 3);
  WizardForm.BackButton.Visible := False;
  HeroFadeCallback := CreateCallback(@HeroFadeTick);
  CarouselTimer := SetCarouselTimer(0, 0, 100, CreateCallback(@CarouselTick));
  InitializeHeaderDrag(HeaderPanel, WizardForm);
  WizardForm.OnResize := @RoundInstallerWindow; RoundInstallerWindow(WizardForm);
end;

procedure CurPageChanged(CurPageID: Integer);
var ActiveStep: Integer;
begin
  if WizardSilent then Exit;
  { Inno performs its own final wizard sizing after InitializeWizard. }
  if not NativeSized then begin
    WizardForm.ClientWidth := ScaleX(1000); WizardForm.ClientHeight := ScaleY(636);
    NativeSized := True;
  end;
  if CurPageID = wpInstalling then InitializeInstallPage;
  { Ownership reads can pump COM messages. Disable the controls until
    the initial choices have been loaded. }
  if (CurPageID = wpFinished) and not OptionsLoaded then begin
    WizardForm.NextButton.Enabled := False; FinishLater.Enabled := False;
    FinishDesktop.Enabled := False; FinishStartup.Enabled := False;
  end;
  WizardForm.BackButton.Visible := False;
  FinishLater.Visible := CurPageID = wpFinished;
  CompletionQuiet.Visible := CurPageID = wpFinished; CompletionDivider.Visible := CurPageID = wpFinished;
  SuccessImage.Visible := CurPageID = wpFinished;
  if InstallTarget <> nil then begin
    InstallTarget.Visible := CurPageID = wpInstalling;
    InstallTarget.Caption := '安装至 ' + MinimizePathName(WizardDirValue, InstallTarget.Font, ScaleX(350));
    InstallTarget.Hint := WizardDirValue;
  end;
  WizardForm.CancelButton.Visible := CurPageID <> wpFinished;
  if CurPageID = wpInstalling then WizardForm.CancelButton.Left := ScaleX(849)
  else WizardForm.CancelButton.Left := -ScaleX(500);
  WizardForm.DiskSpaceLabel.Visible := CurPageID = wpSelectDir;
  ActiveStep := 1;
  if CurPageID = wpSelectDir then ActiveStep := 0;
  if CurPageID = wpFinished then ActiveStep := 3;
  HighlightInstallerStep(ActiveStep);
  UiTitle.Top := ScaleY(130); UiLead.Top := ScaleY(177); WizardForm.OuterNotebook.Top := ScaleY(224);
  WizardForm.OuterNotebook.Height := ScaleY(312); WizardForm.InnerNotebook.Height := ScaleY(312);
  if CurPageID = wpSelectDir then begin
    UiTitle.Caption := '安装准备'; UiLead.Caption := '选择安装位置和需要的内容。';
    WizardForm.NextButton.Caption := '开始安装';
  end else if CurPageID = wpFinished then begin
    UiTitle.Top := ScaleY(203); UiLead.Top := ScaleY(250); WizardForm.OuterNotebook.Top := ScaleY(324);
    WizardForm.OuterNotebook.Height := ScaleY(138); WizardForm.InnerNotebook.Height := ScaleY(138);
    WizardForm.NextButton.SetBounds(ScaleX(835), ScaleY(562), ScaleX(124), ScaleY(46));
    UiTitle.Caption := '安装完成，欢迎回家'; UiLead.Caption := '桌面伙伴已准备就绪，现在可以开始陪伴了。';
    if DownloadsIncomplete then CompletionQuiet.Caption := '部分可选内容未安装，可在应用里按需下载。';
    WizardForm.NextButton.Caption := '完成并启动'; LimitFinishCheckboxClicks; LoadFinishOptions;
    if OptionsLoaded and not OptionsLoading then begin
      WizardForm.NextButton.Enabled := True; FinishLater.Enabled := True;
      WizardForm.ActiveControl := WizardForm.NextButton;
    end;
  end else begin
    UiTitle.Caption := '伙伴正在安家'; UiLead.Caption := '稍等片刻，马上就能见面。';
  end;
  RefreshStyledButtons;
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  if WizardSilent or (ProgressFill = nil) or (MaxProgress <= 0) then Exit;
  WizardForm.ProgressGauge.Visible := False;
  ProgressFill.Width := ScaleX(Round((CurProgress * 560.0) / MaxProgress));
  ProgressFill.Visible := ProgressFill.Width > 0;
  StyleSetRegion(ProgressFill.Handle, StyleRegion(0, 0, ProgressFill.Width, ProgressFill.Height, ScaleX(9), ScaleY(9)), True);
  ProgressFill.BringToFront;
  UiPercent.Caption := IntToStr(Round((CurProgress * 100.0) / MaxProgress));
  UiPercent.Left := ScaleX(538) - UiPercent.Width;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = wpWelcome) or (PageID = wpSelectTasks) or (PageID = wpReady);
end;
