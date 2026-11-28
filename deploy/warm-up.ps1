# Loads every model personalassistant_voicechat uses, so the first question after a start is fast:
# the relay model (CONTINUE_MODEL, LM Studio), then Gemma (LITELLM_MODEL) with text and
# with a short silent clip (the audio encoder), Whisper (WHISPER_URL), the web search (WEB_SEARCH_TOOL) and each
# allowed Voice Studio voice. Gemma goes last: every question starts with it, and it shares
# GPU 0 with the relay model.
#
# Settings come from the repository's .env (same variables as the app). Services that are
# still starting are retried until -TimeoutSec. Run by start-all.ps1; also runnable alone:
#
#   .\deploy\warm-up.ps1
#   .\deploy\warm-up.ps1 -TimeoutSec 600      # wait longer for slow model loads
param(
    [string]$EnvFile = (Join-Path (Split-Path $PSScriptRoot -Parent) '.env'),
    [int]$TimeoutSec = 300
)

$ErrorActionPreference = 'Stop'

function Read-EnvFile([string]$path) {
    $values = @{}
    if (-not (Test-Path $path)) { return $values }
    foreach ($line in Get-Content $path -Encoding UTF8) {
        $t = $line.Trim()
        if ($t.Length -eq 0 -or $t.StartsWith('#')) { continue }
        if ($t.StartsWith('export ')) { $t = $t.Substring(7).Trim() }
        $i = $t.IndexOf('=')
        if ($i -lt 1) { continue }
        $k = $t.Substring(0, $i).Trim()
        $v = $t.Substring($i + 1).Trim()
        if ($v.Length -ge 2 -and (($v[0] -eq '"' -and $v[-1] -eq '"') -or ($v[0] -eq "'" -and $v[-1] -eq "'"))) {
            $v = $v.Substring(1, $v.Length - 2)
        }
        $values[$k] = $v
    }
    $values
}

$dotEnv = Read-EnvFile $EnvFile
function Get-Setting([string]$key, [string]$default) {
    if ($dotEnv.ContainsKey($key)) { return $dotEnv[$key] }  # .env wins, as in the app
    $fromEnv = [Environment]::GetEnvironmentVariable($key)
    if ($null -ne $fromEnv) { return $fromEnv }
    $default
}

$llmUrl = (Get-Setting 'LITELLM_BASE_URL' 'http://localaitools:4000/v1').TrimEnd('/')
$llmKey = Get-Setting 'LITELLM_API_KEY' ''
$gemma = Get-Setting 'LITELLM_MODEL' 'fast-local'
$relay = (Get-Setting 'CONTINUE_MODEL' 'reasoning-local').Trim()
$effort = (Get-Setting 'CONTINUE_REASONING_EFFORT' 'low').Trim()
$searchTool = (Get-Setting 'WEB_SEARCH_TOOL' '').Trim()
$whisperUrl = (Get-Setting 'WHISPER_URL' '').Trim().TrimEnd('/')
$whisperKey = (Get-Setting 'WHISPER_API_KEY' '').Trim()
# Through LiteLLM (WHISPER_URL = LITELLM_BASE_URL): its key, as in the app.
if (-not $whisperKey -and $whisperUrl -eq $llmUrl) { $whisperKey = $llmKey }
$whisperModel = (Get-Setting 'WHISPER_MODEL' 'whisper').Trim()
# Speech goes through LiteLLM (its key, its voicestudio-tts route); the voice list is read from Voice Studio itself.
$vsVoicesUrl = (Get-Setting 'VOICE_STUDIO_VOICES_URL' 'http://localaitools:3900').TrimEnd('/')
$vsModel = (Get-Setting 'VOICE_STUDIO_MODEL' 'voicestudio-tts').Trim()
if (-not $vsModel) { $vsModel = 'voicestudio-tts' }
$vsVoice = Get-Setting 'VOICE_STUDIO_VOICE' 'default'
$vsLanguage = (Get-Setting 'VOICE_STUDIO_LANGUAGE' 'fr').Trim()
$vsVoices = @((Get-Setting 'VOICE_STUDIO_VOICES' '').Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })

$llmHeaders = @{ Authorization = "Bearer $llmKey" }
$vsHeaders = @{}
$deadline = (Get-Date).AddSeconds($TimeoutSec)

