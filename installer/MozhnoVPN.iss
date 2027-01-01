; MozhnoVPN — установщик для Windows (Inno Setup 6, бесплатный)
;
; Сборка (локально или в CI, шаг «Build installer» workflow mozhnovpn-windows.yml):
;   1) приложение собрано в ..\dist\app  (MozhnoVPN.exe, AmazTool.exe, bin\xray, geoip.dat, geosite.dat, ...)
;   2) iscc /DMyAppVersion=8.0.15 MozhnoVPN.iss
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
