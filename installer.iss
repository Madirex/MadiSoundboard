#define AppName "Madi Soundboard"
#define AppVersion "0.11.0"

[Setup]
AppId=MadiSoundboard
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Madirex
AppPublisherURL=https://github.com/Madirex/MadiSoundboard
DefaultDirName={autopf}\Madi Soundboard
DefaultGroupName=Madi Soundboard
UsePreviousTasks=no
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
OutputDir={#DistDir}
OutputBaseFilename=MadiSoundboard-Setup-x64
Compression=lzma2
SolidCompression=yes
SetupIconFile=assets\MadiSoundboard.ico
UninstallDisplayIcon={app}\MadiSoundboard.exe
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
spanish.AutoStart=Iniciar Madi Soundboard con Windows
english.AutoStart=Start Madi Soundboard with Windows
spanish.OpenApp=Abrir Madi Soundboard
english.OpenApp=Open Madi Soundboard
spanish.DriverStatus=Configurando el micrófono virtual (VB-CABLE de VB-Audio)…
english.DriverStatus=Setting up the virtual microphone (VB-CABLE by VB-Audio)…
spanish.DriverError=Windows no ha confirmado la instalación de VB-CABLE. Puedes usar Madi Soundboard con auriculares y volver a ejecutar este instalador para reintentar.
english.DriverError=Windows did not confirm the VB-CABLE installation. You can use Madi Soundboard with headphones and run this installer again to retry.
spanish.DriverNotice=Se incluye VB-CABLE de VB-Audio (www.vb-cable.com). Es donationware y acepta contribuciones.
english.DriverNotice=Includes VB-CABLE by VB-Audio (www.vb-cable.com). It is donationware and welcomes contributions.

spanish.MadiCable=Usar el nombre MadiCable en VB-Audio y desactivar la salida adicional de 16 canales
english.MadiCable=Name the VB-Audio endpoints MadiCable and disable the extra 16-channel output

[Tasks]
Name: "madicable"; Description: "{cm:MadiCable}"
Name: "autostart"; Description: "{cm:AutoStart}"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\MadiSoundboard.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\LICENSE*"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DriverArchive}"; DestDir: "{tmp}"; DestName: "VB-CABLE.zip"; Flags: deleteafterinstall

[Icons]
Name: "{autoprograms}\Madi Soundboard"; Filename: "{app}\MadiSoundboard.exe"

[Run]
Filename: "{app}\MadiSoundboard.exe"; Parameters: "--configure-cable"; Tasks: madicable; Flags: runasoriginaluser runhidden
Filename: "{app}\MadiSoundboard.exe"; Parameters: "--enable-startup"; Tasks: autostart; Flags: runasoriginaluser runhidden
Filename: "{app}\MadiSoundboard.exe"; Parameters: "--disable-startup"; Tasks: not autostart; Flags: runasoriginaluser runhidden
Filename: "{app}\MadiSoundboard.exe"; Description: "{cm:OpenApp}"; Check: CanStart; Flags: postinstall unchecked nowait skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\MadiSoundboard.exe"; Parameters: "--disable-startup"; RunOnceId: "DisableAutomaticStart"; Flags: runhidden

[Code]
var
  RestartAudio: Boolean;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: string): string;
begin
  Result := CustomMessage('DriverNotice') + NewLine + NewLine + MemoTasksInfo;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;
  WizardForm.StatusLabel.Caption := CustomMessage('DriverStatus');
  if Exec(ExpandConstant('{app}\MadiSoundboard.exe'),
          '--install-audio "' + ExpandConstant('{tmp}\VB-CABLE.zip') + '"',
          ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    RestartAudio := ResultCode = 10;
    if (ResultCode = 0) or RestartAudio then
      Exit;
  end;
  SuppressibleMsgBox(CustomMessage('DriverError'), mbError, MB_OK, IDOK);
end;

function NeedRestart: Boolean;
begin
  Result := RestartAudio;
end;

function CanStart: Boolean;
begin
  Result := not RestartAudio;
end;
