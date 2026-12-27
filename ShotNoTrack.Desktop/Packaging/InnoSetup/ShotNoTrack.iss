; SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
; Inno Setup script for the traditional Win32 Shot No Track desktop installer.
; Build with .github/scripts/build_windows_inno.ps1, which supplies the
; publish layout, license/notice files, version, architecture and output path.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef VersionInfoVersion
  #define VersionInfoVersion "0.1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\..\artifacts\windows\layout-inno-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\..\artifacts\windows\packages"
#endif
#ifndef OutputBaseFilename
  #define OutputBaseFilename "ShotNoTrack-" + AppVersion + "-win-x64-setup"
#endif
#ifndef RepoRoot
  #define RepoRoot "..\..\.."
#endif
#ifndef ArchAllowed
  #define ArchAllowed "x64compatible"
#endif
#ifndef ArchInstall64
  #define ArchInstall64 "x64compatible"
#endif

[Setup]
AppId={{9B6E4C2A-7D31-4F58-A1E9-3C5D8B2F7A64}
AppName=Shot No Track
AppVersion={#AppVersion}
AppVerName=Shot No Track {#AppVersion}
AppPublisher=WinFunan
AppPublisherURL=https://github.com/WinFunan/ShotNoTrack
AppSupportURL=https://github.com/WinFunan/ShotNoTrack/issues
AppUpdatesURL=https://github.com/WinFunan/ShotNoTrack/releases
VersionInfoVersion={#VersionInfoVersion}
VersionInfoCompany=WinFunan
VersionInfoDescription=Shot No Track Installer
VersionInfoProductName=Shot No Track
VersionInfoProductVersion={#VersionInfoVersion}
DefaultDirName={localappdata}\Programs\ShotNoTrack
DefaultGroupName=Shot No Track
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
SetupIconFile={#RepoRoot}\ShotNoTrack\Assets\AppIcon.ico
UninstallDisplayIcon={app}\ShotNoTrack.Desktop.exe
UninstallDisplayName=Shot No Track
LicenseFile={#RepoRoot}\LICENSING.md
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed={#ArchAllowed}
ArchitecturesInstallIn64BitMode={#ArchInstall64}
CloseApplications=yes
RestartApplications=no
AppMutex=Local\ShotNoTrack_Desktop_Singleton
MinVersion=10.0.19041

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Shot No Track"; Filename: "{app}\ShotNoTrack.Desktop.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Shot No Track"; Filename: "{app}\ShotNoTrack.Desktop.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\ShotNoTrack.Desktop.exe"; Description: "{cm:LaunchProgram,Shot No Track}"; Flags: nowait postinstall skipifsilent

; User vaults, preferences and auto-unlock keys under %LOCALAPPDATA%\ShotNoTrack
; are intentionally left untouched by uninstall, matching the MSIX behavior.
