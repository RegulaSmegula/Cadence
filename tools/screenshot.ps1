# Captures the App window, including its backdrop, to artifacts/screenshots/<Name>.png.
# Starts a fresh standalone App with a forced theme and backdrop, captures it from the screen (so Mica/Acrylic are
# included), then closes it.
param(
    [Parameter(Mandatory)][string]$Name,
    [ValidateSet('Light', 'Dark')][string]$Theme = 'Dark',
    [ValidateSet('Solid', 'Mica', 'MicaAlt', 'Acrylic', 'Gradient')][string]$Backdrop = 'Acrylic',
    [string]$App = "$PSScriptRoot\..\src\Cadence.App\bin\Debug\net10.0-windows10.0.26100.0\win-x64\Cadence.App.exe",
    [int]$WaitSeconds = 3,
    [string]$Today,  # optional yyyy-MM-dd: pretend it is that day (--today)
    [scriptblock]$Setup  # optional: runs with the App's pid after the window is up, before the capture (e.g. open a dialog)
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root "artifacts\screenshots\$Name.png"
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

if (-not ('PdForeground' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PdForeground {
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    // A background process may not take the foreground; a synthetic Alt press lifts that lock.
    public static bool Bring(IntPtr hwnd) {
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
        return SetForegroundWindow(hwnd);
    }
}
'@
}

$options = "--standalone --theme $Theme --backdrop $Backdrop" + $(if ($Today) { " --today $Today" })
$appPid = (Start-Process $App $options -PassThru).Id
try {
    # WinUI doesn't render into an occluded window, and Mica/Acrylic only show while the window is active.
    $deadline = (Get-Date).AddSeconds(10)
    do { Start-Sleep -Milliseconds 200; $hwnd = (Get-Process -Id $appPid).MainWindowHandle } while ($hwnd -eq 0 -and (Get-Date) -lt $deadline)
    [PdForeground]::Bring($hwnd) | Out-Null
    Start-Sleep -Seconds $WaitSeconds
    if ($Setup) { & $Setup $appPid; [PdForeground]::Bring($hwnd) | Out-Null; Start-Sleep -Seconds 1 }
    winapp ui screenshot -a $appPid -w $hwnd --capture-screen -o $out | Out-Null
    Write-Output $out
}
finally {
    Stop-Process -Id $appPid -ErrorAction SilentlyContinue
}
