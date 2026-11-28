# Docker Desktop containers

The transcriber relies on two GPU containers running in Docker Desktop (WSL 2 backend), plus LM Studio on the host for the relay model:

| Container | What it serves | Port | GPU |
| --- | --- | --- | --- |
| `gemma-audio` | Gemma 4 E4B (audio + vision) through llama.cpp `llama-server`: transcription, short answers, the relay opening | `8091` | GPU 0 |
| `omnivoice-studio-gpu` (+ `omnivoice-llm-relay`) | Voice Studio with the OmniVoice engine: reads answers aloud | `3900` | GPU 1 |
| LM Studio (host, not Docker) | `gemma-4-26b-a4b-it` Q4_K_M, the stronger relay model (`CONTINUE_MODEL`) | `1234` | split over GPU 0 and 1 |
| `searxng` | SearXNG metasearch behind LiteLLM's `web-search` tool: web search for the relay model | `8095` (loopback) | none |

The app reaches the containers through the LiteLLM proxy (`litellm-proxy`, port `4000`) for Gemma, and directly for Voice Studio. The reference machine has two RTX 5060 Ti 16 GB cards.

## Choosing a GPU under Docker Desktop

Docker Desktop's WSL 2 backend **ignores** `device_ids` and `count` in `deploy.resources.reservations.devices`. Every container sees both GPUs, and:

- llama.cpp spreads the model over every GPU it sees;
- PyTorch (OmniVoice) picks `cuda:0`, which is the GPU with the Windows desktop.

What actually pins a container to one GPU is the **`CUDA_VISIBLE_DEVICES`** environment variable. Keep `device_ids` set to the same index, so the file still works on a Linux host. The indexes match `nvidia-smi` on Windows. Check them by UUID:

```powershell
nvidia-smi --query-gpu=index,uuid --format=csv
```

## VRAM budget

Measured with all three models loaded and the desktop running on GPU 0:

| | GPU 0 | GPU 1 |
| --- | --- | --- |
| Windows desktop and apps | ~1–1.5 GB | — |
| LM Studio 26B (context 262k) | ~11 GB | ~10 GB |
| `gemma-audio` (E4B Q4_K_M 5.0 GB + mmproj 0.9 GB, `-c 65536`, f16 KV cache) | +3.4 GB measured | — |
| OmniVoice | — | +2.2 GB, after the first request |
| **Free** | **~0.4 GB** | **~3.7 GB** |

Since then, `gemma-audio` runs with `-c 32768` and a q8_0 KV cache, which freed another ~0.6 GB on GPU 0 (measured 2026-11-19).

GPU 0 is close to full. If it runs out, Windows silently moves memory to system RAM and everything slows down. To make room, in order of payoff:

1. In LM Studio, load the 26B with a 16k–32k context instead of 262k.
2. Lower `gemma-audio`'s context further, from `GEMMA_CONTEXT=32768` to `16384` (8k per slot). That still fits a transcription clip or a short answer.
3. In LM Studio, offload a few MoE expert layers to the CPU. The model uses only about 4B parameters per token, so it stays fast.

A container that exits with code **137** usually ran out of memory.

## The deployment files

The compose files, `.env` templates and LiteLLM config live in [../deploy/](../deploy/), one folder per service. [deploy/README.md](../deploy/README.md) gives the order to start them in. The notes below explain the settings that aren't obvious.

### `gemma-audio` ([deploy/gemma-audio](../deploy/gemma-audio/docker-compose.yml))

