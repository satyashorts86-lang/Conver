; CONVER — установщик (Inno Setup 6)
#define AppVer GetEnv("APP_VERSION")
#if AppVer == ""
  #define AppVer "1.0.0"
#endif

[Setup]
AppId={{9B6A3E52-7C1D-4E8F-A2B4-5D3C1E7F9A20}
AppName=CONVER
AppVersion={#AppVer}
AppPublisher=CONVER
DefaultDirName={autopf}\CONVER
DefaultGroupName=CONVER
UninstallDisplayIcon={app}\CONVER.exe
OutputDir=out
OutputBaseFilename=CONVER-Setup
SetupIconFile=src\Conver\Assets\conver.ico
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
PrivilegesRequiredOverridesAllowed=dialog
DiskSpanning=no

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительно:"
Name: "sendto"; Description: "Добавить CONVER в меню «Отправить»"; GroupDescription: "Дополнительно:"

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\CONVER"; Filename: "{app}\CONVER.exe"
Name: "{group}\Удалить CONVER"; Filename: "{uninstallexe}"
Name: "{autodesktop}\CONVER"; Filename: "{app}\CONVER.exe"; Tasks: desktopicon
Name: "{usersendto}\CONVER"; Filename: "{app}\CONVER.exe"; Tasks: sendto

[Run]
Filename: "{app}\CONVER.exe"; Description: "Запустить CONVER"; Flags: nowait postinstall skipifsilent
