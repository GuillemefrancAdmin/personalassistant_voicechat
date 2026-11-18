# Tests the smart-router virtual model and shows which real model answered.
#   .\deploy\litellm\test-smart-router.ps1
# The key is LITELLM_MASTER_KEY from .env in this folder.
param([string]$BaseUrl = "http://localhost:4000")

$envFile = Join-Path $PSScriptRoot '.env'
$line = Get-Content $envFile | Where-Object { $_ -like 'LITELLM_MASTER_KEY=*' } | Select-Object -First 1
if (-not $line) { throw "LITELLM_MASTER_KEY not found in $envFile" }
$key = ($line -replace '^LITELLM_MASTER_KEY=', '').Trim('"')
$headers = @{ Authorization = "Bearer $key"; "Content-Type" = "application/json" }

$prompts = @(
  @{ label = "SIMPLE";   text = "Dis bonjour en un mot." },
  @{ label = "COMPLEXE"; text = "Écris en Python un algorithme de Dijkstra optimisé avec un tas binaire, explique sa complexité temporelle étape par étape, puis démontre pourquoi il échoue avec des poids négatifs et propose une alternative." }
)
foreach ($p in $prompts) {
  $body = @{ model = "smart-router"; messages = @(@{ role = "user"; content = $p.text }); max_tokens = 3000 } | ConvertTo-Json -Depth 5
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $r = Invoke-WebRequest -Uri "$BaseUrl/v1/chat/completions" -Method Post -Headers $headers -Body ([Text.Encoding]::UTF8.GetBytes($body)) -TimeoutSec 900 -UseBasicParsing
  $sw.Stop()
  $j = [Text.Encoding]::UTF8.GetString($r.RawContentStream.ToArray()) | ConvertFrom-Json
  Write-Host "===== $($p.label) ($([math]::Round($sw.Elapsed.TotalSeconds,1)) s) =====" -ForegroundColor Cyan
  Write-Host "model (response)         : $($j.model)"
  Write-Host "x-litellm-model-id       : $($r.Headers['x-litellm-model-id'])"
  Write-Host "x-litellm-model-api-base : $($r.Headers['x-litellm-model-api-base'])"
  $txt = $j.choices[0].message.content
  if ($txt.Length -gt 200) { $txt = $txt.Substring(0, 200) + "..." }
  Write-Host "Excerpt: $txt`n"
}
