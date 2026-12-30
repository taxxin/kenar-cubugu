; Derleme: once "dotnet build -c Release", sonra ISCC.exe kurulum.iss
#define Surum "1.0.1"

[Setup]
AppId={{7C0B6E1D-3B57-4B0E-9E0C-5D1B7A8F2C41}
AppName=Kenar Çubuğu
AppVersion={#Surum}
AppPublisher=taxxin
DefaultDirName={autopf}\KenarCubugu
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.18362
OutputDir=cikti
OutputBaseFilename=KenarCubugu-Kurulum-{#Surum}
SetupIconFile=app.ico
UninstallDisplayIcon={app}\KenarCubugu.exe
UninstallDisplayName=Kenar Çubuğu
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "baslangic"; Description: "Windows açılınca otomatik başlat"

[Files]
Source: "bin\Release\net48\KenarCubugu.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Kenar Çubuğu"; Filename: "{app}\KenarCubugu.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "KenarCubugu"; ValueData: """{app}\KenarCubugu.exe"""; Tasks: baslangic
; Uygulamanin menusunden sonradan acilmis olabilir; kaldirirken her durumda silinir.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "KenarCubugu"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\KenarCubugu.exe"; Description: "Kenar Çubuğu'nu şimdi başlat"; Flags: nowait postinstall skipifsilent

[Code]
{ Acik cubuk dosyayi kilitler. Her degisiklik aninda kaydedildigi icin kapatmak veri kaybettirmez. /ACIKKALSIN=1 yalnizca deneme icindir. }
procedure CubuguKapat;
var Kod: Integer;
begin
  if ExpandConstant('{param:ACIKKALSIN|0}') = '1' then exit;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im KenarCubugu.exe', '', SW_HIDE, ewWaitUntilTerminated, Kod);
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CubuguKapat;
  Result := '';
end;

procedure CurUninstallStepChanged(Adim: TUninstallStep);
begin
  if Adim = usUninstall then CubuguKapat;
  if (Adim = usPostUninstall) and not UninstallSilent then
    MsgBox('Çubuğa eklediğiniz kısayollar silinmedi. Şu klasörde duruyorlar:' + #13#10#13#10 + GetEnv('USERPROFILE') + '\KenarCubugu\Kisayollar', mbInformation, MB_OK);
end;
