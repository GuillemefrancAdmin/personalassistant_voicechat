# Controls the PersonalAssistantVoiceChat Windows service.
#
#   .\deploy\server-service\service.ps1 status
#   .\deploy\server-service\service.ps1 restart        # also applies a .env change (administrator)
#   .\deploy\server-service\service.ps1 start | stop   # administrator
#   .\deploy\server-service\service.ps1 logs [-Lines 50] [-Follow]
param(
    [Parameter(Mandatory, Position = 0)][ValidateSet('status', 'start', 'stop', 'restart', 'logs')][string]$Action,
    [int]$Lines = 40,
    [switch]$Follow
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '_common.ps1')

function Get-Svc { Get-Service $ServiceName -ErrorAction SilentlyContinue }
function Wait-Status([string]$want) {
    $s = Get-Svc
    try { $s.WaitForStatus($want, [TimeSpan]::FromSeconds(30)) } catch { throw "The service did not reach '$want' within 30 s." }
}

switch ($Action) {
    'status' {
        $s = Get-Svc
        if (-not $s) {
            Write-Host "$ServiceName is not installed. From an administrator PowerShell: .\deploy\server-service\install.ps1"
            exit 1
        }
        $startType = (Get-CimInstance Win32_Service -Filter "Name='$ServiceName'")
        $mode = $startType.StartMode
        if ($mode -eq 'Auto' -and $startType.DelayedAutoStart) { $mode = 'Automatic (Delayed Start)' }
        $port = Get-ServerPort
        $answers = if ($s.Status -eq 'Running') { Test-ServerAnswers $port } else { $false }
        Write-Host "Service : $ServiceName"
        Write-Host "State   : $($s.Status)"
        Write-Host "Startup : $mode"
        Write-Host "Port    : $port ($(if ($answers) { "answers on http://localhost:$port/" } else { 'does not answer' }))"
        if ($s.Status -ne 'Running' -or -not $answers) { exit 1 }
    }
    'start' {
        Assert-Admin 'service.ps1 start'
        if (-not (Get-Svc)) { throw "$ServiceName is not installed (run install.ps1)." }
        Start-Service $ServiceName; Wait-Status 'Running'; Write-Host "$ServiceName started."
    }
    'stop' {
        Assert-Admin 'service.ps1 stop'
        if (-not (Get-Svc)) { throw "$ServiceName is not installed (run install.ps1)." }
        Stop-Service $ServiceName -Force; Wait-Status 'Stopped'; Write-Host "$ServiceName stopped."
    }
    'restart' {
        Assert-Admin 'service.ps1 restart'
        if (-not (Get-Svc)) { throw "$ServiceName is not installed (run install.ps1)." }
        Restart-Service $ServiceName -Force; Wait-Status 'Running'; Write-Host "$ServiceName restarted (.env and server.py are read again)."
    }
    'logs' {
        # uvicorn writes to stderr, the app's print() lines to stdout: show both, newest last.
        $files = 'PersonalAssistantVoiceChat.out.log', 'PersonalAssistantVoiceChat.err.log' |
            ForEach-Object { Join-Path $LogDir $_ } | Where-Object { Test-Path $_ }
        if (-not $files) { throw "No log files in $LogDir yet." }
        foreach ($f in $files) { Write-Host "--- $(Split-Path $f -Leaf)" -ForegroundColor Cyan; Get-Content $f -Tail $Lines }
        if ($Follow) {
            Write-Host '--- following (Ctrl+C to stop)' -ForegroundColor Cyan
            # Follow both files from a single stream: one Get-Content -Wait per file, in background jobs.
            $jobs = foreach ($f in $files) {
                Start-Job { param($p) Get-Content $p -Tail 0 -Wait } -ArgumentList $f
            }
            try {
                while ($true) { $jobs | Receive-Job; Start-Sleep -Milliseconds 500 }
            } finally { $jobs | Stop-Job; $jobs | Remove-Job -Force }
        }
    }
}
