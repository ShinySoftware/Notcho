; The Windows installer. Built by the release workflow, once per architecture:
;
;   iscc /DAppVersion=1.2.0 /DFileVersion=1.2.0 /DArch=x64 /DSourceDir=<publish dir> /DOutputDir=<dir> Notcho.iss
;
; Per-user, into %LOCALAPPDATA%\Programs\Notcho, so nobody needs to be an administrator to install
; it, and because the first launch turns on open at login by writing this exe's path into the HKCU Run
; key: the path has to stay put across upgrades.

#ifndef AppVersion
  #error Pass /DAppVersion=<version>
#endif
#ifndef FileVersion
  #define FileVersion "0.0.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef SourceDir
  #error Pass /DSourceDir=<publish output>
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif

#define AppExe "Notcho.Windows.exe"

[Setup]
; Never change this: it is how an upgrade finds the copy it is replacing.
AppId={{04EE38DC-7C1D-4449-9C64-B366E05CAE22}
AppName=Notcho
AppVersion={#AppVersion}
AppVerName=Notcho {#AppVersion}
AppPublisher=ShinySoft Technologies
AppPublisherURL=https://github.com/ShinySoftware/Notcho
AppSupportURL=https://github.com/ShinySoftware/Notcho/issues
AppUpdatesURL=https://github.com/ShinySoftware/Notcho/releases
VersionInfoVersion={#FileVersion}
PrivilegesRequired=lowest
DefaultDirName={autopf}\Notcho
DisableDirPage=yes
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName=Notcho
OutputDir={#OutputDir}
OutputBaseFilename=Notcho-{#AppVersion}-windows-{#Arch}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; The notch keeps running with no window of its own to close (it quits from Settings), so a polite
; Restart Manager close may not take; force it rather than leave the old files held open.
CloseApplications=force
RestartApplications=no
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; The publish output, the Virtual Display Driver's package in VirtualDisplayDriver\ among it (the release workflow puts a
; checksummed copy there). It's only copied here: Notcho installs the driver, asking for administrator rights, when
; someone first adds a virtual display. Debug symbols (.pdb) stay out: nothing reads them on someone's computer, and the
; native libraries' alone are hundreds of megabytes.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Notcho"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\Notcho"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

; Upgrading from when the app was called Shiny Notch: same AppId, so this installs over it, but its exe had
; another name. Remove it so it can't be started again, along with its Start menu and desktop shortcuts.
[InstallDelete]
Type: files; Name: "{app}\ShinyNotch.Windows.exe"
Type: files; Name: "{app}\ShinyNotch.Windows.dll"
Type: files; Name: "{autoprograms}\Shiny Notch.lnk"
Type: files; Name: "{autodesktop}\Shiny Notch.lnk"

; Upgrading from a release before 7.1 (the JIT build, a managed Notcho.Windows.dll and the .NET runtime's assemblies
; beside the exe) to the NativeAOT one, which has none of them: an install only adds and replaces files, so what the new
; build doesn't have would stay behind, about 500 MB of it. Everything at the top level that a build may or may not have
; goes before the files are copied, and whatever this build has is put back; the same for the translations in the culture
; folders both builds have; then the culture folders only the JIT build had (its libraries' translations, which the native
; exe doesn't load). The uninstaller and VirtualDisplayDriver\ stay.
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.pdb"
Type: files; Name: "{app}\Notcho.Windows.deps.json"
Type: files; Name: "{app}\Notcho.Windows.runtimeconfig.json"
Type: files; Name: "{app}\Notcho.Windows.runtimeconfig.json.orig"
Type: files; Name: "{app}\createdump.exe"
Type: files; Name: "{app}\es\*.resources.dll"
Type: files; Name: "{app}\fr\*.resources.dll"
Type: files; Name: "{app}\fr-CA\*.resources.dll"
Type: files; Name: "{app}\nb-NO\*.resources.dll"
Type: files; Name: "{app}\pt-BR\*.resources.dll"
Type: files; Name: "{app}\ru-RU\*.resources.dll"
Type: files; Name: "{app}\zh-CN\*.resources.dll"
Type: filesandordirs; Name: "{app}\ar"
Type: filesandordirs; Name: "{app}\ca"
Type: filesandordirs; Name: "{app}\cs"
Type: filesandordirs; Name: "{app}\da"
Type: filesandordirs; Name: "{app}\de"
Type: filesandordirs; Name: "{app}\el"
Type: filesandordirs; Name: "{app}\fi"
Type: filesandordirs; Name: "{app}\he"
Type: filesandordirs; Name: "{app}\hi"
Type: filesandordirs; Name: "{app}\hr"
Type: filesandordirs; Name: "{app}\hu"
Type: filesandordirs; Name: "{app}\id"
Type: filesandordirs; Name: "{app}\it"
Type: filesandordirs; Name: "{app}\ja"
Type: filesandordirs; Name: "{app}\ko"
Type: filesandordirs; Name: "{app}\ms"
Type: filesandordirs; Name: "{app}\nb"
Type: filesandordirs; Name: "{app}\nl"
Type: filesandordirs; Name: "{app}\pl"
Type: filesandordirs; Name: "{app}\pt"
Type: filesandordirs; Name: "{app}\ro"
Type: filesandordirs; Name: "{app}\ru"
Type: filesandordirs; Name: "{app}\sk"
Type: filesandordirs; Name: "{app}\sv"
Type: filesandordirs; Name: "{app}\th"
Type: filesandordirs; Name: "{app}\tr"
Type: filesandordirs; Name: "{app}\uk"
Type: filesandordirs; Name: "{app}\vi"
Type: filesandordirs; Name: "{app}\zh-Hans"
Type: filesandordirs; Name: "{app}\zh-Hant"
Type: filesandordirs; Name: "{app}\zh-HK"

[Registry]
; Shiny Notch's open at login entry pointed at the exe removed above.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "net.shiny.notch"; ValueType: none; Flags: deletevalue
; Not written here - the app writes it (Shiny.Core's startup installer, named by the Identifier in
; NotchoHosting) on first launch and from Settings. Only removed on uninstall, so an uninstalled app
; is not started at the next sign-in.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "net.shiny.notcho"; ValueType: none; Flags: uninsdeletevalue

[Run]
; skipifsilent: a silent install is someone deploying it, who decides when it starts.
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,Notcho}"; Flags: nowait postinstall skipifsilent
; Notcho's own updater (WindowsAppUpdater) runs this silently with /RELAUNCH, having quit for it: the new version opens
; once it's in, as it does on a Mac. A silent install without the flag still leaves starting it to whoever deployed it.
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: RelaunchAfterUpdate

[UninstallRun]
; The notch is always running, which would hold its files open.
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "StopNotcho"

; Settings, notes and photos in the user's profile are left alone: an uninstall to reinstall should not
; take them with it.

[Code]
// Whether Notcho's updater started this install (/RELAUNCH, ReleaseAssets.RelaunchFlag): only then does a silent
// install open the new version. One with the wizard has its own Launch Notcho box, so it never opens twice.
function RelaunchAfterUpdate: Boolean;
var
  I: Integer;
begin
  Result := False;
  if WizardSilent then
    for I := 1 to ParamCount do
      if CompareText(ParamStr(I), '/RELAUNCH') = 0 then
        Result := True;
end;

// A running Shiny Notch holds its exe open, and InstallDelete can't remove an exe that's running.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ShinyNotch.Windows.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;
