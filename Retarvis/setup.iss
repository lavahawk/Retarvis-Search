; Installs Retarvis Search for one Windows user, with what it needs: the .NET 8 Desktop Runtime and Everything.
; Each is fetched from its maker only when it is missing, and run only if its maker signed it.
; Made by package.sh:  ISCC /DVersion=<v> /DFiles=<folder> setup.iss
;   /DTest     another name, folder and startup entry, so a trial never touches the real one.
;              setup.exe /need=dotnet,everything /from=http://localhost:8000/ then acts as if they were missing.

#ifdef Test
  #define Name "Retarvis Search Trial"
  #define Id "{{0C7A1E57-3B0D-4C55-9C0E-5A2D7B1F9E02}"
  #define RunValue "RetarvisSearchTrial"
#else
  #define Name "Retarvis Search"
  #define Id "{{0C7A1E57-3B0D-4C55-9C0E-5A2D7B1F9E01}"
  #define RunValue "RetarvisSearch"
#endif
#define Exe "RetarvisSearch.exe"
#define EverythingFile "Everything-1.4.1.1032.x64-Setup.exe"

[Setup]
AppId={#Id}
AppName={#Name}
AppVersion={#Version}
AppPublisher=Retarvis Project
AppPublisherURL=https://github.com/lavahawk/Retarvis-Search
DefaultDirName={localappdata}\Programs\{#Name}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputBaseFilename={#StringChange(Name, " ", "")}Setup_{#Version}
SetupIconFile=..\EverythingToolbar.Launcher\Icons\Medium.ico
UninstallDisplayIcon={app}\{#Exe}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no

[Tasks]
Name: "startup"; Description: "Start with Windows"
Name: "desktopicon"; Description: "Desktop shortcut"; Flags: unchecked

[Files]
Source: "{#Files}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#Name}"; Filename: "{app}\{#Exe}"
Name: "{userdesktop}\{#Name}"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Registry]
; The same entry the app's own "Start with Windows" setting writes.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#RunValue}"; ValueData: """{app}\{#Exe}"""; Flags: uninsdeletevalue; Tasks: startup
#ifndef Test
; "Search with Retarvis" in Explorer, which the app writes itself, by itself or in Retarvis's menu.
Root: HKCU; Subkey: "Software\Classes\*\shell\RetarvisMenu\shell\00_search"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\RetarvisMenu\shell\00_search"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\RetarvisSearch"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\RetarvisSearch"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Drive\shell\RetarvisSearch"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\RetarvisSearch"; Flags: dontcreatekey uninsdeletekey
#endif

#ifndef Test
[Run]
Filename: "{app}\{#Exe}"; Description: "Open {#Name}"; Flags: nowait postinstall; Check: HasDotNet
#endif

[Code]
var
  Page: TDownloadWizardPage;

// Only in a trial build: act as if this one were missing.
function Wanted(Name: String): Boolean;
begin
  Result := False;
#ifdef Test
  Result := Pos(Name, ExpandConstant('{param:need|}')) > 0;
#endif
end;

function HasRuntimeIn(Dir: String): Boolean;
var
  Found: TFindRec;
begin
  Result := FindFirst(Dir + '\shared\Microsoft.WindowsDesktop.App\8.0.*', Found);
  if Result then
    FindClose(Found);
end;

function HasDotNet: Boolean;
begin
  Result := (HasRuntimeIn(ExpandConstant('{commonpf64}\dotnet')) and not IsArm64)
    or HasRuntimeIn(ExpandConstant('{commonpf64}\dotnet\x64'));
end;

function EverythingIn(Root: Integer): Boolean;
var
  Dir: String;
begin
  Result := RegQueryStringValue(Root, 'SOFTWARE\voidtools\Everything', 'InstallLocation', Dir)
    and (FileExists(Dir + '\Everything.exe') or FileExists(Dir + '\Everything64.exe'));
end;

function HasEverything: Boolean;
begin
  Result := EverythingIn(HKLM64) or EverythingIn(HKCU64)
    or FileExists(ExpandConstant('{commonpf64}\Everything\Everything.exe'));
end;

function SignedBy(Path, Maker: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "$s = Get-AuthenticodeSignature -LiteralPath ''' + Path + '''; ' +
    'if ($s.Status -eq ''Valid'' -and $s.SignerCertificate.Subject -match ''(^|, )O=' + Maker + '(,|$)'') { exit 0 } else { exit 1 }"',
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  if not Result then
    Log(Path + ' is not signed by ' + Maker);
end;

// Fetches and runs one installer. Empty when it worked, else what to tell the user.
function Get(Title, Url, Name, Maker, Params, Site: String): String;
var
  Code: Integer;
  Path: String;
begin
  Result := Title + ' could not be installed. Get it from ' + Site;
  Path := ExpandConstant('{tmp}\') + Name;
#ifdef Test
  if ExpandConstant('{param:from|}') <> '' then
    Url := ExpandConstant('{param:from}') + Name;
#endif
  Page.Clear;
  Page.Add(Url, Name, '');
  Page.Show;
  try
    try
      Page.Download;
    except
      Log(Title + ': ' + GetExceptionMessage);
      exit;
    end;
    if not SignedBy(Path, Maker) then
      exit;
    Page.SetText('Installing ' + Title, 'Windows may ask for permission.');
    // Through the shell, so that Windows can ask for administrator rights.
    if ShellExec('', Path, Params, '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then
    begin
      Log(Title + ' setup ended with ' + IntToStr(Code));
      if (Code = 0) or (Code = 3010) or (Code = 1641) then
        Result := '';
    end;
  finally
    Page.Hide;
  end;
end;

procedure InitializeWizard;
begin
  Page := CreateDownloadPage('Getting what {#Name} needs', 'From Microsoft and voidtools', nil);
end;

procedure CurStepChanged(Step: TSetupStep);
var
  Missing: String;
begin
  if Step <> ssPostInstall then
    exit;
  if (not HasDotNet) or Wanted('dotnet') then
  begin
    Missing := Get('.NET 8 Desktop Runtime', 'https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe',
      'windowsdesktop-runtime-win-x64.exe', 'Microsoft Corporation', '/install /quiet /norestart',
      'https://dotnet.microsoft.com/download/dotnet/8.0');
    if Missing <> '' then
      SuppressibleMsgBox(Missing + #13#10#13#10 + '{#Name} can''t start without it.', mbError, MB_OK, IDOK);
  end;
  if (not HasEverything) or Wanted('everything') then
  begin
    Missing := Get('Everything', 'https://www.voidtools.com/{#EverythingFile}', '{#EverythingFile}', 'voidtools PTY LTD',
      '/S -install-options "-install-service -install-run-on-system-startup -disable-run-as-admin -disable-update-notification"',
      'https://www.voidtools.com');
    if Missing <> '' then
      SuppressibleMsgBox(Missing + #13#10#13#10 + 'Apps and games are found without it, files are not.', mbError, MB_OK, IDOK);
  end;
end;

// Only the copy in this folder: another one may be running from somewhere else.
procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Code: Integer;
begin
  if Step = usUninstall then
    Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -NonInteractive -Command "Get-Process RetarvisSearch -ErrorAction Ignore | Where-Object Path -eq ''' +
      ExpandConstant('{app}\{#Exe}') + ''' | Stop-Process -Force; Start-Sleep -Milliseconds 500"',
      '', SW_HIDE, ewWaitUntilTerminated, Code);
end;
