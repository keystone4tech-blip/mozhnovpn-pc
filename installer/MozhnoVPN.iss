; MozhnoVPN — установщик для Windows (Inno Setup 6, бесплатный)
;
; Сборка (локально или в CI, шаг «Build installer» workflow mozhnovpn-windows.yml):
;   1) приложение собрано в ..\dist\app  (MozhnoVPN.exe, AmazTool.exe, bin\xray, geoip.dat, geosite.dat, ...)
;   2) iscc /DMyAppVersion=8.0.16 MozhnoVPN.iss
; Результат: ..\dist\MozhnoVPN-Setup-<версия>.exe
;
; Что делает установщик:
;   • ставит приложение в %LOCALAPPDATA%\MozhnoVPN (без прав администратора);
;   • создаёт ярлыки «MozhnoVPN» на рабочем столе и в меню Пуск;
;   • регистрирует деинсталлятор в «Установка и удаление программ» (appwiz.cpl);
;   • галочка «Запускать MozhnoVPN при входе в Windows» (HKCU\...\Run);
;   • «Запустить MozhnoVPN» после установки;
;   • при обновлении поверх старой версии НЕ трогает guiConfigs / guiLogs / guiTemps
;     (настройки, HWID, подписка и логи остаются);
;   • поддерживает тихую установку: MozhnoVPN-Setup-<версия>.exe /SILENT (и /VERYSILENT).

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif

