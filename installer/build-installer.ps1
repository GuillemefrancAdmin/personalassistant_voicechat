# Builds the Windows installer for the desktop app (Inno Setup 6):
#   publish\installer\PersonalAssistantVoiceChat-Setup-<version>.exe
#
# The app is published self-contained (the .NET runtime is bundled), so the target PC
# needs nothing installed first. The installer carries this repository's .env (or
# .env.example when there is none) AS IS, keys included, and installs it without asking
# anything: the installed app works at once with the same settings as this PC.
# The keys are therefore inside the installer: keep it on your own machines.
# -StripKeys empties every *_API_KEY instead.
#
# The server addresses (LITELLM_BASE_URL, VOICE_STUDIO_VOICES_URL, WHISPER_URL) get this PC's Tailscale IPv4
# as their host, so an install on another PC of the tailnet reaches the servers even when
# the name used here (for example localaitools, from this PC's hosts file) doesn't exist
# there. -ServerHost picks another host; -KeepServerHost keeps the addresses unchanged.
#
#   .\installer\build-installer.ps1
#   .\installer\build-installer.ps1 -Version 0.2.0   # default: <Version> in Directory.Build.props
#   .\installer\build-installer.ps1 -ServerHost guillemeai
#   ... -OptionalModels                    # build even when those models were not downloaded
param(
    [string]$Version = '',
    [switch]$OptionalModels,
    [string]$Iscc = '',
    [string]$ServerHost = '',
    [switch]$KeepServerHost,
    [switch]$StripKeys
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$appOut = Join-Path $root 'publish\installer-app'
if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    if (-not $Version) { throw 'No <Version> in Directory.Build.props: pass -Version' }
}

if (-not $Iscc) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe'
    )
    $Iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $Iscc) { $Iscc = (Get-Command iscc -ErrorAction SilentlyContinue).Source }
    if (-not $Iscc) { throw 'Inno Setup 6 (ISCC.exe) not found: winget install JRSoftware.InnoSetup' }
}

Write-Host "== publish (self-contained, version $Version)" -ForegroundColor Cyan
if (Test-Path $appOut) { Remove-Item $appOut -Recurse -Force }
$ErrorActionPreference = 'Continue'
# A test run or plain build leaves obj\project.assets.json without the win-x64 target, and the publish's WPF
# inner build then fails with NETSDK1047: restore for the runtime first, and publish without restoring again.
dotnet restore (Join-Path $root 'src\PersonalAssistant.VoiceChat.App') -r win-x64 -p:SelfContained=true
if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed' }
dotnet publish (Join-Path $root 'src\PersonalAssistant.VoiceChat.App') -c Release -r win-x64 --self-contained true --no-restore `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -o $appOut
$ErrorActionPreference = 'Stop'
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

Write-Host '== models' -ForegroundColor Cyan
# Both are git-ignored downloads; copy them in so an install needs nothing extra.
$models = @(
    @{ Dir = 'models\commands'; Mark = 'vosk-model-small-fr-0.22\am'; Get = 'deploy\command-model\download.ps1';
       Note = '« Commandes vocales » will use the transcript only' },
    @{ Dir = 'models\speaker'; Mark = 'wespeaker_en_voxceleb_resnet34_LM.onnx'; Get = 'deploy\speaker-model\download.ps1';
       Note = '« Reconnaître les voix » will not work (modèle introuvable)' }
)
foreach ($m in $models) {
    $src = Join-Path $root $m.Dir
    if (-not (Test-Path (Join-Path $src $m.Mark))) {
        if ($OptionalModels) { Write-Host "  $($m.Dir) not downloaded: $($m.Note)" -ForegroundColor Yellow; continue }
        throw "$($m.Dir) is missing (looked for $($m.Mark)): run $($m.Get) first, or pass -OptionalModels to build without it."
    }
    Copy-Item $src (Join-Path $appOut $m.Dir) -Recurse -Force
    Write-Host "  $($m.Dir) copied"
}

Write-Host "== settings ($(if ($StripKeys) { 'keys removed' } else { 'keys included' }))" -ForegroundColor Cyan
$source = Join-Path $root '.env'
if (-not (Test-Path $source)) { $source = Join-Path $root '.env.example' }
if (-not $KeepServerHost -and -not $ServerHost) {
    $tailscale = (Get-Command tailscale -ErrorAction SilentlyContinue).Source
    if (-not $tailscale -and (Test-Path 'C:\Program Files\Tailscale\tailscale.exe')) { $tailscale = 'C:\Program Files\Tailscale\tailscale.exe' }
    if ($tailscale) { $ServerHost = (& $tailscale ip -4 2>$null | Select-Object -First 1) }
    if (-not $ServerHost) { Write-Host '  no Tailscale address found: server addresses kept as they are' -ForegroundColor Yellow }
}
$lines = Get-Content $source -Encoding UTF8 | ForEach-Object {
    if ($StripKeys -and $_ -match '^\s*([A-Z0-9_]*_API_KEY)\s*=') { "$($Matches[1])=" }
    elseif (-not $KeepServerHost -and $ServerHost -and $_ -match '^\s*(LITELLM_BASE_URL|VOICE_STUDIO_VOICES_URL|WHISPER_URL)\s*=\s*(https?://)([^:/]+)(.*)$') {
        "$($Matches[1])=$($Matches[2])$ServerHost$($Matches[4])"
    }
    else { $_ }
}
$lines | Where-Object { $_ -match '^(LITELLM_BASE_URL|VOICE_STUDIO_VOICES_URL|WHISPER_URL)=' } | ForEach-Object { Write-Host "  $_" }
$template = Join-Path $appOut 'env.template'
# UTF-8 with BOM: Inno Setup reads it as UTF-8, and the app's .env reader accepts the BOM.
[IO.File]::WriteAllLines($template, [string[]]$lines, (New-Object Text.UTF8Encoding $true))
Write-Host "  from $source"

Write-Host '== installer' -ForegroundColor Cyan
$ErrorActionPreference = 'Continue'
& $Iscc "/DAppVersion=$Version" "/DSourceDir=$appOut" "/DOutputDir=$(Join-Path $root 'publish\installer')" `
    (Join-Path $PSScriptRoot 'PersonalAssistantVoiceChat.iss')
$ErrorActionPreference = 'Stop'
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }

$setup = Join-Path $root "publish\installer\PersonalAssistantVoiceChat-Setup-$Version.exe"
Write-Host "`nInstaller: $setup ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)" -ForegroundColor Green
