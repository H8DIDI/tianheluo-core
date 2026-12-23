; 天河落 THL 安装程序（Inno Setup 6）。
; 逻辑与旧的 WinForms 安装程序一致：检查 Revit 是否在运行 → 识别装了哪些 Revit（2018~2027）→
; 把对应版本的宿主复制到 %APPDATA%\Autodesk\Revit\Addins\<年份> → 在「应用和功能」里登记卸载项。
; 构建：python tools/stage_inno_payload.py && iscc /DAppVersion=0.2.9 setup\inno\THL-Setup.iss   → dist\THL-Setup.exe
;
; 命令行（测试 / 批量部署）：
;   THL-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /YEARS=2020,2026 [/MINOR=5] [/APPDATA=目录] [/NOCLOSEAPPLICATIONS]
;   卸载：THL-Setup.exe /UNINSTALL [/VERYSILENT]（旧版本装的也能卸；双击已安装的机器上的 THL-Setup.exe 也会问要不要卸载）
;   Revit 正占着旧的宿主 DLL 时，安装程序用 Windows 自带的 Restart Manager 请 Revit 关闭；不想关就加 /NOCLOSEAPPLICATIONS。
;   不写 /YEARS 时，静默安装会装到检测到的所有 Revit。
;   /MINOR=5：强制把 2025/2026 当成 .5 及以上（.NET 10）；不写则看 Revit 自己的 runtimeconfig 与版本号。
;   Revit 2027 起只有 .NET 10，直接装 net10 那套。

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{74985765-E768-41CC-8E56-7306C4F47B0B}
AppName=Tianheluo THL
AppVersion={#AppVersion}
AppVerName=Tianheluo THL {#AppVersion}
AppPublisher=didi
AppPublisherURL=https://tianheluo.com
AppSupportURL=https://tianheluo.com/contact
AppUpdatesURL=https://tianheluo.com/install
DefaultDirName={code:AppDataDir}\Tianheluo\Setup
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
OutputDir=..\..\dist
OutputBaseFilename=THL-Setup
SetupIconFile=thl.ico
UninstallDisplayIcon={app}\thl.ico
UninstallDisplayName=天河落 THL（Revit 插件宿主）
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
VersionInfoVersion={#AppVersion}
VersionInfoCompany=didi
VersionInfoProductName=Tianheluo THL
VersionInfoProductVersion={#AppVersion}
VersionInfoDescription=Tianheluo THL setup
VersionInfoCopyright=(c) 2026 didi
CloseApplications=yes
CloseApplicationsFilter=*.dll
RestartApplications=no

[Languages]
; 先加载英文默认文本，再用 Chinese.isl 覆盖已翻译的条目（没翻译到的条目退回英文）
Name: "chs"; MessagesFile: "compiler:Default.isl,Chinese.isl"

[Files]
Source: "thl.ico"; DestDir: "{app}"; Flags: ignoreversion
; ---- Revit 2018 ~ 2024：.NET Framework 版（net472）；Revit 2025 / 2026：.NET 8（.0~.4）或 .NET 10（.5 起）；Revit 2027：.NET 10 ----
Source: "payload\builds\net472\THL\*"; DestDir: "{code:AddinsDir|2018}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2018', 'net472')
Source: "payload\builds\net472\THL.addin"; DestDir: "{code:AddinsDir|2018}"; Flags: ignoreversion; Check: Want('2018', 'net472')
Source: "payload\builds\net472\THL\*"; DestDir: "{code:AddinsDir|2019}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2019', 'net472')
Source: "payload\builds\net472\THL.addin"; DestDir: "{code:AddinsDir|2019}"; Flags: ignoreversion; Check: Want('2019', 'net472')
Source: "payload\builds\net472\THL\*"; DestDir: "{code:AddinsDir|2020}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2020', 'net472')
Source: "payload\builds\net472\THL.addin"; DestDir: "{code:AddinsDir|2020}"; Flags: ignoreversion; Check: Want('2020', 'net472')
Source: "payload\builds\net472\THL\*"; DestDir: "{code:AddinsDir|2021}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2021', 'net472')
Source: "payload\builds\net472\THL.addin"; DestDir: "{code:AddinsDir|2021}"; Flags: ignoreversion; Check: Want('2021', 'net472')
Source: "payload\builds\net472\THL\*"; DestDir: "{code:AddinsDir|2022}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2022', 'net472')
Source: "payload\builds\net472\THL.addin"; DestDir: "{code:AddinsDir|2022}"; Flags: ignoreversion; Check: Want('2022', 'net472')
Source: "payload\builds\net472\THL\*"; DestDir: "{code:AddinsDir|2023}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2023', 'net472')
Source: "payload\builds\net472\THL.addin"; DestDir: "{code:AddinsDir|2023}"; Flags: ignoreversion; Check: Want('2023', 'net472')
Source: "payload\builds\net472\THL\*"; DestDir: "{code:AddinsDir|2024}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2024', 'net472')
Source: "payload\builds\net472\THL.addin"; DestDir: "{code:AddinsDir|2024}"; Flags: ignoreversion; Check: Want('2024', 'net472')
Source: "payload\builds\net8\THL\*"; DestDir: "{code:AddinsDir|2025}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2025', 'net8')
Source: "payload\builds\net8\THL.addin"; DestDir: "{code:AddinsDir|2025}"; Flags: ignoreversion; Check: Want('2025', 'net8')
Source: "payload\builds\net10\THL\*"; DestDir: "{code:AddinsDir|2025}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2025', 'net10')
Source: "payload\builds\net10\THL.addin"; DestDir: "{code:AddinsDir|2025}"; Flags: ignoreversion; Check: Want('2025', 'net10')
Source: "payload\builds\net8\THL\*"; DestDir: "{code:AddinsDir|2026}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2026', 'net8')
Source: "payload\builds\net8\THL.addin"; DestDir: "{code:AddinsDir|2026}"; Flags: ignoreversion; Check: Want('2026', 'net8')
Source: "payload\builds\net10\THL\*"; DestDir: "{code:AddinsDir|2026}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2026', 'net10')
Source: "payload\builds\net10\THL.addin"; DestDir: "{code:AddinsDir|2026}"; Flags: ignoreversion; Check: Want('2026', 'net10')
Source: "payload\builds\net10\THL\*"; DestDir: "{code:AddinsDir|2027}\THL"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: Want('2027', 'net10')
Source: "payload\builds\net10\THL.addin"; DestDir: "{code:AddinsDir|2027}"; Flags: ignoreversion; Check: Want('2027', 'net10')

[InstallDelete]
; 先清掉旧的 THL 目录，避免残留旧版本文件
Type: filesandordirs; Name: "{code:AddinsDir|2018}\THL"; Check: WantYear('2018')
Type: filesandordirs; Name: "{code:AddinsDir|2019}\THL"; Check: WantYear('2019')
Type: filesandordirs; Name: "{code:AddinsDir|2020}\THL"; Check: WantYear('2020')
Type: filesandordirs; Name: "{code:AddinsDir|2021}\THL"; Check: WantYear('2021')
Type: filesandordirs; Name: "{code:AddinsDir|2022}\THL"; Check: WantYear('2022')
Type: filesandordirs; Name: "{code:AddinsDir|2023}\THL"; Check: WantYear('2023')
Type: filesandordirs; Name: "{code:AddinsDir|2024}\THL"; Check: WantYear('2024')
Type: filesandordirs; Name: "{code:AddinsDir|2025}\THL"; Check: WantYear('2025')
Type: filesandordirs; Name: "{code:AddinsDir|2026}\THL"; Check: WantYear('2026')
Type: filesandordirs; Name: "{code:AddinsDir|2027}\THL"; Check: WantYear('2027')
; AI 端口已并进宿主：删掉以前单独装的「天河落 AI 端口」（THL.Mcp），避免两个端口抢同一个实例登记
Type: files; Name: "{code:AddinsDir|2018}\THL.Mcp.addin"; Check: WantYear('2018')
Type: filesandordirs; Name: "{code:AddinsDir|2018}\THL.Mcp"; Check: WantYear('2018')
Type: files; Name: "{code:AddinsDir|2019}\THL.Mcp.addin"; Check: WantYear('2019')
Type: filesandordirs; Name: "{code:AddinsDir|2019}\THL.Mcp"; Check: WantYear('2019')
Type: files; Name: "{code:AddinsDir|2020}\THL.Mcp.addin"; Check: WantYear('2020')
Type: filesandordirs; Name: "{code:AddinsDir|2020}\THL.Mcp"; Check: WantYear('2020')
Type: files; Name: "{code:AddinsDir|2021}\THL.Mcp.addin"; Check: WantYear('2021')
Type: filesandordirs; Name: "{code:AddinsDir|2021}\THL.Mcp"; Check: WantYear('2021')
Type: files; Name: "{code:AddinsDir|2022}\THL.Mcp.addin"; Check: WantYear('2022')
Type: filesandordirs; Name: "{code:AddinsDir|2022}\THL.Mcp"; Check: WantYear('2022')
Type: files; Name: "{code:AddinsDir|2023}\THL.Mcp.addin"; Check: WantYear('2023')
Type: filesandordirs; Name: "{code:AddinsDir|2023}\THL.Mcp"; Check: WantYear('2023')
Type: files; Name: "{code:AddinsDir|2024}\THL.Mcp.addin"; Check: WantYear('2024')
Type: filesandordirs; Name: "{code:AddinsDir|2024}\THL.Mcp"; Check: WantYear('2024')
Type: files; Name: "{code:AddinsDir|2025}\THL.Mcp.addin"; Check: WantYear('2025')
Type: filesandordirs; Name: "{code:AddinsDir|2025}\THL.Mcp"; Check: WantYear('2025')
Type: files; Name: "{code:AddinsDir|2026}\THL.Mcp.addin"; Check: WantYear('2026')
Type: filesandordirs; Name: "{code:AddinsDir|2026}\THL.Mcp"; Check: WantYear('2026')

[UninstallDelete]
; 卸载时把整个 THL 目录（含宿主自更新产生的文件）一起删掉；插件和数据仍保留在 %APPDATA%\Tianheluo
Type: filesandordirs; Name: "{code:AddinsDir|2018}\THL"
Type: filesandordirs; Name: "{code:AddinsDir|2019}\THL"
Type: filesandordirs; Name: "{code:AddinsDir|2020}\THL"
Type: filesandordirs; Name: "{code:AddinsDir|2021}\THL"
Type: filesandordirs; Name: "{code:AddinsDir|2022}\THL"
Type: filesandordirs; Name: "{code:AddinsDir|2023}\THL"
Type: filesandordirs; Name: "{code:AddinsDir|2024}\THL"
Type: filesandordirs; Name: "{code:AddinsDir|2025}\THL"
Type: filesandordirs; Name: "{code:AddinsDir|2026}\THL"
Type: filesandordirs; Name: "{code:AddinsDir|2027}\THL"
Type: files; Name: "{code:AddinsDir|2018}\THL.addin"
Type: files; Name: "{code:AddinsDir|2019}\THL.addin"
Type: files; Name: "{code:AddinsDir|2020}\THL.addin"
Type: files; Name: "{code:AddinsDir|2021}\THL.addin"
Type: files; Name: "{code:AddinsDir|2022}\THL.addin"
Type: files; Name: "{code:AddinsDir|2023}\THL.addin"
Type: files; Name: "{code:AddinsDir|2024}\THL.addin"
Type: files; Name: "{code:AddinsDir|2025}\THL.addin"
Type: files; Name: "{code:AddinsDir|2026}\THL.addin"
Type: files; Name: "{code:AddinsDir|2027}\THL.addin"

[CustomMessages]
chs.YearPageTitle=选择要安装到哪个 Revit
chs.YearPageDesc=已自动检测到的 Revit 已勾选。装了几个就可以同时装几个。
chs.Detected=（已检测到）
chs.NotDetected=（未检测到）
chs.NoYear=请至少选择一个 Revit 版本。
chs.Ask10=没能自动判断 Revit %1 的更新版本。%n%n你的 Revit %1 是 %1.5 或更高的版本吗？%n（是：.NET 10；否：%1.0 ~ %1.4，.NET 8）
chs.AlreadyInstalled=检测到这台电脑上已经安装了天河落 THL。%n%n点「是」：卸载（已安装的插件和数据会保留）%n点「否」：继续，覆盖安装 / 升级%n点「取消」：退出%n%n卸载前请先关闭 Revit。
chs.UninstallDone=已卸载天河落 THL。已安装的插件和数据仍保留在 %APPDATA%\Tianheluo，不需要的话可以手动删除这个文件夹。
chs.UninstallBusy=有文件正在被占用，没能删干净。请先关闭 Revit，然后再运行一次本程序选择卸载。
chs.FinishNote=安装完成。下一步：打开 Revit，顶部会出现「天河落」选项卡。%n%n如果安装时 Revit 正开着，请重启 Revit 后再看。首次打开时 Revit 会弹出加载项安全提示，请选「始终加载」。%n%n如果提示无法运行外部应用程序，请把 %APPDATA%\Tianheluo\Revit<年份>\logs\startup.log 发给供应商（Revit 2026 在 %APPDATA%\Tianheluo\logs）。

[Code]
const
  AllYears = '2027,2026,2025,2024,2023,2022,2021,2020,2019,2018';
  DRIVE_FIXED = 3;

var
  YearPage: TInputOptionWizardPage;
  Years: TStringList;       // 全部年份
  RevitExe: TStringList;    // 与 Years 同序：检测到的 Revit.exe 路径，没检测到为空
  Builds: TStringList;      // 与 Years 同序：选定的构建（net472 / net8 / net10），没选为空

function GetDriveType(RootPath: String): Cardinal;
  external 'GetDriveTypeW@kernel32.dll stdcall';

function AppDataDir(Param: String): String;
begin
  Result := ExpandConstant('{param:APPDATA|{userappdata}}');
end;

function AddinsDir(Param: String): String;
begin
  Result := AppDataDir('') + '\Autodesk\Revit\Addins\' + Param;
end;

function YearIndex(Year: String): Integer;
begin
  Result := Years.IndexOf(Year);
end;

function WantYear(Year: String): Boolean;
var i: Integer;
begin
  i := YearIndex(Year);
  Result := (i >= 0) and (Builds[i] <> '');
end;

function Want(Year, Build: String): Boolean;
var i: Integer;
begin
  i := YearIndex(Year);
  Result := (i >= 0) and (Builds[i] = Build);
end;

{ ---------- 检测 Revit ---------- }
function FindInUninstall(Root: Integer; Year: String): String;
var
  Sub, Name, Loc: String;
  Names: TArrayOfString;
  i: Integer;
begin
  Result := '';
  Sub := 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall';
  if not RegGetSubkeyNames(Root, Sub, Names) then Exit;
  for i := 0 to GetArrayLength(Names) - 1 do
  begin
    if RegQueryStringValue(Root, Sub + '\' + Names[i], 'DisplayName', Name) and
       (Pos('Revit', Name) > 0) and (Pos(Year, Name) > 0) and
       RegQueryStringValue(Root, Sub + '\' + Names[i], 'InstallLocation', Loc) and (Loc <> '') then
    begin
      if FileExists(AddBackslash(Loc) + 'Revit.exe') then
      begin
        Result := AddBackslash(Loc) + 'Revit.exe';
        Exit;
      end;
    end;
  end;
end;

function FindOnDisks(Year: String): String;
var
  n: Integer;
  Root: String;
  Subs: array[0..2] of String;
  k: Integer;
begin
  Result := '';
  Subs[0] := 'Program Files\Autodesk\Revit ' + Year + '\Revit.exe';
  Subs[1] := 'Program Files (x86)\Autodesk\Revit ' + Year + '\Revit.exe';
  Subs[2] := 'Autodesk\Revit ' + Year + '\Revit.exe';
  for n := 0 to 23 do
  begin
    Root := Chr(Ord('C') + n) + ':\';
    if GetDriveType(Root) = DRIVE_FIXED then
      for k := 0 to 2 do
        if FileExists(Root + Subs[k]) then
        begin
          Result := Root + Subs[k];
          Exit;
        end;
  end;
end;

function FindRevit(Year: String): String;
begin
  Result := FindInUninstall(HKLM64, Year);
  if Result = '' then Result := FindInUninstall(HKLM32, Year);
  if Result = '' then Result := FindOnDisks(Year);
end;

{ 2025 / 2026：Revit 目录里的 runtimeconfig 写着实际用的 .NET；读不到再看小版本号。返回 net10 / net8 / '' }
function DotnetOf(Exe: String): String;
var
  Dir, Txt: String;
  Raw: AnsiString;
  Names: array[0..2] of String;
  i: Integer;
  Ver: String;
  Minor, p: Integer;
begin
  Result := '';
  Dir := ExtractFilePath(Exe);
  Names[0] := 'AddInJournalEngine.runtimeconfig.json';
  Names[1] := 'APIUIAPI.runtimeconfig.json';
  Names[2] := 'AdApplicationFrame.runtimeconfig.json';
  for i := 0 to 2 do
    if FileExists(Dir + Names[i]) and LoadStringFromFile(Dir + Names[i], Raw) then
    begin
      Txt := String(Raw);
      if Pos('"net10', Txt) > 0 then begin Result := 'net10'; Exit; end;
      if Pos('"net8', Txt) > 0 then begin Result := 'net8'; Exit; end;
    end;
  if GetVersionNumbersString(Exe, Ver) then
  begin
    { 形如 25.5.10.17：第二段是小版本 }
    p := Pos('.', Ver);
    if p > 0 then
    begin
      Delete(Ver, 1, p);
      p := Pos('.', Ver);
      if p > 0 then Ver := Copy(Ver, 1, p - 1);
      Minor := StrToIntDef(Ver, -1);
      if Minor >= 5 then Result := 'net10'
      else if Minor >= 0 then Result := 'net8';
    end;
  end;
end;

function BuildFor(Year: String; Exe: String): String;
var Forced: String;
begin
  if StrToInt(Year) <= 2024 then begin Result := 'net472'; Exit; end;
  { Revit 2027 起只有 .NET 10 }
  if StrToInt(Year) >= 2027 then begin Result := 'net10'; Exit; end;
  Forced := ExpandConstant('{param:MINOR|}');
  if Forced <> '' then
  begin
    if StrToIntDef(Forced, 0) >= 5 then Result := 'net10' else Result := 'net8';
    Exit;
  end;
  Result := '';
  if Exe <> '' then Result := DotnetOf(Exe);
  if Result = '' then
  begin
    { 没检测到 Revit 或判断不出：问用户 }
    if WizardSilent then
      Result := 'net10'
    else if MsgBox(FmtMessage(CustomMessage('Ask10'), [Year]), mbConfirmation, MB_YESNO) = IDYES then
      Result := 'net10'
    else
      Result := 'net8';
  end;
end;

{ ---------- 已安装检测 / 卸载（旧版本装的也能卸） ---------- }
const
  UninstKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{74985765-E768-41CC-8E56-7306C4F47B0B}_is1';

function HasSwitch(Name: String): Boolean;
var i: Integer;
begin
  Result := False;
  for i := 1 to ParamCount do
    if CompareText(ParamStr(i), '/' + Name) = 0 then Result := True;
end;

function IsInstalled: Boolean;
var
  L: TStringList;
  i: Integer;
begin
  Result := RegKeyExists(HKCU, UninstKey);
  if Result then Exit;
  L := TStringList.Create;
  try
    L.CommaText := AllYears;
    for i := 0 to L.Count - 1 do
      if FileExists(AddinsDir(L[i]) + '\THL.addin') or DirExists(AddinsDir(L[i]) + '\THL') then
      begin
        Result := True;
        Exit;
      end;
  finally
    L.Free;
  end;
end;

{ 删掉各个 Revit 年份下的 THL 文件夹和 THL.addin（任何版本装的都是这个位置），返回是否全部删干净 }
function RemoveHostFiles: Boolean;
var
  L: TStringList;
  i: Integer;
  Dir, Addin: String;
begin
  Result := True;
  L := TStringList.Create;
  try
    L.CommaText := AllYears;
    for i := 0 to L.Count - 1 do
    begin
      Dir := AddinsDir(L[i]) + '\THL';
      Addin := AddinsDir(L[i]) + '\THL.addin';
      if DirExists(Dir) then
        if not DelTree(Dir, True, True, True) then Result := False;
      if FileExists(Addin) then
        if not DeleteFile(Addin) then Result := False;
    end;
  finally
    L.Free;
  end;
end;

{ 卸载：有本安装程序留下的卸载程序就先让它跑（清登记项），再把所有年份的文件清一遍；
  旧版本（0.2.9 及以前）没有卸载程序，只靠第二步清文件。插件和数据（%APPDATA%\Tianheluo）保留。 }
function DoUninstall(Silent: Boolean): Boolean;
var
  Cmd, Args: String;
  rc: Integer;
begin
  if RegQueryStringValue(HKCU, UninstKey, 'UninstallString', Cmd) then
  begin
    Cmd := RemoveQuotes(Cmd);
    if FileExists(Cmd) then
    begin
      if Silent then Args := '/VERYSILENT /SUPPRESSMSGBOXES' else Args := '/SILENT';
      Exec(Cmd, Args + ' /APPDATA="' + AppDataDir('') + '"', '', SW_SHOW, ewWaitUntilTerminated, rc);
    end else
      RegDeleteKeyIncludingSubkeys(HKCU, UninstKey);
  end;
  Result := RemoveHostFiles;
end;

function InitializeSetup: Boolean;
var
  Silent: Boolean;
  Ans: Integer;
begin
  Result := True;
  Silent := HasSwitch('VERYSILENT') or HasSwitch('SILENT');
  if HasSwitch('UNINSTALL') then
  begin
    { 命令行卸载：THL-Setup.exe /UNINSTALL [/VERYSILENT] }
    if (not DoUninstall(Silent)) and (not Silent) then
      MsgBox(CustomMessage('UninstallBusy'), mbError, MB_OK)
    else if not Silent then
      MsgBox(CustomMessage('UninstallDone'), mbInformation, MB_OK);
    Result := False;
    Exit;
  end;
  if (not Silent) and IsInstalled then
  begin
    Ans := MsgBox(CustomMessage('AlreadyInstalled'), mbConfirmation, MB_YESNOCANCEL);
    if Ans = IDYES then
    begin
      if DoUninstall(False) then MsgBox(CustomMessage('UninstallDone'), mbInformation, MB_OK)
      else MsgBox(CustomMessage('UninstallBusy'), mbError, MB_OK);
      Result := False;
    end
    else if Ans = IDCANCEL then Result := False;
  end;
end;

{ ---------- 选择年份页 ---------- }
procedure ResolveBuilds;
var i: Integer;
begin
  for i := 0 to Years.Count - 1 do
    if YearPage.Values[i] then Builds[i] := BuildFor(Years[i], RevitExe[i])
    else Builds[i] := '';
end;

function AnyYear: Boolean;
var i: Integer;
begin
  Result := False;
  for i := 0 to Years.Count - 1 do
    if YearPage.Values[i] then Result := True;
end;

procedure InitializeWizard;
var
  i: Integer;
  Y, Exe, Tag: String;
  Want_: String;
begin
  Years := TStringList.Create;
  RevitExe := TStringList.Create;
  Builds := TStringList.Create;
  Years.CommaText := AllYears;
  Want_ := ',' + ExpandConstant('{param:YEARS|}') + ',';

  YearPage := CreateInputOptionPage(wpWelcome, CustomMessage('YearPageTitle'), CustomMessage('YearPageDesc'), '', False, False);
  for i := 0 to Years.Count - 1 do
  begin
    Y := Years[i];
    Exe := FindRevit(Y);
    RevitExe.Add(Exe);
    Builds.Add('');
    if Exe <> '' then Tag := CustomMessage('Detected') else Tag := CustomMessage('NotDetected');
    YearPage.Add('Revit ' + Y + '  ' + Tag);
    if ExpandConstant('{param:YEARS|}') <> '' then
      YearPage.Values[i] := Pos(',' + Y + ',', Want_) > 0
    else
      YearPage.Values[i] := Exe <> '';
  end;
  { 静默安装没有「下一步」，这里直接按命令行 / 检测结果决定要装哪些构建 }
  if WizardSilent then ResolveBuilds;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  { 静默安装没有界面，直接按命令行 / 检测结果决定 }
  if (YearPage <> nil) and (PageID = YearPage.ID) and WizardSilent then Result := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = YearPage.ID then
  begin
    if not AnyYear then
    begin
      MsgBox(CustomMessage('NoYear'), mbError, MB_OK);
      Result := False;
      Exit;
    end;
    ResolveBuilds;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpFinished then
    WizardForm.FinishedLabel.Caption := CustomMessage('FinishNote');
end;
