$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$iscc = @((Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe', 'C:\Program Files\Inno Setup 6\ISCC.exe') |
    Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) { $iscc = (Get-Command iscc -ErrorAction SilentlyContinue).Source }
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) not found.' }
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("pavc-release-test-" + [guid]::NewGuid())
$repo = Join-Path $fixture 'repo'
$remote = Join-Path $fixture 'remote.git'
$tools = Join-Path $fixture 'tools'
$records = Join-Path $fixture 'records'
$installed = Join-Path $fixture 'installed'
$old = @{}
foreach ($key in @('PATH', 'PAVC_TEST_OUT', 'PAVC_GH_SCRIPT', 'PAVC_GH_MODE', 'PAVC_RECORDS')) {
    $old[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
}

function Run-Git([string[]]$Arguments) {
    $previous = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & git @Arguments 2>&1 | Out-Null
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previous }
    if ($code -ne 0) { throw "git failed: $($Arguments -join ' ')" }
}

function Run-Release([string]$Mode, [bool]$Success, [string]$Message) {
    $env:PAVC_GH_MODE = $Mode
    $previous = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $output = @(& powershell.exe -NoProfile -File (Join-Path $repo 'installer\publish-release.ps1') -Iscc $iscc -OptionalModels -Repo 'test/repo' 2>&1)
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previous }
    if (($code -eq 0) -ne $Success) { throw "Unexpected release outcome ($Mode): $($output -join "`n")" }
    if (($output -join "`n") -notmatch [regex]::Escape($Message)) { throw "Missing release message: $Message" }
}

