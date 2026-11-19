# Shared by install.ps1, uninstall.ps1 and service.ps1 (dot-sourced).
$script:ServiceName = 'PersonalAssistantVoiceChat'
$script:ServiceDir  = $PSScriptRoot
$script:RepoRoot    = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script:BinDir      = Join-Path $PSScriptRoot 'bin'
$script:LogDir      = Join-Path $PSScriptRoot 'logs'
$script:Wrapper     = Join-Path $BinDir 'PersonalAssistantVoiceChat.exe'
# The service's id before the app was renamed: install and uninstall remove it too.
$script:LegacyServiceName = 'Gemma4Transcribe'

# Stops and deletes a service through its WinSW wrapper (or sc.exe without one) and waits
# until Windows has really removed it. Returns $true if there was one to remove.
function Remove-WrappedService([string]$name, [string]$wrapper) {
    if (-not (Get-Service $name -ErrorAction SilentlyContinue)) { return $false }
    if (Test-Path $wrapper) {
        & $wrapper stop | Out-Null
        & $wrapper uninstall | Out-Null
    } else {
        Stop-Service $name -Force -ErrorAction SilentlyContinue
        sc.exe delete $name | Out-Null
    }
    # It is only marked for deletion while something (services.msc, Task Manager) holds a handle.
    for ($i = 0; $i -lt 20 -and (Get-Service $name -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
    if (Get-Service $name -ErrorAction SilentlyContinue) {
        throw "The $name service is still marked for deletion. Close services.msc and Task Manager, then run this script again."
    }
    # A renamed wrapper's leftovers: its exe and generated XML are of no further use.
    if ($name -ne $ServiceName) {
        Remove-Item $wrapper, ([IO.Path]::ChangeExtension($wrapper, '.xml')) -Force -ErrorAction SilentlyContinue
    }
    $true
}

function Remove-AllServices {
    $legacy = Join-Path $BinDir "$LegacyServiceName.exe"
    if (Remove-WrappedService $LegacyServiceName $legacy) { Write-Host "Removed the old $LegacyServiceName service." }
    if (Remove-WrappedService $ServiceName $Wrapper) { Write-Host "Removed the $ServiceName service." }
}

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    ([Security.Principal.WindowsPrincipal]$id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Assert-Admin([string]$what) {
    if (-not (Test-Admin)) {
        throw "$what must be run from an administrator PowerShell (right-click PowerShell > Run as administrator). Nothing was changed."
    }
}

# .env wins over the service environment (load_dotenv(override=True)), so read the port there first.
function Get-ServerPort {
    $port = 8080
    $envFile = Join-Path $RepoRoot '.env'
    if (Test-Path $envFile) {
        foreach ($line in Get-Content $envFile) {
            if ($line -match '^\s*SERVER_PORT\s*=\s*"?(\d+)"?\s*(#.*)?$') { $port = [int]$Matches[1] }
        }
    }
    $port
}

# Who listens on the port, as text, or $null if nobody. A dead PID whose socket lives on
# usually means a child inherited it (uvicorn's reload worker): name the children too.
function Get-PortOwner([int]$port) {
    $conn = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $conn) { return $null }
    # Names and PIDs only: command lines can hold secrets (API keys).
    $ownerPid = $conn.OwningProcess
    $p = Get-Process -Id $ownerPid -ErrorAction SilentlyContinue
    if ($p) { return "$($p.ProcessName) (PID $ownerPid)" }
    $kids = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$ownerPid" | ForEach-Object { "$($_.Name) (PID $($_.ProcessId))" })
    if ($kids) { return "PID $ownerPid, no longer running; its child $($kids -join ', ') still holds the socket" }
    "PID $ownerPid (no longer running)"
}

function Test-ServerAnswers([int]$port) {
    try { (Invoke-WebRequest "http://localhost:$port/" -UseBasicParsing -TimeoutSec 5).StatusCode -eq 200 }
    catch { $false }
}
