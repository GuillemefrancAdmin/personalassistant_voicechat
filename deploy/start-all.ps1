# Starts (or re-applies) the Docker stacks personalassistant_voicechat needs, in order.
# LM Studio is started by hand (see lm-studio/README.md).
#
# Every deploy pulls the newest images first (project rule).
#
#   .\deploy\start-all.ps1                      # searxng, llama-swap stack (llama-swap + gemma-audio + nomic-embed + qwen35-9b + voice-emotion), whisper, voicestudio
#   .\deploy\start-all.ps1 -WithLiteLLM         # also the LiteLLM stack (now in D:\Github\memory\mem0\litellm)
#   ... -LiteLLMDir <path>                      # where that stack lives, if elsewhere
#   ... -LlamaSwapDir <path>                    # where the llama-swap stack lives (default D:\Github\inferenceEngine\llama-swap\local-deploy)
#   ... -Recreate                               # recreate containers even if unchanged
#   ... -NoPull                                 # skip the pull (offline only)
#   ... -NoWarmUp                               # don't load the models at the end
#
# At the end, warm-up.ps1 loads every model (relay model, Gemma, web search, voices) so
# the first question is fast. Start LM Studio first, or the relay model step times out.
param([switch]$WithLiteLLM, [switch]$NoPull, [switch]$Recreate, [switch]$NoWarmUp,
      [string]$LiteLLMDir = (Join-Path $PSScriptRoot '..\..\memory\mem0\litellm'),
      [string]$LlamaSwapDir = (Join-Path $PSScriptRoot '..\..\inferenceEngine\llama-swap\local-deploy'))

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
# searxng joins the litellm_default network, so it starts after LiteLLM.
# gemma-audio and nomic-embed now run in the llama-swap stack (one compose project).
$stacks = @('searxng', 'llama-swap', 'whisper', 'voicestudio')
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
    # The LiteLLM stack (proxy + Postgres + Qdrant/Mem0) moved out of this repo.
    $dir = switch ($s) { 'litellm' { $LiteLLMDir } 'llama-swap' { $LlamaSwapDir } default { Join-Path $root $s } }
    # whisper needs no .env (its defaults are in the compose file).
    if ($s -ne 'whisper' -and -not (Test-Path (Join-Path $dir '.env'))) {
        throw "$s\.env is missing: copy $s\.env.example to $s\.env and fill it in."
    }
    Write-Host "== $s" -ForegroundColor Cyan
    # litellm's image is built locally (local/litellm-mem0): pull only the others.
    if (-not $NoPull) { Invoke-Compose $dir @('pull', '--ignore-buildable') }
    $up = @('up', '-d', '--remove-orphans')
    # voice-emotion's image is built from deploy\voice-emotion (its build pulls the newest base image).
    if ($s -eq 'llama-swap') { $up += '--build' }
    if ($Recreate) { $up += '--force-recreate' }
    Invoke-Compose $dir $up
}

Write-Host "`nContainers:" -ForegroundColor Cyan
docker ps --format "{{.Names}} | {{.Status}}"
if (-not $NoWarmUp) {
    Write-Host ''
    & (Join-Path $root 'warm-up.ps1')
}

Write-Host "`nGPU memory:" -ForegroundColor Cyan
nvidia-smi --query-gpu=index,memory.used,memory.free --format=csv
