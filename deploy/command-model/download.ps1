<#
.SYNOPSIS
  Downloads the French command model used by « Commandes vocales » (Vosk, vosk-model-small-fr-0.22, about 41 MB)
  into models\commands\. Skips the download when the model is already there.
#>
[CmdletBinding()]
param(
    [string]$Name = 'vosk-model-small-fr-0.22',
    [string]$Destination = ''
)
$ErrorActionPreference = 'Stop'
if (-not $Destination) {
    $root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
    $Destination = Join-Path $root 'models\commands'
}
$target = Join-Path $Destination $Name
if (Test-Path (Join-Path $target 'am')) {
    Write-Host "Already present: $target"
    return
}
New-Item -ItemType Directory -Force $Destination | Out-Null
$url = "https://alphacephei.com/vosk/models/$Name.zip"
$zip = Join-Path $Destination "$Name.download.zip"
Write-Host "Downloading $url"
Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
Expand-Archive -Path $zip -DestinationPath $Destination -Force
Remove-Item $zip
Write-Host "Saved $target"
