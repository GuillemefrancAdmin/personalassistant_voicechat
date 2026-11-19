# Installs (or updates) the web server as the Windows service "PersonalAssistantVoiceChat".
# Run it from an administrator PowerShell; safe to run again (the service is replaced).
#
#   .\deploy\server-service\install.ps1
#   ... -Credential (Get-Credential)   # run as that user instead of LocalSystem
#   ... -OpenFirewall                  # inbound TCP rule for the server port, Private profile
#   ... -WinSWPath <WinSW-x64.exe>     # use a local copy instead of downloading (offline)
param(
    [pscredential]$Credential,
    [switch]$OpenFirewall,
    [string]$WinSWPath
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '_common.ps1')

# WinSW v2.12.0, pinned: the download is checked against this hash.
$WinSWUrl    = 'https://github.com/winsw/winsw/releases/download/v2.12.0/WinSW-x64.exe'
$WinSWSha256 = '05b82d46ad331cc16bdc00de5c6332c1ef818df8ceefcd49c726553209b3a0da'

Assert-Admin 'install.ps1'

# --- Prerequisites: stop before changing anything ---------------------------
$python = Join-Path $RepoRoot '.venv\Scripts\python.exe'
if (-not (Test-Path $python)) {
    throw "The Python environment is missing ($python). From $RepoRoot run: uv sync"
}
if (-not (Test-Path (Join-Path $RepoRoot '.env'))) {
    throw "$RepoRoot\.env is missing. From $RepoRoot run: copy .env.example .env  (then fill it in)"
}
$port = Get-ServerPort

function Get-Hash([string]$path) { (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Esc([string]$s) { [Security.SecurityElement]::Escape($s) }

# --- Remove the existing service first (the wrapper cannot be replaced while it runs) ---
New-Item -ItemType Directory -Force $BinDir, $LogDir | Out-Null
Remove-AllServices   # this service, and the one from before the app was renamed

# --- The port must be free: the old service is gone, so whoever holds it now is someone else ---
$owner = Get-PortOwner $port
if ($owner) {
    throw "Port $port is already in use by $owner. Stop it (a 'uv run server.py' terminal?) or set another SERVER_PORT in .env, then run this script again. The service was not installed."
}

# --- The wrapper -------------------------------------------------------------
if ($WinSWPath) {
    if (-not (Test-Path $WinSWPath)) { throw "-WinSWPath $WinSWPath does not exist." }
    $src = $WinSWPath
} elseif ((Test-Path $Wrapper) -and ((Get-Hash $Wrapper) -eq $WinSWSha256)) {
    $src = $null  # already there and verified
} else {
    Write-Host 'Downloading WinSW v2.12.0...' -ForegroundColor Cyan
    $src = Join-Path $env:TEMP 'WinSW-x64.download.exe'
    Invoke-WebRequest $WinSWUrl -OutFile $src -UseBasicParsing
    if ((Get-Hash $src) -ne $WinSWSha256) {
        Remove-Item $src -Force
        throw "The downloaded WinSW does not match the expected SHA-256 ($WinSWSha256). Nothing was installed."
    }
}
if ($src) { Copy-Item $src $Wrapper -Force }

# --- Configuration -----------------------------------------------------------
# The service cannot see the user's PATH: record ffmpeg's full path for it.
$ffmpeg = Get-Command ffmpeg -ErrorAction SilentlyContinue
if ($ffmpeg) {
    $ffmpegEnv = '  <env name="FFMPEG_BIN" value="' + (Esc $ffmpeg.Source) + '"/>'
    Write-Host "ffmpeg: $($ffmpeg.Source)"
} else {
    $ffmpegEnv = ''
    Write-Warning 'ffmpeg was not found on PATH: the service will only find it if FFMPEG_BIN is set in .env.'
}

function New-Config([string]$account) {
    $tpl = Get-Content (Join-Path $ServiceDir 'PersonalAssistantVoiceChat.xml.template') -Raw -Encoding UTF8
    $tpl.Replace('{{REPO}}', (Esc $RepoRoot)).Replace('{{LOGS}}', (Esc $LogDir)).Replace('{{PORT}}', "$port").
        Replace('{{FFMPEG_ENV}}', $ffmpegEnv).Replace('{{SERVICE_ACCOUNT}}', $account)
}
$configPath = Join-Path $BinDir 'PersonalAssistantVoiceChat.xml'
$utf8 = New-Object Text.UTF8Encoding($false)

$account = ''
if ($Credential) {
    $user = $Credential.UserName
    $domain = '.'
    if ($user -match '^(.+)\\(.+)$') { $domain = $Matches[1]; $user = $Matches[2] }
    $secret = $Credential.GetNetworkCredential().Password
    $account = "  <serviceaccount>`n    <domain>$(Esc $domain)</domain>`n    <user>$(Esc $user)</user>`n    <password>$(Esc $secret)</password>`n    <allowservicelogon>true</allowservicelogon>`n  </serviceaccount>"
}
[IO.File]::WriteAllText($configPath, (New-Config $account), $utf8)

Write-Host "Installing the $ServiceName service..." -ForegroundColor Cyan
try {
    & $Wrapper install
    if ($LASTEXITCODE -ne 0) { throw "WinSW install failed (exit code $LASTEXITCODE)." }
} finally {
    # The service manager now holds the account: do not leave the password on disk.
    if ($Credential) { [IO.File]::WriteAllText($configPath, (New-Config ''), $utf8) }
}

if ($OpenFirewall) {
    $rule = 'PersonalAssistantVoiceChat server'
    Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    New-NetFirewallRule -DisplayName $rule -Direction Inbound -Protocol TCP -LocalPort $port `
        -Profile Private -Action Allow | Out-Null
    Write-Host "Firewall: inbound TCP $port allowed on the Private profile."
}

# --- Start and wait for the server ------------------------------------------
& $Wrapper start
if ($LASTEXITCODE -ne 0) { throw "WinSW start failed (exit code $LASTEXITCODE). See $LogDir." }

# Success = the service itself is still running AND the port answers. The port alone is not
# proof: another process could be the one answering.
Write-Host "Waiting for http://localhost:$port/ (up to 60 s)..."
$up = $false
for ($i = 0; $i -lt 30 -and -not $up; $i++) {
    Start-Sleep -Seconds 2
    $running = (Get-Service $ServiceName).Status -eq 'Running'
    $up = $running -and (Test-ServerAnswers $port)
}
if ($up) {
    Write-Host "`n$ServiceName is running: http://localhost:$port" -ForegroundColor Green
    Get-Service $ServiceName | Format-Table Name, Status, StartType -AutoSize
    Write-Host 'Control and logs: .\deploy\server-service\service.ps1 status | restart | logs -Follow'
} else {
    $state = (Get-Service $ServiceName).Status
    Write-Host "`nThe service is installed but is $state, or http://localhost:$port/ does not answer from it. Last log lines:" -ForegroundColor Red
    foreach ($f in 'PersonalAssistantVoiceChat.err.log', 'PersonalAssistantVoiceChat.out.log') {
        $p = Join-Path $LogDir $f
        if (Test-Path $p) { Write-Host "--- $f"; Get-Content $p -Tail 15 }
    }
    Write-Host "If the log shows access errors on the repo or the Python install, re-run with -Credential (Get-Credential) to run the service as your user."
    exit 1
}
