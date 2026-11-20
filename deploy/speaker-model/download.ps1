<#
.SYNOPSIS
  Downloads the speaker-embedding model used by "Reconnaître les voix" into models\speaker\.
  Skips the download when the file is already there.
#>
[CmdletBinding()]
param(
    [string]$Name = 'wespeaker_en_voxceleb_resnet34_LM.onnx',
    [string]$Destination = ''
)
$ErrorActionPreference = 'Stop'
if (-not $Destination) {
    $root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
    $Destination = Join-Path $root 'models\speaker'
}
$target = Join-Path $Destination $Name
if (Test-Path $target) {
    Write-Host "Already present: $target"
    return
}
New-Item -ItemType Directory -Force $Destination | Out-Null
$url = "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/$Name"
$tmp = "$target.part"
Write-Host "Downloading $url"
Invoke-WebRequest -Uri $url -OutFile $tmp -UseBasicParsing
Move-Item -Force $tmp $target
Write-Host "Saved $target ($([math]::Round((Get-Item $target).Length / 1MB, 1)) MB)"