- LM Studio can't serve this model for the app, because it rejects any message content other than `text` and `image_url`. llama.cpp's server accepts `input_audio` once it has the audio projector, `mmproj-gemma-4-E4B-it-BF16.gguf`.
- The model folder is mounted read-only, so LM Studio and llama.cpp share one copy of the files (`GEMMA_MODELS_DIR`).
- `--alias gemma-4-e4b-it-audio` is the model name the LiteLLM entry asks for.
- `--reasoning off`: transcription needs no thinking phase, and thinking delays the first word.
- `-c 32768 -np 2` gives two parallel requests 16k of context each, enough for about 8–9 minutes of audio (4 s of speech is about 140 tokens). Set it with `GEMMA_CONTEXT` in `.env`.
- `-fa on -ctk q8_0 -ctv q8_0` stores the KV cache in 8 bits, which halves its size. The quantized V cache requires flash attention (`-fa on`).
- The healthcheck targets port 8091. The image's default check uses 8080, so the container would always show as `unhealthy`.
- Loading takes about **50 s**, because the files are read from a Windows folder mounted into WSL. The server is ready when its log shows `listening on http://0.0.0.0:8091`.

### Voice Studio ([deploy/voicestudio](../deploy/voicestudio/docker-compose.yml))

This is VoiceStudio's own `deploy/docker-compose.yml` (the `gpu` profile) merged with the local changes this app was tested with, so it no longer needs a VoiceStudio checkout:

- **`llm-relay`** (`socat`) lets Voice Studio reach the host's LiteLLM as `http://localhost:4000`, because Voice Studio only sends API keys over HTTP to loopback. Voice Studio shares this container's network, so port 3900 is published on `llm-relay`.
- **`hostname: voicestudio`** must not change. With no machine-id, Voice Studio derives its encryption key from hostname + user, and a random hostname would make its saved keys unreadable after every recreate.
- **`OMNIVOICE_API_KEY`** is required by Voice Studio. The app no longer sends it: speech goes through LiteLLM's `voicestudio-tts` route (LiteLLM reaches port 3900 as `host.docker.internal` and sends the key as its `VOICESTUDIO_API_KEY`), and the app authorises with `LITELLM_API_KEY`. Port 3900 stays loopback-only, plus the Tailscale address for the voice list (`VOICE_STUDIO_VOICES_URL`). The engine is chosen on the server (`POST /engines/select`), not by `VOICE_STUDIO_MODEL`.
- **`OMNIVOICE_DATA_VOLUME`** holds the models (about 4 GB), saved voices and the database. `deploy_omnivoice-data` reuses the original checkout's volume.
- **A Tailscale port** goes in a git-ignored `docker-compose.override.yml`, copied from `docker-compose.override.example.yml`.
- OmniVoice loads its model on the **first** speech request (about 22 s). Later sentences take a fraction of a second.

### LiteLLM (`D:\Github\memory\mem0\litellm`)

`config.yaml` is the full config of the local stack. The app uses two of its groups: `gemma-audio` (llama.cpp, port 8091) and `reasoning-local` (LM Studio, port 1234). The others (`fast-local`, `complex-local`, `router-judge`, `smart-router`) serve other clients. The master key comes from `.env` (`os.environ/LITELLM_MASTER_KEY`), never from the file itself. If you already run LiteLLM for other apps, you can copy just the two entries the app needs.

### SearXNG and web search ([deploy/searxng](../deploy/searxng/docker-compose.yml))

- The relay model searches the web through LiteLLM: the app calls `POST /v1/search/web-search`, and LiteLLM's `search_tools` entry `web-search` (provider `searxng`) queries SearXNG. The provider lives only in `D:\Github\memory\mem0\litellm\config.yaml`, so Tavily, Brave or DuckDuckGo can replace SearXNG there without touching the app (commented examples in that file).
- SearXNG joins LiteLLM's `litellm_default` network, so LiteLLM reaches it as `http://searxng:8080`. Start the LiteLLM stack first: it creates that network (`start-all.ps1` does this in order). Port `127.0.0.1:8095` is published only for manual checks.
- [settings.yml](../deploy/searxng/settings.yml) turns on the JSON format (the API LiteLLM calls), turns off the bot limiter (one local client), and sets French as the default language.
- No API key or account. Queries go from SearXNG to the engines it aggregates (Google, Bing, DuckDuckGo, Wikipedia, …).
- The searxng provider ignores `max_results` and can return about 40–50 results, some with broken redirect URLs: the app keeps only the first few usable ones (`WEB_SEARCH_MAX_RESULTS`).