#define MyAppName "MozhnoVPN"
#define MyAppPublisher "MozhnoVPN"
#define MyAppExeName "MozhnoVPN.exe"
; Постоянный AppId — обновления ставятся поверх той же установки и видны как одна программа.
#define MyAppId "{{7E2C4B1A-9D3F-4A6E-B5C8-1F0A2D3E4C57}"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoDescription=MozhnoVPN для Windows — установщик
DefaultDirName={localappdata}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
; Установка только для текущего пользователя, без запроса прав администратора.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=MozhnoVPN-Setup-{#MyAppVersion}
SetupIconFile=..\v2rayN\v2rayN.Desktop\Assets\mozhnovpn.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Закрыть запущенный MozhnoVPN перед заменой файлов (Restart Manager), но не перезапускать его сам.
CloseApplications=yes
RestartApplications=no
; При обновлении помнить прежнюю папку и состояние галочек.
UsePreviousAppDir=yes
UsePreviousTasks=yes
AllowNoIcons=yes
SetupLogging=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
russian.AutoStartTask=Запускать MozhnoVPN при входе в Windows

[Tasks]
Name: "autostart"; Description: "{cm:AutoStartTask}"; GroupDescription: "Автозапуск:"; Flags: checkedonce

[Files]
; Всё приложение из staging-папки. Пользовательские данные никогда не поставляются в пакете
; и не перезаписываются; при обновлении Inno Setup перезаписывает только файлы приложения.
Source: "..\dist\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "guiConfigs,guiLogs,guiTemps,*.pdb"

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"

[Registry]
; Автозапуск при входе в Windows (удаляется при снятии галочки/деинсталляции).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Запустить {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Настройки (guiConfigs), логи (guiLogs) и временные файлы (guiTemps) намеренно НЕ удаляются:
; после переустановки подписка, HWID и выбор сервера сохраняются.
Type: filesandordirs; Name: "{app}\guiTemps"

[Code]
// Проверка свободного места. По умолчанию ставим в %LOCALAPPDATA%\MozhnoVPN (диск C:), но если на нём
// меньше ~350 МБ свободно, предлагаем/подставляем папку на другом фиксированном диске с местом
// (например, D:\MozhnoVPN). В тихом режиме (/SILENT /SUPPRESSMSGBOXES) согласие по умолчанию = "Да".
const
  NeedMB = 350;

function GetDiskFreeSpaceExW(lpDirectoryName: String; var lpFreeBytesAvailableToCaller, lpTotalNumberOfBytes, lpTotalNumberOfFreeBytes: Int64): Boolean;
  external 'GetDiskFreeSpaceExW@kernel32.dll stdcall';
function GetDriveTypeW(lpRootPathName: String): Cardinal;
  external 'GetDriveTypeW@kernel32.dll stdcall';

// Свободное место в МБ на диске, где лежит папка Dir (проверяем корень диска — сама папка может ещё не существовать).
function FreeMB(const Dir: String): Int64;
var
  a, t, f: Int64;
  root: String;
begin
  Result := 0;
  if Copy(Dir, 1, 2) = '\\' then
  begin
    Result := 1024 * 1024;   // сетевой путь — не проверяем
    Exit;
  end;
  root := Copy(Dir, 1, 3);
  if GetDiskFreeSpaceExW(root, a, t, f) then
    Result := a div (1024 * 1024);
end;

// Самый свободный фиксированный диск (кроме диска из CurDir): корень + MozhnoVPN.
function BestOtherDrive(const CurDir: String): String;
var
  i: Integer;
  Drives, root, curRoot: String;
  a, t, f, bestFree: Int64;
begin
  Result := '';
  bestFree := 0;
  Drives := 'CDEFGHIJKLMNOPQRSTUVWXYZ';
  curRoot := Copy(CurDir, 1, 2);
  for i := 1 to Length(Drives) do
  begin
    root := Copy(Drives, i, 1) + ':\';
    if CompareText(Copy(root, 1, 2), curRoot) <> 0 then
      if (GetDriveTypeW(root) = 3) and GetDiskFreeSpaceExW(root, a, t, f) then
        if (a div (1024 * 1024) >= NeedMB) and (a > bestFree) then
        begin
          bestFree := a;
          Result := root + 'MozhnoVPN';
        end;
  end;
end;

// При входе на страницу выбора папки (интерактивный мастер) — если на диске по умолчанию мало места,
// сразу подставляем папку на другом диске (напр. D:\MozhnoVPN).
procedure CurPageChanged(CurPageID: Integer);
var
  cand: String;
begin
  if (CurPageID = wpSelectDir) and (not WizardSilent) then
  begin
    if FreeMB(WizardDirValue) < NeedMB then
    begin
      cand := BestOtherDrive(WizardDirValue);
      if cand <> '' then
        WizardForm.DirEdit.Text := cand;
    end;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  cand: String;
  free: Int64;
begin
  Result := True;
  if CurPageID = wpSelectDir then
  begin
    free := FreeMB(WizardDirValue);
    if free < NeedMB then
    begin
      cand := BestOtherDrive(WizardDirValue);
      if cand = '' then
      begin
        if not WizardSilent then
          SuppressibleMsgBox('Недостаточно места на диске для установки MozhnoVPN:' + #13#10 +
                             'нужно около ' + IntToStr(NeedMB) + ' МБ, свободно ' + IntToStr(free) + ' МБ.' + #13#10#13#10 +
                             'Освободите место на этом диске или выберите другую папку.', mbError, MB_OK, IDOK);
        Result := WizardSilent;
      end
      else
      begin
        if WizardSilent then
        begin
          // Тихая установка: сразу переключаем папку на диск с местом и продолжаем (без ожидания клика).
          WizardForm.DirEdit.Text := cand;
          Result := True;
        end
        else if SuppressibleMsgBox('На диске, где выбрана папка установки, недостаточно места:' + #13#10 +
                              'нужно около ' + IntToStr(NeedMB) + ' МБ, свободно ' + IntToStr(free) + ' МБ.' + #13#10#13#10 +
                              'Установить MozhnoVPN в папку ' + cand + ' ?', mbConfirmation, MB_YESNO, IDYES) = IDYES then
        begin
          WizardForm.DirEdit.Text := cand;
          Result := False;
        end
        else
          Result := False;
      end;
    end;
  end;
end;
