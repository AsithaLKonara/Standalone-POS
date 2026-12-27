; XONIT Retail POS — Inno Setup Installer Script (Windows 10/11 x64)
[Setup]
AppName=XONIT Retail POS
AppVersion=5.1.1
AppPublisher=XONIT
SetupIconFile=..\src\RetailPOS.Desktop\Assets\xonit_icon.ico
UninstallDisplayIcon={app}\XONIT.RetailPOS.exe
WizardStyle=modern
DisableProgramGroupPage=auto
DefaultDirName={autopf}\XONIT\RetailPOS
DefaultGroupName=XONIT Retail POS
OutputBaseFilename=XONIT-RetailPOS-Setup-5.1.1
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
CloseApplications=yes
RestartApplications=no

[Dirs]
; Production data lives in ProgramData, never Program Files
; Grant standard Windows users full write access so SQLite WAL never hits Error 8 (readonly database)
Name: "{commonappdata}\XONIT\RetailPOS"; Permissions: users-full
Name: "{commonappdata}\XONIT\RetailPOS\Database"; Permissions: users-full
Name: "{commonappdata}\XONIT\RetailPOS\Backups\daily"; Permissions: users-full
Name: "{commonappdata}\XONIT\RetailPOS\Backups\manual"; Permissions: users-full
Name: "{commonappdata}\XONIT\RetailPOS\Logs"; Permissions: users-full
Name: "{commonappdata}\XONIT\RetailPOS\Config"; Permissions: users-full
Name: "{commonappdata}\XONIT\RetailPOS\Updates"; Permissions: users-full
Name: "{commonappdata}\XONIT\RetailPOS\FiscalQueue"; Permissions: users-full
Name: "{commonappdata}\XONIT\RetailPOS\ImageCache"; Permissions: users-full

[Files]
Source: "..\release\XONIT-RetailPOS-v5.1.1-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\XONIT Retail POS"; Filename: "{app}\XONIT.RetailPOS.exe"; IconFilename: "{app}\app\xonit_icon.ico"
Name: "{group}\XONIT Retail POS (Kiosk)"; Filename: "{app}\XONIT.RetailPOS.exe"; Parameters: "--kiosk"; IconFilename: "{app}\app\xonit_icon.ico"
Name: "{group}\XONIT Retail POS (Watchdog)"; Filename: "powershell.exe"; Parameters: "-ExecutionPolicy Bypass -File ""{app}\scripts\run-watchdog.ps1"" -ExePath ""{app}\XONIT.RetailPOS.exe"""; IconFilename: "{app}\app\xonit_icon.ico"
Name: "{commondesktop}\XONIT Retail POS"; Filename: "{app}\XONIT.RetailPOS.exe"; IconFilename: "{app}\app\xonit_icon.ico"

[Run]
Filename: "{app}\XONIT.RetailPOS.exe"; Description: "Launch XONIT Retail POS"; Flags: nowait postinstall skipifsilent
