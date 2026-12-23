# Starts a packaged app by AUMID with command-line arguments (shell:AppsFolder can't pass arguments).
# Returns the process id. Used by screenshot.ps1; handy for launching the App with --standalone.
param(
    [Parameter(Mandatory)][string]$AppId,          # e.g. App or Tray
    [string]$Arguments = '',
    [string]$Package = 'Cadence.Dev' # the release package is 'Cadence'
)
$ErrorActionPreference = 'Stop'
$pfn = (Get-AppxPackage -Name $Package).PackageFamilyName
if (-not $pfn) { throw "Package $Package is not registered. Run: winapp run src\Cadence.App --no-launch" }

if (-not ('PdActivation' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
[ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IApplicationActivationManager { void ActivateApplication(string appUserModelId, string arguments, int options, out uint processId); }
[ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] class ApplicationActivationManager { }
public static class PdActivation {
    public static uint Run(string aumid, string args) {
        uint pid;
        ((IApplicationActivationManager)new ApplicationActivationManager()).ActivateApplication(aumid, args, 0, out pid);
        return pid;
    }
}
'@
}
[PdActivation]::Run("$pfn!$AppId", $Arguments)
