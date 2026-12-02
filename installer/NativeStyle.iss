{ Nonzero-alpha native buttons preserve hit testing, keyboard and accessibility.
  Their themed appearance is drawn below them with deterministic artwork. }
type
  TStyledButton = record
    Button: TNewButton;
    Surface: TBitmapImage;
    LabelControl: TLabel;
    Window: HWND;
    Hovered: Boolean;
    Kind, LastState: Integer;
  end;
  TButtonMouseTracking = record
    Size, Flags: LongWord;
    Window: HWND;
    HoverTime: LongWord;
  end;
var
  StyledButtons: array of TStyledButton;
  PrimarySurfaces, SecondarySurfaces, LinkSurfaces: array[0..3] of TPngImage;
  ChromeSurfaces: array[1..3] of TPngImage;
  CloseSurfaces: array[0..4] of TPngImage;
  StyledButtonCallback: LongWord;
  HeaderPreviousProc: LongWord;
  DragHeader, DragForm: HWND;

function StyleGetLong(Window: HWND; Index: Integer): LongWord; external 'GetWindowLongW@user32.dll stdcall';
function StyleSetLong(Window: HWND; Index: Integer; Value: LongWord): LongWord; external 'SetWindowLongW@user32.dll stdcall';
function StyleAlpha(Window: HWND; Key: LongWord; Alpha: Byte; Flags: LongWord): Boolean; external 'SetLayeredWindowAttributes@user32.dll stdcall';
function StyleGetFocus: HWND; external 'GetFocus@user32.dll stdcall';
function StyleRegion(Left, Top, Right, Bottom, RX, RY: Integer): LongWord; external 'CreateRoundRectRgn@gdi32.dll stdcall';
function StyleSetRegion(Window: HWND; Region: LongWord; Redraw: Boolean): Integer; external 'SetWindowRgn@user32.dll stdcall';
function StyleCombineRegion(Destination, First, Second: LongWord; Mode: Integer): Integer; external 'CombineRgn@gdi32.dll stdcall';
function StyleDeleteObject(Handle: LongWord): Boolean; external 'DeleteObject@gdi32.dll stdcall';
function StyleReleaseCapture: Boolean; external 'ReleaseCapture@user32.dll stdcall';
function StyleShowWindow(Window: HWND; Command: Integer): Boolean; external 'ShowWindow@user32.dll stdcall';
function StyleCallProc(Previous: LongWord; Window: HWND; Msg, WParam, LParam: LongWord): Longint; external 'CallWindowProcW@user32.dll stdcall';
function StyleIsWindow(Window: HWND): Boolean; external 'IsWindow@user32.dll stdcall';
function StyleWindowEnabled(Window: HWND): Boolean; external 'IsWindowEnabled@user32.dll stdcall';
function StyleTrackMouse(var Tracking: TButtonMouseTracking): Boolean; external 'TrackMouseEvent@user32.dll stdcall';
function StyleSubclass(Window: HWND; Callback, Id, Data: LongWord): Boolean; external 'SetWindowSubclass@comctl32.dll stdcall';
function StyleRemoveSubclass(Window: HWND; Callback, Id: LongWord): Boolean; external 'RemoveWindowSubclass@comctl32.dll stdcall';
function StyleDefaultSubclass(Window: HWND; Msg, WParam, LParam: LongWord): Longint; external 'DefSubclassProc@comctl32.dll stdcall';

