# Building Cadence

You need Windows 11, and:

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Visual Studio 2022 or its Build Tools, with the **Desktop development with C++** workload (for Native AOT)

From the root of the repo, in PowerShell:

```powershell
dotnet build Cadence.slnx
dotnet test --solution Cadence.slnx
.\src\Cadence.App\bin\Debug\net10.0-windows10.0.26100.0\win-x64\Cadence.Tray.exe --open
```

The last line starts the development version, "Cadence (Dev)": an icon next to the clock, and the dashboard. It keeps its data in `%LOCALAPPDATA%\Cadence-Dev`, apart from an installed Cadence. Quit it (right-click the icon) before you build again.

If linking fails with `'vswhere.exe' is not recognized`, add its folder to the path first:

```powershell
$env:PATH += ';C:\Program Files (x86)\Microsoft Visual Studio\Installer'
```

## The installer

It is made with [Inno Setup 7](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup.7`):

```powershell
.\tools\build-installer.ps1
```

This writes `artifacts\Cadence-Setup-<version>.exe`, with the version from `Directory.Build.props`, or another one with `-Version 1.2.3`. With `-Dev` it makes an installer for the development version, which installs next to a normal Cadence without touching it.

The installer needs no administrator rights. It puts the app in `%LOCALAPPDATA%\Programs\Cadence`. Running a newer one updates Cadence: it closes the app, replaces it and starts it again. Uninstalling leaves your data in place. `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART` installs without showing anything.

## A release

**Settings → About → Check for updates** looks at the latest release on GitHub. For the app to find it:

- the tag is `v1.2.3`, with the version from `Directory.Build.props`;
- the installer is attached as `Cadence-Setup-1.2.3.exe`, the name the script gives it;
- it isn't a draft or a pre-release.

The app compares the download with the SHA-256 that GitHub calculates for the file. The description of the release is shown in the app as the release notes.

## What's where

| Folder | What's in it |
|---|---|
| `src/Cadence.App` | the dashboard window (WinUI 3) |
| `src/Cadence.Tray` | the icon next to the clock: timer, reminders, starting with Windows |
| `src/Cadence.Core` | data, storage and rules, shared by both |
| `tests` | unit tests for the core |
| `installer` | the installer's script and pictures |
| `tools` | scripts for development, and the drawing of the icon |
