# Convert Personal Assistant Voicechat to C#/.NET

## What & Why
The current project is a small Python + FastAPI backend with a React frontend that forwards audio recordings to a LiteLLM proxy, which in turn talks to a Gemma‑4 model capable of processing raw audio.  The goal is to rewrite the entire stack in C#/.NET while preserving all public behaviour:

* **Two HTTP endpoints** – `POST /transcribe` and `POST /speak`.
* **Audio conversion** from WebM (browser) to 16 kHz mono WAV.
* **Streaming responses** for both transcription and the spoken answer.
* **Configuration via environment variables** (`.env` → `appsettings.json`).
* **Optional voice‑synthesis** with Voice Studio or an equivalent service.

Why .NET?
-----------
• Strong ecosystem for building high‑performance, type‑safe web APIs (ASP.NET Core).
• Mature libraries for FFmpeg bindings (`Xabe.FFmpeg`), HTTP clients (`HttpClientFactory`).
• Excellent support for dependency injection and configuration.
• Cross‑platform runtime with Docker support – suitable for the target deployment environments.

The rewrite will maintain the public API contract so existing front‑end code can continue to use it without changes, while all server logic is moved into a single self‑contained .NET solution.

## Scope
- **Backend** – Replace FastAPI with ASP.NET Core Web API.
- **Audio handling** – Convert WebM → WAV using FFmpeg; use `Xabe.FFmpeg` or direct process invocation.
- **Model integration** – Call the LiteLLM endpoint via `HttpClient` and stream back responses.
- **Voice synthesis** – Wrap Voice Studio API calls in a service class.
- **Testing** – Add unit tests for controllers, services, and audio utilities.
- **Dockerfile** – Build a minimal runtime image (dotnet/aspnet).  Optionally include FFmpeg binaries.

The front‑end React code remains untouched; only the API contract is preserved.