function Invoke-Json([string]$uri, [hashtable]$headers, $body, [int]$timeout = 300) {
    $json = $body | ConvertTo-Json -Depth 10 -Compress
    Invoke-WebRequest -Uri $uri -Method Post -Headers $headers -UseBasicParsing -TimeoutSec $timeout `
        -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($json))
}

# Runs one warm-up step, retrying while the service is still starting.
function Invoke-Step([string]$name, [scriptblock]$action) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $tries = 0
    while ($true) {
        $tries++
        try {
            & $action | Out-Null
            Write-Host ("  {0,-34} {1,6:N1} s" -f $name, $sw.Elapsed.TotalSeconds) -ForegroundColor Green
            return $true
        }
        catch {
            if ((Get-Date) -ge $deadline) {
                Write-Host ("  {0,-34} failed after {1} tries: {2}" -f $name, $tries, $_.Exception.Message) -ForegroundColor Yellow
                return $false
            }
            Start-Sleep -Seconds 3
        }
    }
}

# 0.5 s of silence as a 16 kHz mono 16-bit WAV, the format the app sends.
function New-SilentWavBase64 {
    $rate = 16000; $samples = 8000; $dataBytes = $samples * 2
    $ms = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter($ms)
    $w.Write([Text.Encoding]::ASCII.GetBytes('RIFF')); $w.Write([int](36 + $dataBytes))
    $w.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt ')); $w.Write([int]16); $w.Write([int16]1); $w.Write([int16]1)
    $w.Write([int]$rate); $w.Write([int]($rate * 2)); $w.Write([int16]2); $w.Write([int16]16)
    $w.Write([Text.Encoding]::ASCII.GetBytes('data')); $w.Write([int]$dataBytes); $w.Write((New-Object byte[] $dataBytes))
    $w.Flush()
    [Convert]::ToBase64String($ms.ToArray())
}

function Get-Chat([string]$model, [string]$text) {
    @{ model = $model; max_tokens = 5; stream = $false; messages = @(@{ role = 'user'; content = $text }) }
}

Write-Host "== warm-up (timeout $TimeoutSec s)" -ForegroundColor Cyan
$failed = 0

if ($relay) {
    $body = Get-Chat $relay 'Dis bonjour.'
    if ($effort) { $body['reasoning_effort'] = $effort }
    if (-not (Invoke-Step "relay model ($relay)" { Invoke-Json "$llmUrl/chat/completions" $llmHeaders $body })) { $failed++ }
}

if (-not (Invoke-Step "gemma text ($gemma)" { Invoke-Json "$llmUrl/chat/completions" $llmHeaders (Get-Chat $gemma 'Dis bonjour.') })) { $failed++ }

$wav = New-SilentWavBase64
$audioBody = @{
    model = $gemma; max_tokens = 5; stream = $false; temperature = 0
    messages = @(@{ role = 'user'; content = @(
        @{ type = 'input_audio'; input_audio = @{ data = $wav; format = 'wav' } },
        @{ type = 'text'; text = 'Transcribe the audio in French.' }) })
}
if (-not (Invoke-Step "gemma audio ($gemma)" { Invoke-Json "$llmUrl/chat/completions" $llmHeaders $audioBody })) { $failed++ }

if ($whisperUrl) {
    # Whisper (faster-whisper): the same silent clip as a file upload (curl.exe does the multipart form).
    $wavFile = Join-Path $env:TEMP 'pavc-warmup-silence.wav'
    [IO.File]::WriteAllBytes($wavFile, [Convert]::FromBase64String($wav))
    $auth = if ($whisperKey) { @('-H', "Authorization: Bearer $whisperKey") } else { @() }
    if (-not (Invoke-Step "whisper ($whisperModel)" {
        $out = & curl.exe -s --fail-with-body --max-time 120 @auth -F "file=@$wavFile;type=audio/wav" -F "model=$whisperModel" -F 'language=fr' "$whisperUrl/audio/transcriptions"
        if ($LASTEXITCODE -ne 0) { throw "curl exit $LASTEXITCODE $out" }
    })) { $failed++ }
}

if ($searchTool) {
    $searchBody = @{ query = 'meteo Montreal'; max_results = 5 }
    if (-not (Invoke-Step "web search ($searchTool)" { Invoke-Json "$llmUrl/search/$searchTool" $llmHeaders $searchBody 30 })) { $failed++ }
}

# Voices: the allowed ones (VOICE_STUDIO_VOICES, matched by id or name), else the default.
$voiceIds = @($vsVoice)
if ($vsVoices.Count -gt 0) {
    $listed = $null
    $null = Invoke-Step 'voice list (Voice Studio)' {
        $script:listed = (Invoke-WebRequest -Uri "$vsVoicesUrl/v1/audio/voices" -Headers $vsHeaders -UseBasicParsing -TimeoutSec 30).Content | ConvertFrom-Json
    }
    if ($listed) {
        $found = @()
        foreach ($wanted in $vsVoices) {
            $match = $listed.voices | Where-Object {
                ($_.id -eq $wanted) -or ($_.voice_id -eq $wanted) -or ($_.name -and $_.name.ToLowerInvariant() -eq $wanted.ToLowerInvariant())
            } | Select-Object -First 1
            if ($match) { $found += $(if ($match.id) { $match.id } else { $match.voice_id }) }
        }
        if ($found.Count -gt 0) { $voiceIds = $found | Select-Object -Unique }
    }
}
foreach ($v in $voiceIds) {
    $ttsBody = @{ model = $vsModel; voice = $v; input = 'Bonjour.'; response_format = 'pcm'; stream_format = 'audio' }
    if ($vsLanguage) { $ttsBody['language'] = $vsLanguage }
    if (-not (Invoke-Step "voice ($v)" { Invoke-Json "$llmUrl/audio/speech" $llmHeaders $ttsBody 120 })) { $failed++ }
}

if ($failed -gt 0) {
    Write-Host "Warm-up: $failed step(s) failed; the first question may be slow." -ForegroundColor Yellow
}
else {
    Write-Host 'Warm-up done: every model is loaded.' -ForegroundColor Green
}
