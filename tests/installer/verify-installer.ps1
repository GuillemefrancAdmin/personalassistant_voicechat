param([switch]$PackagingOnly)

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$iscc = @((Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe', 'C:\Program Files\Inno Setup 6\ISCC.exe') |
    Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) { $iscc = (Get-Command iscc -ErrorAction SilentlyContinue).Source }
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) not found.' }

$fixture = Join-Path ([IO.Path]::GetTempPath()) ("pavc-installer-test-" + [guid]::NewGuid())
$oldPath = $env:PATH
$oldOutput = $env:PAVC_TEST_OUT
$appOut = Join-Path $fixture 'publish\installer-app'
$installed = Join-Path $fixture 'installed'
$canaries = @('test-github-token-canary-43', 'test-api-key-canary-59', 'test-other-secret-canary-67')

try {
    foreach ($dir in @('installer', 'assets\icon', 'tools')) {
        New-Item -ItemType Directory -Path (Join-Path $fixture $dir) -Force | Out-Null
    }
    Copy-Item (Join-Path $root 'Directory.Build.props') $fixture
    Copy-Item (Join-Path $root 'installer\build-installer.ps1') (Join-Path $fixture 'installer')
    Copy-Item (Join-Path $root 'installer\env.template') (Join-Path $fixture 'installer')
    Copy-Item (Join-Path $root 'assets\icon\app.ico') (Join-Path $fixture 'assets\icon')
    [IO.File]::WriteAllLines((Join-Path $fixture '.env'), @(
        "GITHUB_UPDATE_TOKEN=$($canaries[0])", "LITELLM_API_KEY=$($canaries[1])", "OTHER_SECRET=$($canaries[2])"
    ))
    $script = Get-Content (Join-Path $root 'installer\PersonalAssistantVoiceChat.iss') -Raw
    $script = $script.Replace('6F1E8C2A-4B7D-4E39-9A51-3C2D7B8E9F10', ([guid]::NewGuid().ToString()))
    $script = $script.Replace('#define AppName "Personal Assistant Voicechat"', ('#define AppName "PavcTest' + [guid]::NewGuid().ToString('N') + '"'))
    $script = $script.Replace('AppMutex=PersonalAssistantVoiceChat', 'AppMutex=PavcInstallerTestMutex')
    $script = $script.Replace("CheckForMutexes('PersonalAssistantVoiceChat')", "CheckForMutexes('PavcInstallerTestMutex')")
    # Omit shortcuts and application launch in the fixture.
    $script = [regex]::Replace($script, '(?s)\[Icons\].*?\[Code\]', '[Code]')
    [IO.File]::WriteAllText((Join-Path $fixture 'installer\PersonalAssistantVoiceChat.iss'), $script, (New-Object Text.UTF8Encoding $true))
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
    [IO.File]::WriteAllText((Join-Path $fixture 'tools\dotnet.cmd'), $fakeDotnet)
    $env:PATH = "$(Join-Path $fixture 'tools');$oldPath"
    $env:PAVC_TEST_OUT = $appOut
    New-Item -ItemType Directory -Path $appOut -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $appOut 'stale.txt'), $canaries[2])
    & (Join-Path $fixture 'installer\build-installer.ps1') -Version '9.9.9' -OptionalModels -Iscc $iscc -StripKeys -ServerHost 'test.invalid'
    if (Test-Path -LiteralPath (Join-Path $appOut 'stale.txt')) { throw 'Stale output was retained.' }
    $installer = Join-Path $fixture 'publish\installer\PersonalAssistantVoiceChat-Setup-9.9.9.exe'
    if (-not (Test-Path -LiteralPath $installer)) { throw 'Installer was not built.' }
    $result = Start-Process -FilePath $installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$installed`"" -Wait -PassThru
    if ($result.ExitCode -ne 0) { throw "Fresh installation failed: $($result.ExitCode)" }
    foreach ($file in Get-ChildItem -LiteralPath $installed -Recurse -File -Force) {
        $text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file.FullName))
        foreach ($canary in $canaries) {
            if ($text.Contains($canary)) { throw "A local secret canary was packaged in $($file.Name)." }
        }
    }
    $envFile = Join-Path $installed '.env'
    if (-not (Test-Path -LiteralPath $envFile)) { throw 'Fresh installation did not create .env.' }
    if (-not $PackagingOnly) {
        $original = [Text.Encoding]::UTF8.GetBytes("GITHUB_UPDATE_TOKEN=client-token`r`nLITELLM_API_KEY=client-key`r`n")
        [IO.File]::WriteAllBytes($envFile, $original)
        $settingsFile = Join-Path $installed 'settings.env'
        [IO.File]::WriteAllText($settingsFile, 'client-overrides')
        foreach ($options in @(@('/UPDATE'), @())) {
            $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$installed`"") + $options
            $result = Start-Process -FilePath $installer -ArgumentList $arguments -Wait -PassThru
            if ($result.ExitCode -ne 0) { throw "Update or reinstall failed: $($result.ExitCode)" }
            if ((Get-FileHash -LiteralPath $envFile -Algorithm SHA256).Hash -ne
                ([BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($original)).Replace('-', ''))) {
                throw 'Update or reinstall changed the client configuration.'
            }
            if ([IO.File]::ReadAllText($settingsFile) -ne 'client-overrides') { throw 'User overrides changed.' }
        }
    }
    Write-Host 'Installer verification passed.'
}
finally {
    $env:PATH = $oldPath
    $env:PAVC_TEST_OUT = $oldOutput
    $uninstaller = Join-Path $installed 'unins000.exe'
    if (Test-Path -LiteralPath $uninstaller) {
        $result = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
        if ($result.ExitCode -ne 0) { throw "Fixture uninstall failed: $($result.ExitCode)" }
    }
    if (Test-Path -LiteralPath $fixture) { Remove-Item -LiteralPath $fixture -Recurse -Force }
}
