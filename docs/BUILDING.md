# Building Cadence

You need Windows 11 with Developer Mode on, and:

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Visual Studio 2022 or its Build Tools, with the **Desktop development with C++** workload (for Native AOT)
- [WinApp CLI](https://github.com/microsoft/winappcli)

From the root of the repo, in PowerShell:

```powershell
dotnet build Cadence.slnx
dotnet test --solution Cadence.slnx
winapp run src\Cadence.App --no-launch
.\tools\Activate.ps1 -AppId Tray
```

The last two lines register a development version, "Cadence (Dev)", and start it. The first time, it puts an icon next to the clock; run the last line again to open the dashboard. It keeps its data in `%LOCALAPPDATA%\Cadence-Dev`, apart from an installed Cadence.

If linking fails with `'vswhere.exe' is not recognized`, add its folder to the path first:

```powershell
$env:PATH += ';C:\Program Files (x86)\Microsoft Visual Studio\Installer'
```

| Folder | What's in it |
|---|---|
| `src/Cadence.App` | the dashboard window (WinUI 3) |
| `src/Cadence.Tray` | the icon next to the clock: timer, reminders, starting with Windows |
| `src/Cadence.Core` | data, storage and rules, shared by both |
| `tests` | unit tests for the core |
| `tools` | scripts for development, and the drawing of the icon |
