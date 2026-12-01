# Publishes the version in Directory.Build.props as a GitHub Release of this (private) repo, which every
# installed copy finds on its own (« Vérifier les mises à jour ») and installs on « Mettre à jour »:
#   release v<version>:  PersonalAssistantVoiceChat-Setup-<version>.exe  +  PersonalAssistantVoiceChat-Setup-<version>.exe.sha256
#
# It refuses, building and uploading nothing, when:
#   - the working tree has uncommitted changes (the release must match a commit),
#   - HEAD is not origin/main (commit and push first),
#   - the release v<version> already exists (bump <Version> in Directory.Build.props, commit, push).
# It does not bump the version itself.
#
# The installer is the full one built by build-installer.ps1: it carries this repo's .env, keys included, and
# GITHUB_UPDATE_TOKEN with them (the read-only token installed copies use to read the releases). Anyone who can
# read the repo can read the keys in the release.
#
# Needs: gh signed in (gh auth login) with write access to the repo, and Inno Setup 6.
# Every build-installer.ps1 parameter is passed through:
#   .\installer\publish-release.ps1
#   .\installer\publish-release.ps1 -ServerHost guillemeai
param(
    [switch]$OptionalModels,
    [string]$Iscc = '',
    [string]$ServerHost = '',
    [switch]$KeepServerHost,
    [switch]$StripKeys,
    [string]$Repo = 'GuillemefrancAdmin/personalassistant_voicechat'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

function Stop-Publish([string]$Reason) {
    Write-Host "Not published: $Reason" -ForegroundColor Red
    exit 1
}

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Stop-Publish 'gh (GitHub CLI) not found: winget install GitHub.cli' }
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { Stop-Publish 'git not found' }

$Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $Version) { Stop-Publish 'no <Version> in Directory.Build.props' }
$tag = "v$Version"
Write-Host "== checks (version $Version)" -ForegroundColor Cyan

Push-Location $root
try {
    $ErrorActionPreference = 'Continue'
    $dirty = git status --porcelain
    if ($LASTEXITCODE -ne 0) { Stop-Publish 'git status failed' }
    if ($dirty) { Stop-Publish "the working tree has uncommitted changes:`n$($dirty -join "`n")" }

    git fetch origin main --tags --quiet 2>$null
    if ($LASTEXITCODE -ne 0) { Stop-Publish 'git fetch origin failed' }
    $head = (git rev-parse HEAD).Trim()
    $remote = (git rev-parse origin/main).Trim()
    if ($head -ne $remote) { Stop-Publish "HEAD ($($head.Substring(0, 7))) is not origin/main ($($remote.Substring(0, 7))): commit on main and push first" }

    gh release view $tag --repo $Repo *> $null
    if ($LASTEXITCODE -eq 0) { Stop-Publish "the release $tag already exists: bump <Version> in Directory.Build.props, commit and push" }

    # Release notes: the commit subjects since the previous version's tag (the last 20 commits for the first release).
    $previous = git describe --tags --abbrev=0 --match 'v*' HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and $previous) { $subjects = git log --format='- %s' "$($previous.Trim())..HEAD" }
    else { $subjects = git log --format='- %s' -n 20 }
    $ErrorActionPreference = 'Stop'
    $notes = if ($subjects) { $subjects -join "`n" } else { "Version $Version" }

    $build = @{ Version = $Version }
    if ($OptionalModels) { $build.OptionalModels = $true }
    if ($Iscc) { $build.Iscc = $Iscc }
    if ($ServerHost) { $build.ServerHost = $ServerHost }
    if ($KeepServerHost) { $build.KeepServerHost = $true }
    if ($StripKeys) { $build.StripKeys = $true }
    & (Join-Path $PSScriptRoot 'build-installer.ps1') @build

    $setup = Join-Path $root "publish\installer\PersonalAssistantVoiceChat-Setup-$Version.exe"
    if (-not (Test-Path $setup)) { Stop-Publish "the installer was not built ($setup)" }

    Write-Host '== checksum' -ForegroundColor Cyan
    $hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    $sumFile = "$setup.sha256"
    [IO.File]::WriteAllText($sumFile, "$hash  $(Split-Path $setup -Leaf)`n", (New-Object Text.UTF8Encoding $false))
    Write-Host "  $hash"

    Write-Host "== release $tag" -ForegroundColor Cyan
    $notesFile = Join-Path ([IO.Path]::GetTempPath()) "pavc-release-$Version.md"
    [IO.File]::WriteAllText($notesFile, $notes, (New-Object Text.UTF8Encoding $false))
    $ErrorActionPreference = 'Continue'
    gh release create $tag $setup $sumFile --repo $Repo --title $Version --notes-file $notesFile --target main
    $created = $LASTEXITCODE -eq 0
    $ErrorActionPreference = 'Stop'
    Remove-Item $notesFile -ErrorAction SilentlyContinue
    if (-not $created) { throw "gh release create $tag failed" }
    Write-Host "`nPublished $tag" -ForegroundColor Green
}
finally {
    Pop-Location
}
