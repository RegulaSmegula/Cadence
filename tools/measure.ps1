# Memory of the Tray and App processes, plus the latest startup markers from the logs.
param([switch]$Release) # -Release reads the release log folder; default is the Debug (-Dev) one
$procs = Get-Process Cadence.Tray, Cadence.App -ErrorAction SilentlyContinue
$procs | Select-Object Name, Id,
    @{ n = 'Private MB'; e = { [math]::Round($_.PrivateMemorySize64 / 1MB, 1) } },
    @{ n = 'WS MB'; e = { [math]::Round($_.WorkingSet64 / 1MB, 1) } },
    Path | Format-Table -AutoSize

$logs = Join-Path $env:LOCALAPPDATA ($(if ($Release) { 'Cadence' } else { 'Cadence-Dev' }) + '\logs')
foreach ($process in 'tray', 'app') {
    $log = Get-ChildItem $logs -Filter "$process-*.log" -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1
    if ($log) { Select-String -Path $log.FullName -Pattern 'startup ' -Encoding utf8 | Select-Object -Last 3 | ForEach-Object { "$process  $($_.Line)" } }
}
