# Starts (or re-applies) the Docker stacks gemma4-transcribe needs, in order.
# LM Studio is started by hand (see lm-studio/README.md).
#
# Every deploy pulls the newest images first (project rule).
#
#   .\deploy\start-all.ps1                      # searxng, gemma-audio, voicestudio
#   .\deploy\start-all.ps1 -WithLiteLLM         # also the LiteLLM stack from this repo
#   ... -Recreate                               # recreate containers even if unchanged
#   ... -NoPull                                 # skip the pull (offline only)
param([switch]$WithLiteLLM, [switch]$NoPull, [switch]$Recreate)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
# searxng joins the litellm_default network, so it starts after LiteLLM.
$stacks = @('searxng', 'gemma-audio', 'voicestudio')
if ($WithLiteLLM) { $stacks = @('litellm') + $stacks }

# Compose prints progress on stderr: PowerShell 5.1 would turn that into an
# error under 'Stop', so run it under 'Continue' and judge by the exit code.
function Invoke-Compose([string]$dir, [string[]]$composeArgs) {
    # Run from the folder (no -f) so Compose also merges docker-compose.override.yml.
    Push-Location $dir
    $ErrorActionPreference = 'Continue'
    try { docker compose @composeArgs } finally { Pop-Location; $ErrorActionPreference = 'Stop' }
    if ($LASTEXITCODE -ne 0) { throw "docker compose $($composeArgs -join ' ') failed in $dir" }
}

foreach ($s in $stacks) {
    $dir = Join-Path $root $s
    if (-not (Test-Path (Join-Path $dir '.env'))) {
        throw "$s\.env is missing: copy $s\.env.example to $s\.env and fill it in."
    }
    Write-Host "== $s" -ForegroundColor Cyan
    if (-not $NoPull) { Invoke-Compose $dir @('pull') }
    $up = @('up', '-d', '--remove-orphans')
    if ($Recreate) { $up += '--force-recreate' }
    Invoke-Compose $dir $up
}

Write-Host "`nContainers:" -ForegroundColor Cyan
docker ps --format "{{.Names}} | {{.Status}}"
Write-Host "`nGPU memory:" -ForegroundColor Cyan
nvidia-smi --query-gpu=index,memory.used,memory.free --format=csv
