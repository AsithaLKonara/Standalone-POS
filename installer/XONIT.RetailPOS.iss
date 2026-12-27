; XONIT Retail POS — Inno Setup Installer Script (Windows 10/11 x64)
[Setup]
AppName=XONIT Retail POS
AppVersion=5.1.0
AppPublisher=XONIT
SetupIconFile=..\src\RetailPOS.Desktop\Assets\xonit_icon.ico
DefaultDirName={autopf}\XONIT\RetailPOS
DefaultGroupName=XONIT Retail POS
OutputBaseFilename=XONIT-RetailPOS-Setup-5.1.0
Compression=lzma2
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin

[Dirs]
; Production data lives in ProgramData, never Program Files
Name: "{commonappdata}\XONIT\RetailPOS\Database"
Name: "{commonappdata}\XONIT\RetailPOS\Backups\daily"
Name: "{commonappdata}\XONIT\RetailPOS\Backups\manual"
Name: "{commonappdata}\XONIT\RetailPOS\Logs"
Name: "{commonappdata}\XONIT\RetailPOS\Config"
Name: "{commonappdata}\XONIT\RetailPOS\Updates"

[Files]
Source: "..\release\XONIT-RetailPOS-v5.1.0-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\XONIT Retail POS"; Filename: "{app}\XONIT.RetailPOS.exe"; IconFilename: "{app}\app\xonit_icon.ico"
Name: "{group}\XONIT Retail POS (Kiosk)"; Filename: "{app}\XONIT.RetailPOS.exe"; Parameters: "--kiosk"; IconFilename: "{app}\app\xonit_icon.ico"
Name: "{group}\XONIT Retail POS (Watchdog)"; Filename: "powershell.exe"; Parameters: "-ExecutionPolicy Bypass -File ""{app}\scripts\run-watchdog.ps1"" -ExePath ""{app}\XONIT.RetailPOS.exe"""; IconFilename: "{app}\app\xonit_icon.ico"
Name: "{commondesktop}\XONIT Retail POS"; Filename: "{app}\XONIT.RetailPOS.exe"; IconFilename: "{app}\app\xonit_icon.ico"

[Run]
Filename: "{app}\XONIT.RetailPOS.exe"; Description: "Launch XONIT Retail POS"; Flags: nowait postinstall skipifsilent
