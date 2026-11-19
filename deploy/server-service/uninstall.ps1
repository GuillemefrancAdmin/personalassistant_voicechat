# Stops and removes the PersonalAssistantVoiceChat Windows service. Run from an administrator PowerShell.
# The repo, .env and the logs are left in place: `uv run server.py` keeps working.
#
#   .\deploy\server-service\uninstall.ps1
#   ... -KeepFirewallRule   # leave the rule created by install.ps1 -OpenFirewall
param([switch]$KeepFirewallRule)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '_common.ps1')
Assert-Admin 'uninstall.ps1'

$before = @($LegacyServiceName, $ServiceName | Where-Object { Get-Service $_ -ErrorAction SilentlyContinue })
Remove-AllServices   # this service, and the one from before the app was renamed
if (-not $before) { Write-Host "$ServiceName is not installed." }

if (-not $KeepFirewallRule) {
    foreach ($rule in 'PersonalAssistantVoiceChat server', 'Gemma4Transcribe server') {
        Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    }
}
Write-Host "Left in place: $RepoRoot (code and .env) and $LogDir. Run the server by hand with: uv run server.py"
