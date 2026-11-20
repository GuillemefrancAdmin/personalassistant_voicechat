<#
.SYNOPSIS
  Loads Gemma 4 26B-A4B in LM Studio split across both GPUs.

.DESCRIPTION
  `lms load` has no multi-GPU split flag; LM Studio reads the split from
  ~/.lmstudio/.internal/hardware-config.json (key load.gpuSplitConfig).
  Strategies: evenly | priorityOrder | tensor | custom (customRatio = weight per GPU).

  Default mode "balanced" uses the custom strategy and auto-calibrates the ratio so that
  TOTAL VRAM used ends up equal on both cards. That matters because GPU 0 drives the
  display and already holds ~4-5 GB for Windows/apps before the model loads.

.EXAMPLE
  .\Load-Gemma26B-Split.ps1                       # balanced total VRAM (default)
  .\Load-Gemma26B-Split.ps1 -Strategy evenly      # equal share of the model per card
  .\Load-Gemma26B-Split.ps1 -ContextLength 65536
#>
param(
    [string]$ModelKey      = 'gemma-4-26b-a4b-it',
    [ValidateSet('balanced', 'evenly', 'priorityOrder', 'tensor')]
    [string]$Strategy      = 'balanced',
    [int]$ContextLength    = 0,       # 0 = keep the model's saved default (96000)
    [string]$Identifier    = '',
    [int]$ToleranceMB      = 400,     # balanced mode: re-calibrate if cards differ by more
    [int]$MaxPasses        = 3
)

$lms = (Get-Command lms -ErrorAction SilentlyContinue).Source
if (-not $lms) { $lms = Join-Path $env:USERPROFILE '.lmstudio\bin\lms.exe' }
if (-not (Test-Path $lms)) { throw "lms CLI not found." }
if (-not (Get-Command nvidia-smi -ErrorAction SilentlyContinue)) { throw "nvidia-smi not found." }

$hwCfg = Join-Path $env:USERPROFILE '.lmstudio\.internal\hardware-config.json'
if (-not (Test-Path $hwCfg)) { throw "Not found: $hwCfg. Open LM Studio > Hardware once." }
if (-not (Test-Path "$hwCfg.orig")) { Copy-Item $hwCfg "$hwCfg.orig" }   # one-time original backup

function Get-GpuUsedMB {
    nvidia-smi --query-gpu=memory.used --format=csv,noheader,nounits |
        ForEach-Object { [double]$_.Trim() }
}

function Set-SplitConfig([string]$strategy, [double[]]$ratio = @()) {
    $r   = ($ratio | ForEach-Object { [int64]$_ }) -join ','
    $val = '{"strategy":"' + $strategy + '","disabledGpus":[],"priority":[],"customRatio":[' + $r + ']}'
    $raw = Get-Content $hwCfg -Raw
    if ($raw -notmatch '"load\.gpuSplitConfig"') {
        throw "hardware-config.json has no load.gpuSplitConfig. Pick a split strategy once in LM Studio > Hardware."
    }
    $new = [regex]::Replace($raw,
        '("key"\s*:\s*"load\.gpuSplitConfig"\s*,\s*"value"\s*:\s*)\{[^{}]*\}',
        { param($m) $m.Groups[1].Value + $val })
    [IO.File]::WriteAllText($hwCfg, $new, (New-Object Text.UTF8Encoding $false))
}

function Invoke-Load {
    $ErrorActionPreference = 'Continue'   # lms writes status text to stderr
    $loaded = & $lms ps 2>&1 | Out-String
    if ($loaded -match [regex]::Escape($ModelKey)) { & $lms unload $ModelKey 2>&1 | Out-Null }
    $a = @('load', $ModelKey, '--gpu', 'max', '-y')
    if ($ContextLength -gt 0) { $a += @('--context-length', $ContextLength) }
    if ($Identifier)          { $a += @('--identifier', $Identifier) }
    & $lms @a 2>&1 | Where-Object { "$_" -notmatch 'Loading ' } | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { throw "lms load failed (exit $LASTEXITCODE)" }
}

# Baseline (VRAM used by everything else) - measured with this model unloaded.
$ErrorActionPreference = 'Continue'
if ((& $lms ps 2>&1 | Out-String) -match [regex]::Escape($ModelKey)) { & $lms unload $ModelKey 2>&1 | Out-Null; Start-Sleep 2 }
$base = Get-GpuUsedMB
if ($base.Count -lt 2) { throw "Need 2 GPUs; nvidia-smi reports $($base.Count)." }
Write-Host ("Baseline VRAM in use: GPU0 {0:N0} MB, GPU1 {1:N0} MB" -f $base[0], $base[1]) -ForegroundColor DarkGray

if ($Strategy -ne 'balanced') {
    Set-SplitConfig $Strategy
    Write-Host "Split strategy: $Strategy" -ForegroundColor Cyan
    Invoke-Load
} else {
    # First guess: model ~ file size + KV/buffers; aim for equal totals.
    $modelMB = 21500
    $target  = ($base[0] + $base[1] + $modelMB) / 2
    $w0 = [Math]::Max(1, $target - $base[0]); $w1 = [Math]::Max(1, $target - $base[1])

    # Reuse the last calibrated ratio for this model/context if we have one.
    $cacheFile = Join-Path $PSScriptRoot 'gpu-split-cache.json'
    $cacheKey  = "$ModelKey|ctx=$ContextLength"
    $cache = @{}
    if (Test-Path $cacheFile) {
        (Get-Content $cacheFile -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $cache[$_.Name] = $_.Value }
    }
    if ($cache.ContainsKey($cacheKey)) { $w0 = [double]$cache[$cacheKey][0]; $w1 = [double]$cache[$cacheKey][1] }

    for ($pass = 1; $pass -le $MaxPasses; $pass++) {
        $ratio = @(($w0 * 1MB), ($w1 * 1MB))
        Set-SplitConfig 'custom' $ratio
        Write-Host ("Pass {0}: custom split {1:P0} / {2:P0}" -f $pass, ($w0/($w0+$w1)), ($w1/($w0+$w1))) -ForegroundColor Cyan
        Invoke-Load
        Start-Sleep 1
        $used = Get-GpuUsedMB
        $diff = $used[0] - $used[1]
        Write-Host ("  -> GPU0 {0:N0} MB, GPU1 {1:N0} MB (diff {2:N0} MB)" -f $used[0], $used[1], $diff)
        if ([Math]::Abs($diff) -le $ToleranceMB) {
            $cache[$cacheKey] = @($w0, $w1)
            $cache | ConvertTo-Json | Set-Content $cacheFile -Encoding UTF8
            break
        }

        # Re-aim using what each card actually took for its weight.
        $got0 = $used[0] - $base[0]; $got1 = $used[1] - $base[1]
        $tgt  = ($used[0] + $used[1]) / 2
        $w0 = [Math]::Max(1, $w0 * ($tgt - $base[0]) / [Math]::Max(1, $got0))
        $w1 = [Math]::Max(1, $w1 * ($tgt - $base[1]) / [Math]::Max(1, $got1))
    }
}

Write-Host "`nPer-GPU memory:" -ForegroundColor Cyan
nvidia-smi --query-gpu=index,name,memory.used,memory.total --format=csv
& $lms ps 2>&1 | ForEach-Object { "$_" }
