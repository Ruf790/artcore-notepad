; ArtCore Notepad installer — Inno Setup 6.3+
; Build: run build.bat (dotnet build first, then this script). Expects the program in dist\ArtCoreNotepad\.

#define AppName      "ArtCore Notepad"
#define AppVersion   "3.7.1"
#define AppPublisher "ArtCore"
#define AppURL       "https://github.com/Ruf790/artcore-notepad"
#define AppExe       "ArtCoreNotepad.exe"

[Setup]
; Never change AppId: Windows uses it to find the installed copy for updates/uninstall
AppId={{546DEEED-04DC-4D4E-A876-4DDE741ACC6F}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=installer
OutputBaseFilename=ArtCoreNotepad-Setup-{#AppVersion}
SetupIconFile=assets\icon.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
AppCopyright=Copyright (C) 2026 Ruf790 — GNU GPL v3
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
AppMutex=ArtCoreNotepadMutex
CloseApplications=yes
RestartApplications=no
ShowLanguageDialog=auto
UsedUserAreasWarning=no
ChangesAssociations=yes

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
ru.GroupIntegration=Интеграция с Windows:
en.GroupIntegration=Windows integration:
ru.ContextMenu=Пункт «Открыть в ArtCore Notepad» в меню файлов и папок Проводника
en.ContextMenu="Open in ArtCore Notepad" in Explorer's menu of files and folders
ru.OpenIn=Открыть в ArtCore Notepad
en.OpenIn=Open in ArtCore Notepad
ru.FileAssoc=Зарегистрировать как редактор файлов кода и текста (свои значки в Проводнике)
en.FileAssoc=Register as an editor for code and text files (own icons in Explorer)
ru.AppDescription=Редактор текста и кода
en.AppDescription=Text and code editor
ru.EditWith=Изменить в ArtCore Notepad
en.EditWith=Edit with ArtCore Notepad

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "contextmenu"; Description: "{cm:ContextMenu}"; GroupDescription: "{cm:GroupIntegration}"
Name: "fileassoc"; Description: "{cm:FileAssoc}"; GroupDescription: "{cm:GroupIntegration}"

[Files]
Source: "dist\ArtCoreNotepad\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "assets\files\*.ico"; DestDir: "{app}\icons"; Flags: ignoreversion
Source: "LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "THIRD-PARTY.md"; DestDir: "{app}"; DestName: "THIRD-PARTY.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; HKA = HKLM for "all users", HKCU for "just me".
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#AppName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueData: """{app}\{#AppExe}"" ""%1"""
; "Default apps" of Windows lists the program with all its types
Root: HKA; Subkey: "Software\ArtCore\ArtCoreNotepad"; Flags: uninsdeletekey; Tasks: fileassoc
Root: HKA; Subkey: "Software\ArtCore\ArtCoreNotepad\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#AppName}"; Tasks: fileassoc
Root: HKA; Subkey: "Software\ArtCore\ArtCoreNotepad\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "{cm:AppDescription}"; Tasks: fileassoc
Root: HKA; Subkey: "Software\ArtCore\ArtCoreNotepad\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: "{app}\{#AppExe},0"; Tasks: fileassoc
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "{#AppName}"; ValueData: "Software\ArtCore\ArtCoreNotepad\Capabilities"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\*\shell\ArtCoreNotepad"; ValueType: string; ValueData: "{cm:EditWith}"; Flags: uninsdeletekey; Tasks: contextmenu
; .bat and .cmd have their own item (setup-types.iss), always
Root: HKA; Subkey: "Software\Classes\*\shell\ArtCoreNotepad"; ValueType: string; ValueName: "AppliesTo"; ValueData: "NOT (System.FileExtension:=.bat OR System.FileExtension:=.cmd)"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\*\shell\ArtCoreNotepad"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#AppExe},0"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\*\shell\ArtCoreNotepad\command"; ValueType: string; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Directory\shell\ArtCoreNotepad"; ValueType: string; ValueData: "{cm:OpenIn}"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Directory\shell\ArtCoreNotepad"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#AppExe},0"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Directory\shell\ArtCoreNotepad\command"; ValueType: string; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Directory\Background\shell\ArtCoreNotepad"; ValueType: string; ValueData: "{cm:OpenIn}"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Directory\Background\shell\ArtCoreNotepad"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#AppExe},0"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Directory\Background\shell\ArtCoreNotepad\command"; ValueType: string; ValueData: """{app}\{#AppExe}"" ""%V"""; Tasks: contextmenu

#include "setup-types.iss"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; silent update from the program itself: start it again afterwards
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: WizardSilent

[InstallDelete]
Type: filesandordirs; Name: "{app}\themes"

[UninstallDelete]
; Settings, tabs and unsaved texts (%APPDATA%\ArtCoreNotepad) are kept on purpose.
Type: dirifempty; Name: "{app}"
