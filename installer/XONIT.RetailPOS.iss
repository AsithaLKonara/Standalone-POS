; XONIT Retail POS — Inno Setup Installer Script (Windows 10/11 x64)
[Setup]
AppName=XONIT Retail POS
AppVersion=2.0.0
AppPublisher=XONIT
DefaultDirName={autopf}\XONIT\RetailPOS
DefaultGroupName=XONIT Retail POS
OutputBaseFilename=XONIT-RetailPOS-Setup-2.0.0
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
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\XONIT Retail POS"; Filename: "{app}\XONIT.RetailPOS.exe"
Name: "{commondesktop}\XONIT Retail POS"; Filename: "{app}\XONIT.RetailPOS.exe"

[Run]
Filename: "{app}\XONIT.RetailPOS.exe"; Description: "Launch XONIT Retail POS"; Flags: nowait postinstall skipifsilent