try {
    foreach ($dir in @($repo, $tools, $records, (Join-Path $repo 'installer'), (Join-Path $repo 'assets\icon'))) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
    foreach ($file in @('build-installer.ps1', 'publish-release.ps1', 'env.template')) {
        Copy-Item (Join-Path $root "installer\$file") (Join-Path $repo 'installer')
    }
    Copy-Item (Join-Path $root 'assets\icon\app.ico') (Join-Path $repo 'assets\icon')
    $iss = Get-Content (Join-Path $root 'installer\PersonalAssistantVoiceChat.iss') -Raw
    $iss = $iss.Replace('6F1E8C2A-4B7D-4E39-9A51-3C2D7B8E9F10', ([guid]::NewGuid().ToString()))
    $iss = $iss.Replace('#define AppName "Personal Assistant Voicechat"', ('#define AppName "PavcTest' + [guid]::NewGuid().ToString('N') + '"'))
    $iss = $iss.Replace('AppMutex=PersonalAssistantVoiceChat', 'AppMutex=PavcReleaseTestMutex')
    $iss = $iss.Replace("CheckForMutexes('PersonalAssistantVoiceChat')", "CheckForMutexes('PavcReleaseTestMutex')")
    $iss = [regex]::Replace($iss, '(?s)\[Icons\].*?\[Code\]', '[Code]')
    [IO.File]::WriteAllText((Join-Path $repo 'installer\PersonalAssistantVoiceChat.iss'), $iss, (New-Object Text.UTF8Encoding $true))
    [IO.File]::WriteAllText((Join-Path $repo 'Directory.Build.props'), '<Project><PropertyGroup><Version>9.9.9</Version></PropertyGroup></Project>')
    [IO.File]::WriteAllText((Join-Path $repo '.gitignore'), ".env`npublish/`nmodels/`n")
    $canaries = @('test-github-token-canary-43', 'test-api-key-canary-59', 'test-other-secret-canary-67')
    [IO.File]::WriteAllLines((Join-Path $repo '.env'), @("GITHUB_UPDATE_TOKEN=$($canaries[0])", "LITELLM_API_KEY=$($canaries[1])", "OTHER_SECRET=$($canaries[2])"))
    $models = @(
        'models\commands\vosk-model-small-fr-0.22\am\final.mdl',
        'models\commands\vosk-model-small-fr-0.22\conf\mfcc.conf',
        'models\commands\vosk-model-small-fr-0.22\conf\model.conf',
        'models\commands\vosk-model-small-fr-0.22\graph\disambig_tid.int',
        'models\commands\vosk-model-small-fr-0.22\graph\Gr.fst',
        'models\commands\vosk-model-small-fr-0.22\graph\HCLr.fst',
        'models\commands\vosk-model-small-fr-0.22\graph\phones\word_boundary.int',
        'models\commands\vosk-model-small-fr-0.22\ivector\final.dubm',
        'models\commands\vosk-model-small-fr-0.22\ivector\final.ie',
        'models\commands\vosk-model-small-fr-0.22\ivector\final.mat',
        'models\commands\vosk-model-small-fr-0.22\ivector\global_cmvn.stats',
        'models\commands\vosk-model-small-fr-0.22\ivector\online_cmvn.conf',
        'models\commands\vosk-model-small-fr-0.22\ivector\splice.conf',
        'models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx'
    )
    foreach ($model in $models) {
        $path = Join-Path $repo $model
        New-Item -ItemType Directory -Force -Path (Split-Path $path -Parent) | Out-Null
        [IO.File]::WriteAllText($path, 'synthetic model')
    }
    [IO.File]::WriteAllText((Join-Path $repo 'models\speaker\private.txt'), $canaries[2])
    [IO.File]::WriteAllText((Join-Path $repo 'models\commands\vosk-model-small-fr-0.22\.env'), $canaries[0])

    $fakeDotnet = @'
@echo off
if not "%1"=="publish" exit /b 0
mkdir "%PAVC_TEST_OUT%\.playwright" 2>nul
mkdir "%PAVC_TEST_OUT%\assets\face" 2>nul
copy "%SystemRoot%\System32\where.exe" "%PAVC_TEST_OUT%\PersonalAssistant.VoiceChat.App.exe" >nul
echo driver>"%PAVC_TEST_OUT%\.playwright\driver.txt"
echo native>"%PAVC_TEST_OUT%\libtest.dll"
echo face>"%PAVC_TEST_OUT%\assets\face\head.txt"
echo example>"%PAVC_TEST_OUT%\.env.example"
exit /b 0
'@
    [IO.File]::WriteAllText((Join-Path $tools 'dotnet.cmd'), $fakeDotnet)
    [IO.File]::WriteAllText((Join-Path $tools 'gh.cmd'), '@powershell.exe -NoProfile -File "%PAVC_GH_SCRIPT%" %*' + "`r`n" + '@exit /b %errorlevel%' + "`r`n")
    $fakeGh = @'
if ($args[0] -eq 'api' -and $args[1] -eq 'repos/test/repo') {
    if ($env:PAVC_GH_MODE -eq 'repo-error') { exit 1 }
    Write-Output 'test/repo'; exit 0
}
if ($args[0] -eq 'api' -and $args[1] -eq '--include') {
    switch ($env:PAVC_GH_MODE) {
        'exists' { Write-Output 'HTTP/2.0 200 OK'; exit 0 }
        'forbidden' { Write-Output 'HTTP/2.0 403 Forbidden'; exit 1 }
        'network' { Write-Output 'connection failed'; exit 1 }
        default { Write-Output 'HTTP/2.0 404 Not Found'; exit 1 }
    }
}
if ($args[0] -eq 'release' -and $args[1] -eq 'create') {
    Copy-Item -LiteralPath $args[3],$args[4] -Destination $env:PAVC_RECORDS
    [IO.File]::WriteAllLines((Join-Path $env:PAVC_RECORDS 'arguments.txt'), [string[]]$args)
    exit 0
}
exit 2
'@
    $ghScript = Join-Path $tools 'fake-gh.ps1'
    [IO.File]::WriteAllText($ghScript, $fakeGh)
    $env:PATH = "$tools;$($old.PATH)"
    $env:PAVC_TEST_OUT = Join-Path $repo 'publish\installer-app'
    $env:PAVC_GH_SCRIPT = $ghScript
    $env:PAVC_RECORDS = $records

    Run-Git @('init', '--bare', $remote)
    Run-Git @('init', '-b', 'main', $repo)
    Push-Location $repo
    try {
        Run-Git @('config', 'user.name', 'Installer Test')
        Run-Git @('config', 'user.email', 'installer-test@example.invalid')
        Run-Git @('config', 'core.hooksPath', (Join-Path $fixture 'no-hooks'))
        Run-Git @('remote', 'add', 'origin', $remote)
        Run-Git @('add', '.')
        Run-Git @('commit', '-m', 'Initial fixture')
        Run-Git @('push', '-u', 'origin', 'main')

        [IO.File]::WriteAllText((Join-Path $repo 'dirty.txt'), 'dirty')
        Run-Release 'missing' $false 'uncommitted changes'
        Remove-Item -LiteralPath (Join-Path $repo 'dirty.txt')
        Run-Git @('switch', '-c', 'other')
        Run-Release 'missing' $false 'check out main'
        Run-Git @('switch', 'main')
        [IO.File]::WriteAllText((Join-Path $repo 'change.txt'), 'new')
        Run-Git @('add', 'change.txt')
        Run-Git @('commit', '-m', 'Unpushed fixture')
        Run-Release 'missing' $false 'not origin/main'
        Run-Git @('push', 'origin', 'main')
        Run-Git @('tag', 'v9.9.9')
        Run-Release 'missing' $false 'tag v9.9.9 already exists'
        Run-Git @('tag', '-d', 'v9.9.9')
        Run-Release 'repo-error' $false 'cannot access GitHub repository'
        Run-Release 'exists' $false 'release v9.9.9 already exists'
        Run-Release 'forbidden' $false 'GitHub release lookup failed'
        Run-Release 'network' $false 'GitHub release lookup failed'
        if (Get-ChildItem -LiteralPath $records -Force) { throw 'A refusal uploaded an asset.' }
        Run-Release 'missing' $true 'Published v9.9.9'

        $setup = Join-Path $records 'PersonalAssistantVoiceChat-Setup-9.9.9.exe'
        $sum = "$setup.sha256"
        if (-not (Test-Path -LiteralPath $setup) -or -not (Test-Path -LiteralPath $sum)) { throw 'Missing uploaded assets.' }
        $hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
        if ((Get-Content -LiteralPath $sum -Raw) -ne "$hash  $(Split-Path $setup -Leaf)`n") { throw 'Incorrect uploaded checksum.' }
        $head = (& git rev-parse HEAD).Trim()
        $arguments = Get-Content -LiteralPath (Join-Path $records 'arguments.txt')
        if (-not ($arguments -contains $head)) { throw 'Release was not pinned to the checked commit.' }
        $result = Start-Process -FilePath $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$installed`"" -Wait -PassThru
        if ($result.ExitCode -ne 0) { throw "Fixture installation failed: $($result.ExitCode)" }
        foreach ($model in $models) {
            if (-not (Test-Path -LiteralPath (Join-Path $installed $model))) { throw "Model file not packaged: $model" }
        }
        foreach ($file in Get-ChildItem -LiteralPath $installed -Recurse -File -Force) {
            $text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file.FullName))
            foreach ($canary in $canaries) {
                if ($text.Contains($canary)) { throw "Uploaded installer contains a secret canary in $($file.Name)." }
            }
        }
        Write-Host 'Release verification passed.'
    }
    finally { Pop-Location }
}
finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key, $old[$key], 'Process') }
    $uninstaller = Join-Path $installed 'unins000.exe'
    if (Test-Path -LiteralPath $uninstaller) {
        $result = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
        if ($result.ExitCode -ne 0) { throw "Fixture uninstall failed: $($result.ExitCode)" }
    }
    if (Test-Path -LiteralPath $fixture) { Remove-Item -LiteralPath $fixture -Recurse -Force }
}
