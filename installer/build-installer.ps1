# Builds the Windows installer for the desktop app (Inno Setup 6):
#   publish\installer\PersonalAssistantVoiceChat-Setup-<version>.exe
#
# The app is published self-contained (the .NET runtime is bundled), so the target PC
# needs nothing installed first. Only the credential-free installer\env.template is
# packaged; configure server addresses and credentials locally on each client.
# -ServerHost, -KeepServerHost and -StripKeys are retained for compatibility but
# do not change the template or read the publisher's .env.
#
#   .\installer\build-installer.ps1
#   .\installer\build-installer.ps1 -Version 0.2.0   # default: <Version> in Directory.Build.props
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
    @{ Dir = 'models\commands\vosk-model-small-fr-0.22'; Get = 'deploy\command-model\download.ps1';
       Note = '« Commandes vocales » will use the transcript only';
       Files = @('am\final.mdl', 'conf\mfcc.conf', 'conf\model.conf', 'graph\disambig_tid.int', 'graph\Gr.fst',
           'graph\HCLr.fst', 'graph\phones\word_boundary.int', 'ivector\final.dubm', 'ivector\final.ie',
           'ivector\final.mat', 'ivector\global_cmvn.stats', 'ivector\online_cmvn.conf', 'ivector\splice.conf') },
    @{ Dir = 'models\speaker'; Get = 'deploy\speaker-model\download.ps1';
       Note = '« Reconnaître les voix » will not work (modèle introuvable)';
       Files = @('wespeaker_en_voxceleb_resnet34_LM.onnx') }
)
foreach ($m in $models) {
    $src = Join-Path $root $m.Dir
    $missing = @($m.Files | Where-Object { -not (Test-Path -LiteralPath (Join-Path $src $_) -PathType Leaf) })
    if ($missing) {
        if ($OptionalModels) { Write-Host "  $($m.Dir) incomplete: $($m.Note)" -ForegroundColor Yellow; continue }
        throw "$($m.Dir) is incomplete (missing $($missing -join ', ')): run $($m.Get) first, or pass -OptionalModels to build without it."
    }
    foreach ($file in $m.Files) {
        $destination = Join-Path (Join-Path $appOut $m.Dir) $file
        New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null
        Copy-Item -LiteralPath (Join-Path $src $file) -Destination $destination
    }
    Write-Host "  $($m.Dir) copied"
}

Write-Host '== settings (credential-free template)' -ForegroundColor Cyan
if ($ServerHost -or $KeepServerHost -or $StripKeys) {
    Write-Warning 'ServerHost, KeepServerHost and StripKeys no longer change installer settings. Configure each client locally.'
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'env.template') -Destination (Join-Path $appOut 'env.template') -Force

Write-Host '== installer' -ForegroundColor Cyan
$ErrorActionPreference = 'Continue'
& $Iscc "/DAppVersion=$Version" "/DSourceDir=$appOut" "/DOutputDir=$(Join-Path $root 'publish\installer')" `
    (Join-Path $PSScriptRoot 'PersonalAssistantVoiceChat.iss')
$ErrorActionPreference = 'Stop'
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }

$setup = Join-Path $root "publish\installer\PersonalAssistantVoiceChat-Setup-$Version.exe"
Write-Host "`nInstaller: $setup ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)" -ForegroundColor Green
