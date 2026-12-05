#ifndef AppVersion
  #error AppVersion must be supplied by scripts/build-installer.ps1
#endif

#ifndef AppNumericVersion
  #error AppNumericVersion must be supplied by scripts/build-installer.ps1
#endif

#ifndef LegacyMcpFiles
  #define LegacyMcpFiles ""
#endif

[Setup]
AppId={{AEF6D778-50DE-4813-8CEA-F853D83AE36E}
AppMutex=Local\QuietShelf.SingleInstance
AppName=一页 Yiye
AppVersion={#AppVersion}
AppVerName=一页 Yiye {#AppVersion}
AppPublisher=Yiye contributors
AppPublisherURL=https://github.com/Anle-He/Yiye
AppSupportURL=https://github.com/Anle-He/Yiye/issues
AppUpdatesURL=https://github.com/Anle-He/Yiye/releases
DefaultDirName={localappdata}\Programs\Yiye
DefaultGroupName=一页 Yiye
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\artifacts\installer
OutputBaseFilename=Yiye-Setup-{#AppVersion}
SetupIconFile=..\src\Yiye.App\Assets\app-icon.ico
UninstallDisplayIcon={app}\Yiye.App.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
CloseApplicationsFilter=Yiye.App.exe
RestartApplications=no
SetupLogging=yes
VersionInfoVersion={#AppNumericVersion}
VersionInfoCompany=Yiye contributors
VersionInfoDescription=一页 Yiye Installer
VersionInfoProductName=一页 Yiye
VersionInfoProductVersion={#AppNumericVersion}

[Languages]
Name: "chinesesimplified"; MessagesFile: "languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\artifacts\win-x64\*"; Excludes: "\mcp\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\artifacts\win-x64\mcp\launch-mcp.cmd"; DestDir: "{app}\mcp"; Flags: ignoreversion
Source: "..\artifacts\win-x64\mcp\versions\*"; DestDir: "{app}\mcp\versions"; Flags: onlyifdoesntexist recursesubdirs createallsubdirs
Source: "..\artifacts\win-x64\mcp\current.txt"; DestDir: "{app}\mcp"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\一页 Yiye"; Filename: "{app}\Yiye.App.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\一页 Yiye"; Filename: "{app}\Yiye.App.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[InstallDelete]
Type: files; Name: "{app}\QuietShelf.App.exe"
Type: files; Name: "{app}\QuietShelf.App.dll"
Type: files; Name: "{app}\QuietShelf.App.deps.json"
Type: files; Name: "{app}\QuietShelf.App.runtimeconfig.json"
Type: files; Name: "{app}\QuietShelf.App.pdb"
Type: files; Name: "{autoprograms}\QuietShelf.lnk"
Type: files; Name: "{autodesktop}\QuietShelf.lnk"

[Run]
Filename: "{app}\Yiye.App.exe"; Description: "{cm:LaunchProgram,一页 Yiye}"; Flags: nowait postinstall skipifsilent

[Code]
function IsPayloadId(const Name: String): Boolean;
var
  Index: Integer;
begin
  Result := False;
  if Length(Name) <> 64 then Exit;
  for Index := 1 to Length(Name) do
    if Pos(Name[Index], '0123456789abcdef') = 0 then Exit;
  Result := True;
end;

function IsRegularDirectory(const Path: String): Boolean;
var
  Entry: TFindRec;
begin
  Result := False;
  if not FindFirst(Path, Entry) then Exit;
  try
    Result := (Entry.Attributes and (FILE_ATTRIBUTE_DIRECTORY or FILE_ATTRIBUTE_REPARSE_POINT)) =
      FILE_ATTRIBUTE_DIRECTORY;
  finally
    FindClose(Entry);
  end;
end;

function RetireExecutable(const Path: String): Boolean;
begin
  { Windows refuses deletion while the executable is mapped by a running process.
    Removing the executable first prevents another client from starting this payload. }
  Result := not FileExists(Path) or DeleteFile(Path);
  if not Result then Log('Keeping in-use MCP executable: ' + Path);
end;

procedure PruneMcpPayloads(const McpDirectory: String);
var
  Current: AnsiString;
  Versions, Payload: String;
  Entry: TFindRec;
begin
  Versions := AddBackslash(McpDirectory) + 'versions';
  if not IsRegularDirectory(McpDirectory) or not IsRegularDirectory(Versions) then Exit;
  if not LoadStringFromFile(AddBackslash(McpDirectory) + 'current.txt', Current) then Exit;
  Current := Trim(Current);
  if not IsPayloadId(Current) or
     not FileExists(AddBackslash(Versions) + Current + '\Yiye.Mcp.exe') then Exit;

  if not FindFirst(AddBackslash(Versions) + '*', Entry) then Exit;
  try
    repeat
      if IsPayloadId(Entry.Name) and (Entry.Name <> Current) and
         ((Entry.Attributes and (FILE_ATTRIBUTE_DIRECTORY or FILE_ATTRIBUTE_REPARSE_POINT)) =
           FILE_ATTRIBUTE_DIRECTORY) then begin
        Payload := AddBackslash(Versions) + Entry.Name;
        if RetireExecutable(AddBackslash(Payload) + 'Yiye.Mcp.exe') then
          if not DelTree(Payload, True, True, True) then Log('Could not fully remove MCP payload: ' + Payload);
      end;
    until not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

procedure PruneLegacyMcpFiles(const AppDirectory: String);
var
  Files: TStringList;
  Index: Integer;
  Path: String;
begin
  Files := TStringList.Create;
  try
    Files.CommaText := '{#LegacyMcpFiles}';
    if Files.IndexOf('Yiye.Mcp.exe') < 0 then Exit;
    if not RetireExecutable(AddBackslash(AppDirectory) + 'Yiye.Mcp.exe') then Exit;
    for Index := 0 to Files.Count - 1 do begin
      Path := AddBackslash(AppDirectory) + Files[Index];
      if FileExists(Path) and not DeleteFile(Path) then Log('Could not remove legacy MCP file: ' + Path);
    end;
  finally
    Files.Free;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then Exit;
  PruneMcpPayloads(ExpandConstant('{app}\mcp'));
  PruneLegacyMcpFiles(ExpandConstant('{app}'));
end;
