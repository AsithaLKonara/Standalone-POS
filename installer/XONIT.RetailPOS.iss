; XONIT Retail POS — Inno Setup Installer Script (Windows 10/11 x64)
[Setup]
AppName=XONIT Retail POS
AppVersion=5.4.5
AppPublisher=XONIT
SetupIconFile=..\src\RetailPOS.Desktop\Assets\xonit_icon.ico
UninstallDisplayIcon={app}\XONIT.RetailPOS.exe
WizardStyle=modern
DisableProgramGroupPage=auto
DefaultDirName={autopf}\XONIT\RetailPOS
DefaultGroupName=XONIT Retail POS
OutputBaseFilename=XONIT-RetailPOS-Setup-5.4.5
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
Source: "..\release\XONIT-RetailPOS-v5.4.5-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\XONIT Retail POS"; Filename: "{app}\XONIT.RetailPOS.exe"; IconFilename: "{app}\app\xonit_icon.ico"
Name: "{group}\XONIT Retail POS (Kiosk)"; Filename: "{app}\XONIT.RetailPOS.exe"; Parameters: "--kiosk"; IconFilename: "{app}\app\xonit_icon.ico"
Name: "{group}\XONIT Retail POS (Watchdog)"; Filename: "powershell.exe"; Parameters: "-ExecutionPolicy Bypass -File ""{app}\scripts\run-watchdog.ps1"" -ExePath ""{app}\XONIT.RetailPOS.exe"""; IconFilename: "{app}\app\xonit_icon.ico"
Name: "{commondesktop}\XONIT Retail POS"; Filename: "{app}\XONIT.RetailPOS.exe"; IconFilename: "{app}\app\xonit_icon.ico"

[Run]
; Recursively grant BUILTIN\Users (SID *S-1-5-32-545) full control over existing & future data files
; so upgrades or prior Admin runs never leave retailpos.db / -wal / -shm read-only (SQLite Error 8).
Filename: "{sys}\icacls.exe"; Parameters: """{commonappdata}\XONIT\RetailPOS"" /grant ""*S-1-5-32-545:(OI)(CI)F"" /T /C /Q"; Flags: runhidden waituntilterminated
Filename: "{sys}\attrib.exe"; Parameters: "-R ""{commonappdata}\XONIT\RetailPOS\*"" /S /D"; Flags: runhidden waituntilterminated
; Launch as the original (non-elevated) user so newly created DB/WAL/SHM files are never Admin-only.
Filename: "{app}\XONIT.RetailPOS.exe"; Description: "Launch XONIT Retail POS"; Flags: nowait postinstall skipifsilent runasoriginaluser