function ReadSurface(Name: String): TPngImage;
begin
  ExtractTemporaryFile(Name + '.png'); Result := TPngImage.Create;
  Result.LoadFromFile(ExpandConstant('{tmp}\') + Name + '.png');
end;

procedure UpdateStyledButton(Index: Integer);
var State, Kind: Integer; Image: TPngImage; Ink: TColor; Pointer: TCursor; Window: HWND;
begin
  Window := StyledButtons[Index].Window;
  if Window = 0 then Exit;
  Kind := StyledButtons[Index].Kind;
  State := 0; Pointer := crHandPoint; Ink := $00774D36;
  if not StyleWindowEnabled(Window) or not StyleWindowEnabled(WizardForm.Handle) then begin
    State := 4; Pointer := crDefault; StyledButtons[Index].Hovered := False;
  end else if (SendMessage(Window, $F2, 0, 0) and 4) <> 0 then State := 3
  else if StyledButtons[Index].Hovered then State := 2
  else if StyleGetFocus = Window then State := 1;
  if State = StyledButtons[Index].LastState then Exit;
  StyledButtons[Index].LastState := State;
  if Kind = 5 then Image := CloseSurfaces[State]
  else if State = 4 then begin Image := SecondarySurfaces[0]; Ink := $00A8A19A; end
  else if Kind = 1 then begin Image := PrimarySurfaces[State]; Ink := clWhite; end
  else if Kind = 3 then begin Image := LinkSurfaces[State]; Ink := $00ED6845; end
  else if Kind >= 4 then begin
    Image := LinkSurfaces[0]; Ink := $007A6251;
    if State > 0 then Image := ChromeSurfaces[State];
  end else Image := SecondarySurfaces[State];
  StyledButtons[Index].Button.Cursor := Pointer;
  StyledButtons[Index].Surface.Cursor := Pointer;
  StyledButtons[Index].LabelControl.Cursor := Pointer;
  StyledButtons[Index].LabelControl.Font.Color := Ink;
  StyledButtons[Index].Surface.PngImage.Assign(Image);
end;

function StyledButtonProc(Window: HWND; Msg, WParam, LParam, Id, Data: LongWord): Longint;
var Index: Integer; Tracking: TButtonMouseTracking;
begin
  Index := Integer(Data);
  if Msg = $82 then begin { WM_NCDESTROY }
    StyleRemoveSubclass(Window, StyledButtonCallback, Id);
    StyledButtons[Index].Window := 0;
    StyledButtons[Index].Hovered := False;
  end else if (Msg = $200) and not StyledButtons[Index].Hovered then begin { WM_MOUSEMOVE }
    StyledButtons[Index].Hovered := True;
    Tracking.Size := SizeOf(Tracking); Tracking.Flags := 2; Tracking.Window := Window; Tracking.HoverTime := 0;
    StyleTrackMouse(Tracking);
  end else if (Msg = $2A3) or (Msg = $18) then StyledButtons[Index].Hovered := False;
  Result := StyleDefaultSubclass(Window, Msg, WParam, LParam);
  if not UiClosing and (StyledButtons[Index].Window = Window) then
    case Msg of
      $7, $8, $A, $18, $1F, $F3, $200, $201, $202, $215, $2A3: UpdateStyledButton(Index);
    end;
end;

procedure RefreshStyledButtons;
var I: Integer; Window: HWND;
begin
  if WizardForm.CurPageID = wpInstalling then WizardForm.CancelButton.Caption := '取消安装';
  for I := 0 to GetArrayLength(StyledButtons)-1 do begin
    StyledButtons[I].Surface.SetBounds(StyledButtons[I].Button.Left, StyledButtons[I].Button.Top, StyledButtons[I].Button.Width, StyledButtons[I].Button.Height);
    StyledButtons[I].LabelControl.SetBounds(StyledButtons[I].Button.Left, StyledButtons[I].Button.Top + (StyledButtons[I].Button.Height - ScaleY(20)) div 2, StyledButtons[I].Button.Width, ScaleY(22));
    StyledButtons[I].Surface.Visible := StyledButtons[I].Button.Visible;
    StyledButtons[I].LabelControl.Visible := StyledButtons[I].Button.Visible and (StyledButtons[I].Kind <> 5);
    StyledButtons[I].LabelControl.Caption := StyledButtons[I].Button.Caption;
    Window := StyledButtons[I].Button.Handle;
    if StyledButtons[I].Window <> Window then begin
      StyledButtons[I].Window := Window;
      StyledButtons[I].LastState := -1;
      StyleSubclass(Window, StyledButtonCallback, 1, I);
    end;
    UpdateStyledButton(I);
    if (StyleGetLong(Window, -20) and $80000) = 0 then begin
      StyleSetLong(Window, -20, StyleGetLong(Window, -20) or $80000);
      StyleAlpha(Window, 0, 1, 2);
    end;
  end;
end;

procedure SurfaceClick(Sender: TObject);
var Index: Integer;
begin
  Index := TBitmapImage(Sender).Tag;
  if StyledButtons[Index].Button.Enabled then
    StyledButtons[Index].Button.OnClick(StyledButtons[Index].Button);
end;

procedure StyleButton(Button: TNewButton; Kind: Integer);
var Count, State: Integer; Suffix: String;
begin
  if StyledButtonCallback = 0 then begin
    StyledButtonCallback := CreateCallback(@StyledButtonProc);
    for State := 0 to 3 do begin
      case State of 0: Suffix := ''; 1: Suffix := '-focus'; 2: Suffix := '-hover'; 3: Suffix := '-pressed'; end;
      PrimarySurfaces[State] := ReadSurface('button-primary' + Suffix);
      SecondarySurfaces[State] := ReadSurface('button-secondary' + Suffix);
      LinkSurfaces[State] := ReadSurface('button-link' + Suffix);
      if State > 0 then ChromeSurfaces[State] := ReadSurface('button-chrome' + Suffix);
      CloseSurfaces[State] := ReadSurface('button-close' + Suffix);
    end;
    CloseSurfaces[4] := ReadSurface('button-close-disabled');
  end;
  Count := GetArrayLength(StyledButtons); SetArrayLength(StyledButtons, Count+1);
  StyledButtons[Count].Button := Button; StyledButtons[Count].Kind := Kind; StyledButtons[Count].LastState := -1;
  StyledButtons[Count].Surface := TBitmapImage.Create(WizardForm); StyledButtons[Count].Surface.Parent := Button.Parent;
  StyledButtons[Count].Surface.SetBounds(Button.Left, Button.Top, Button.Width, Button.Height);
  StyledButtons[Count].Surface.Stretch := True; StyledButtons[Count].Surface.Tag := Count;
  StyledButtons[Count].Surface.OnClick := @SurfaceClick;
  StyledButtons[Count].LabelControl := TLabel.Create(WizardForm); StyledButtons[Count].LabelControl.Parent := Button.Parent;
  StyledButtons[Count].LabelControl.SetBounds(Button.Left, Button.Top + (Button.Height - ScaleY(20)) div 2, Button.Width, ScaleY(22));
  StyledButtons[Count].LabelControl.AutoSize := False; StyledButtons[Count].LabelControl.Alignment := taCenter;
  StyledButtons[Count].LabelControl.Transparent := True; StyledButtons[Count].LabelControl.Font.Size := 10;
  StyledButtons[Count].LabelControl.Font.Height := -ScaleY(13);
  if Kind >= 4 then begin
    StyledButtons[Count].LabelControl.Font.Name := 'Segoe UI';
    StyledButtons[Count].LabelControl.Font.Height := -ScaleY(16);
  end;
  RefreshStyledButtons;
end;

function HeaderDragProc(Window: HWND; Msg, WParam, LParam: LongWord): Longint;
begin
  if Msg = $201 then begin
    StyleReleaseCapture; SendMessage(DragForm, $A1, 2, 0); Result := 0;
  end else Result := StyleCallProc(HeaderPreviousProc, Window, Msg, WParam, LParam);
end;

procedure InitializeHeaderDrag(Header: TPanel; Form: TSetupForm);
begin
  DragHeader := Header.Handle;
  DragForm := Form.Handle;
  HeaderPreviousProc := StyleSetLong(DragHeader, -4, CreateCallback(@HeaderDragProc));
end;

procedure StopHeaderDrag;
begin
  if (HeaderPreviousProc <> 0) and StyleIsWindow(DragHeader) then
    StyleSetLong(DragHeader, -4, HeaderPreviousProc);
  HeaderPreviousProc := 0;
end;

procedure RoundWizardFrame(Form: TSetupForm);
var Border: TPanel; OuterRegion, InnerRegion: LongWord;
begin
  StyleSetRegion(Form.Handle, StyleRegion(0, 0, Form.Width, Form.Height, ScaleX(24), ScaleY(24)), True);
  Border := TPanel(Form.FindComponent('WizardFrameBorder'));
  if Border = nil then begin
    Border := TPanel.Create(Form); Border.Name := 'WizardFrameBorder'; Border.Parent := Form;
    Border.BevelOuter := bvNone; Border.ParentBackground := False; Border.Caption := ''; Border.Enabled := False;
  end;
  if HighContrastActive then Border.Color := clWindowText else Border.Color := $00ECDFD7;
  Border.SetBounds(0, 0, Form.ClientWidth, Form.ClientHeight);
  { A one-device-pixel ring follows the rounded outline; its empty center leaves controls untouched. }
  OuterRegion := StyleRegion(0, 0, Border.Width, Border.Height, ScaleX(24), ScaleY(24));
  InnerRegion := StyleRegion(1, 1, Border.Width-1, Border.Height-1, ScaleX(24)-2, ScaleY(24)-2);
  StyleCombineRegion(OuterRegion, OuterRegion, InnerRegion, 4); { RGN_DIFF }
  StyleDeleteObject(InnerRegion);
  if StyleSetRegion(Border.Handle, OuterRegion, True) = 0 then StyleDeleteObject(OuterRegion);
  Border.BringToFront;
end;

procedure StopNativeStyle;
var I: Integer;
begin
  StopHeaderDrag;
  for I := 0 to GetArrayLength(StyledButtons)-1 do
    if (StyledButtons[I].Window <> 0) and StyleIsWindow(StyledButtons[I].Window) then
      StyleRemoveSubclass(StyledButtons[I].Window, StyledButtonCallback, 1);
  if StyledButtonCallback <> 0 then begin
    for I := 0 to 3 do begin
      if PrimarySurfaces[I] <> nil then PrimarySurfaces[I].Free;
      if SecondarySurfaces[I] <> nil then SecondarySurfaces[I].Free;
      if LinkSurfaces[I] <> nil then LinkSurfaces[I].Free;
    end;
    for I := 1 to 3 do
      if ChromeSurfaces[I] <> nil then ChromeSurfaces[I].Free;
    for I := 0 to 1 do
      if CloseSurfaces[I] <> nil then CloseSurfaces[I].Free;
  end;
end;
