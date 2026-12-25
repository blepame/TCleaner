# Запускает готовый .exe и ждёт, пока откроется окно. Ничего не сканирует и не удаляет.
param([Parameter(Mandatory)][string]$Exe, [int]$TimeoutSeconds = 60)

$ErrorActionPreference = 'Stop'
$timer = [Diagnostics.Stopwatch]::StartNew()
$process = Start-Process $Exe -PassThru
try {
    while ($process.MainWindowHandle -eq 0) {
        if ($process.HasExited) { throw "TCleaner exited with code $($process.ExitCode)" }
        if ($timer.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "No window after $TimeoutSeconds s" }
        Start-Sleep -Milliseconds 50
        $process.Refresh()
    }
    if ($process.MainWindowTitle -ne 'TCleaner') { throw "Unexpected window: $($process.MainWindowTitle)" }
    'Window opened after {0:0.0} s' -f $timer.Elapsed.TotalSeconds
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
}
