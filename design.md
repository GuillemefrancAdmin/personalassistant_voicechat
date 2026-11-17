# Design Document – C#/.NET Rewrite

## Architectural Overview
```
Client (React) ──►  ASP.NET Core Web API (self‑hosted)
                                               │
                                         +-----+-----+   +-----------------+
                                         |           |   |                 |
                                  Audio      LiteLLM Proxy    Voice Studio
                                 Converter  (HTTP)          (REST API)
``` 

### Layers
- **Presentation** – `Controllers` expose the two endpoints.
- **Application** – Services orchestrate audio conversion, external calls, and streaming logic.
- **Infrastructure** – Clients for LiteLLM and Voice Studio; FFmpeg helper.
- **Configuration & DI** – `IOptions<T>` pattern with `appsettings.json` + environment overrides.

## Key Components
### 1. AudioConverter Service
- Uses **FFmpeg** (`Xabe.FFmpeg`) to transcode WebM → 16 kHz mono WAV.
- Exposes `Task<byte[]> ConvertWebmAsync(Stream webmStream)` returning a byte array of the WAV.

### 2. LiteLLMClient
- Wraps `HttpClient` with Polly policies (retry, circuit breaker).
- Method `Task<string> TranscribeAudioAsync(byte[] wavBytes)` streams back tokens via async enumerable.

### 3. VoiceStudioClient
- Similar wrapper for `/v1/audio/speech` endpoint.
- Handles rate‑limit responses (`429`) with exponential backoff.

## Streaming Strategy
- **Transcription** – `HttpResponseMessage.Content` is a streaming JSON; we forward chunks to the client using `PushStreamContent`.
- **Speech Synthesis** – Voice Studio streams raw PCM; we wrap it in a WAV header and stream via `FileCallbackResult`.

## Configuration (appsettings.json)
```json
{
  "LiteLLM": {
    "BaseUrl": "http://localhost:8000",
    "Model": "gemma-audio"
  },
  "VoiceStudio": {
    "BaseUrl": "https://api.voicestudio.com/v1",
    "ApiKey": "<secret>"
  },
  "FFmpegPath": "C:\\ffmpeg\\bin\\ffmpeg.exe"
}
```

## Deployment
- Build a **Dockerfile** using `mcr.microsoft.com/dotnet/aspnet:8.0` runtime.
- Include FFmpeg binary; copy to `/usr/bin/ffmpeg` or use Alpine variant with `ffmpeg` package.
- Expose port 80; health‑check on `/healthz` returning 200.

## Testing
- Unit tests for services using **xUnit** and **Moq**.
- Integration tests with a test server (`WebApplicationFactory`) to hit endpoints without real external calls – mock LiteLLM and Voice Studio via `HttpMessageHandler`.