# Publishes the version in Directory.Build.props as a GitHub Release of this (private) repo, which every
# installed copy finds on its own (« Vérifier les mises à jour ») and installs on « Mettre à jour »:
#   release v<version>:  PersonalAssistantVoiceChat-Setup-<version>.exe  +  PersonalAssistantVoiceChat-Setup-<version>.exe.sha256
#
# It refuses, building and uploading nothing, when:
#   - the working tree has uncommitted changes (the release must match a commit),
#   - the current branch is not main or HEAD is not origin/main,
#   - the tag or release v<version> already exists.
# It does not bump the version itself.
#
# The installer contains only a credential-free starter template. Configure each client's
# server settings and read-only GitHub token locally.
#
# Needs: gh signed in (gh auth login) with write access to the repo, and Inno Setup 6.
# Every build-installer.ps1 parameter is passed through:
#   .\installer\publish-release.ps1
# ServerHost, KeepServerHost and StripKeys are deprecated and do not change the template.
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
if ($Repo -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') { Stop-Publish 'Repo must be owner/name' }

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

    $branch = git symbolic-ref --quiet --short HEAD
    if ($LASTEXITCODE -ne 0 -or $branch -ne 'main') { Stop-Publish 'check out main before publishing' }
    git fetch origin main --tags --quiet 2>$null
    if ($LASTEXITCODE -ne 0) { Stop-Publish 'git fetch origin failed' }
    $head = (git rev-parse HEAD).Trim()
    $remote = (git rev-parse origin/main).Trim()
    if ($head -ne $remote) { Stop-Publish "HEAD ($($head.Substring(0, 7))) is not origin/main ($($remote.Substring(0, 7))): commit on main and push first" }

    git show-ref --verify --quiet "refs/tags/$tag"
    if ($LASTEXITCODE -eq 0) { Stop-Publish "the tag $tag already exists: bump <Version> in Directory.Build.props, commit and push" }
    if ($LASTEXITCODE -ne 1) { Stop-Publish 'git could not check existing tags' }

    gh api "repos/$Repo" --jq .full_name *> $null
    if ($LASTEXITCODE -ne 0) { Stop-Publish "cannot access GitHub repository $Repo; check authentication and network access" }
    $response = @(gh api --include "repos/$Repo/releases/tags/$tag" 2>&1)
    $releaseExit = $LASTEXITCODE
    if ($releaseExit -eq 0) { Stop-Publish "the release $tag already exists: bump <Version> in Directory.Build.props, commit and push" }
    $httpStatus = $response | ForEach-Object { "$_" } | Where-Object { $_ -match '^HTTP/\d(?:\.\d)?\s+(\d{3})' } | Select-Object -Last 1
    if (-not $httpStatus -or $httpStatus -notmatch '^HTTP/\d(?:\.\d)?\s+404\b') {
        Stop-Publish "GitHub release lookup failed for $tag; check authentication and network access"
    }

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
    $notesFile = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($notesFile, $notes, (New-Object Text.UTF8Encoding $false))
        $ErrorActionPreference = 'Continue'
        gh release create $tag $setup $sumFile --repo $Repo --title $Version --notes-file $notesFile --target $head
        $created = $LASTEXITCODE -eq 0
        $ErrorActionPreference = 'Stop'
    }
    finally {
        Remove-Item -LiteralPath $notesFile -ErrorAction SilentlyContinue
    }
    if (-not $created) { throw "gh release create $tag failed" }
    Write-Host "`nPublished $tag" -ForegroundColor Green
}
finally {
    Pop-Location
}