### LM Studio ([deploy/lm-studio](../deploy/lm-studio/README.md))

Load settings for the 26B relay model (context, GPU split), and why the app must send `CONTINUE_REASONING_EFFORT=none`.

## Transcriber `.env`

```dotenv
LITELLM_BASE_URL=http://<host>:4000/v1
LITELLM_API_KEY=sk-...
LITELLM_MODEL=gemma-audio
CONTINUE_MODEL=reasoning-local
CONTINUE_REASONING_EFFORT=none

VOICE_STUDIO_VOICES_URL=http://<host>:3900
VOICE_STUDIO_MODEL=voicestudio-tts
VOICE_STUDIO_LANGUAGE=fr
```

Port 3900 listens only on `127.0.0.1`, plus the Tailscale IP if you add the override. `<host>` must therefore be `localhost`, or a name that resolves to the Tailscale IP when the app runs on another machine.

## Checking the setup

Containers and GPU memory:

```powershell
docker ps --format "{{.Names}} | {{.Status}}"
nvidia-smi --query-gpu=index,memory.used,memory.free --format=csv
```

Which GPU each container uses:

```powershell
# Must print the UUID of GPU 1 (compare with nvidia-smi on Windows)
docker exec omnivoice-studio-gpu python -c "import torch;print(torch.cuda.device_count(), torch.cuda.get_device_properties(0).uuid)"

# Gemma: GPU 0's memory goes up by ~3–6 GB when the container starts
docker logs gemma-audio 2>&1 | Select-String "listening"
```

Gemma answers (about 75 tokens/s when fully on the GPU):

```powershell
$b = '{"model":"gemma-4-e4b-it-audio","messages":[{"role":"user","content":"Dis bonjour."}],"max_tokens":30}'
(Invoke-RestMethod http://localhost:8091/v1/chat/completions -Method Post -ContentType application/json -Body $b).timings.predicted_per_second
```

Voice Studio speaks:

```powershell
$key = "<OMNIVOICE_API_KEY>"
$b = '{"model":"omnivoice","input":"Bonjour, ceci est un test.","voice":"alloy","language":"fr"}'
Invoke-WebRequest http://127.0.0.1:3900/v1/audio/speech -Method Post -Headers @{Authorization="Bearer $key"} -ContentType application/json -Body $b -OutFile test.wav
```

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| A container exits with code 137 | Out of GPU or system memory. Free VRAM (see the budget above) and start it again |
| Gemma or the 26B suddenly much slower | GPU 0 is full and Windows moved memory to system RAM. Reduce a context size |
| Both GPUs fill up when `gemma-audio` starts | `CUDA_VISIBLE_DEVICES` is missing: llama.cpp splits over every GPU it sees |
| OmniVoice lands on the desktop GPU | Same cause: PyTorch defaults to `cuda:0` |
| `gemma-audio` always `unhealthy` | The healthcheck must target port 8091, not the image's default 8080 |
| `compose up` stops with `set OMNIVOICE_API_KEY in .env` | `deploy/voicestudio/.env` is missing or doesn't set `OMNIVOICE_API_KEY` |
| First spoken answer takes ~20 s | Normal: OmniVoice loads its model on the first request |
| Answers start 4–9 s late in relay mode | The 26B is thinking first: send `reasoning_effort: "none"` (`CONTINUE_REASONING_EFFORT`) |
| `searxng` won't start: `network litellm_default ... not found` | Start the LiteLLM stack first (it creates the network), or run `start-all.ps1 -WithLiteLLM` |
| `/v1/search/web-search` returns an error | Check `docker ps` for `searxng (healthy)`, and that `D:\Github\memory\mem0\litellm\config.yaml` has the `search_tools` entry; restart LiteLLM after editing it |
| Searches return nothing or few results | An engine is rate-limiting SearXNG: open http://127.0.0.1:8095 to see unresponsive engines; results come back after a while |
