# Design

## Context

The probes already exist. `ModelWarmUp` (`src/PersonalAssistant.VoiceChat.Core/Llm/ModelWarmUp.cs`) runs the relay model,
Gemma with text and audio, Whisper, the speaker model, web search and each voice, returns a `WarmUpStep(Name, Ok, ElapsedMs,
Error)` per step, never throws, and `MainViewModel` (`:1086`) writes those to the log and drops them. Nothing local is
checked: the model files and the settings themselves are not part of it, which is why an installer that forgot a model file
only shows up as one failed log line.

The log is a plain text file written by `AppLog` (`src/PersonalAssistant.VoiceChat.App/AppLog.cs`) at
`%LOCALAPPDATA%\PersonalAssistantVoiceChat\app.log`, lines formatted `HH:mm:ss.fff message`, deleted when it passes 1 MB, no
levels — failures are only conventions inside the text (`failed (`, `send failed`, `Whisper: HTTP`).

The control point has no route for either: `ControlTools` exposes state, options, questions, history, events; `SideViews` is
`[conversations, settings, voices, server]`; and clipboard buttons are already an accepted exemption
(`ExchangeViewModel.CopyCommand` in `ControlCoverage.cs`).

## Goals / Non-Goals

**Goals:**
- One place that owns "what the app needs", used by startup, the window and the agent, so the three never disagree.
- Results readable by someone who is not debugging this app: French wording naming what to do next.
- A log view that makes failures obvious and lets the whole file travel to another AI chat.

**Non-Goals:**
- No repair actions: the panel does not restart containers, download models or edit `.env`. It reports.
- No new log format, no rotation change, no structured logging library.
- No history of past check runs beyond the last one.

## Decisions

**Promote `ModelWarmUp` into a diagnostics service instead of writing a second set of probes.**
`ModelWarmUp` becomes `Diagnostics.RunAsync(...)` in Core, keeping its step shape (`CheckStep(Name, Ok, ElapsedMs, Error,
SkipReason)`) and adding the local checks: each model file from settings (`SPEAKER_MODEL`, the Vosk command model), the
`.env` parse errors already collected by `AppSettings.Errors`, and the control-point port when enabled. Startup calls it
exactly as today; the « Vérifications » button calls the same method on demand. *Alternative:* a separate health-check class —
rejected, two lists would drift, and warm-up is precisely the set of dependencies.

**Checks are named by stable ids, worded in French at the view.**
`whisper`, `gemma-text`, `gemma-audio`, `relay`, `voice`, `speaker-model`, `command-model`, `web-search`, `settings`,
`control-port`. The id keeps the agent reply machine-readable; a French label map gives the window « Transcription Whisper »,
« Reconnaissance des voix »… A check whose setting is empty returns `Skipped` with the setting name, so `WEB_SEARCH_TOOL`
unset reads as « non configuré » instead of an error.

**Not-applicable is not failure, and one failure does not stop the rest.**
Each check runs inside its own try/catch as today; a LiteLLM host that is down makes its four dependents fail separately
rather than short-circuiting — no shared circuit breaker, because the point is to show every symptom.

**Summary answers "can I use it".**
The summary line counts ok / failed / not applicable and adds one sentence derived from two specific ids: transcription
(`whisper` or `gemma-audio`) and answer (`gemma-text`). Voice failures alone therefore say « l'application peut transcrire et
répondre », which is the distinction that matters when only TTS is down.

**The log view reads the file itself; it does not buffer lines in memory.**
`AppLog` stays append-only. The view opens the file, takes the last N lines (default 500) by seeking from the end, and shows
them newest first with the path in the header. *Alternative:* an in-memory ring of log lines — rejected: it would show only
the current run, while the whole point is to see what happened before, including across restarts.

**Failure colouring by pattern, not by a new log level.**
A line is red when it matches the app's own failure conventions: `failed (`, `send failed`, `Whisper:`, `Voice Studio`,
`erreur`, `Exception`, `HTTP 4`, `modèle introuvable`, and lines after `---- start` that contain `error`. This is a documented
list in one helper, tested against real log samples. *Alternative:* add levels to the log format — rejected for this change:
it would rewrite every call site and break the log's readability for a grep-based workflow that already works.

**Copy redacts keys.**
`AppSettings` knows which names are secrets (`LITELLM_API_KEY`, `WHISPER_API_KEY`, `VOICE_STUDIO_API_KEY`,
`CONTROL_MCP_TOKEN`, any `_API_KEY`). The copy path replaces the value of any such setting, and any literal key string it can
match, with `…`. Both the shown lines and the clipboard text go through the same redaction, so the window never shows a key
either. This is the one security requirement of the change: the log is meant to leave the machine.

**Control route: one tool, plus state fields.**
`run_checks` (starts or joins a run; returns steps and summary) and `get_log` (`lines`, `only_errors`) on `IAssistantController`;
`get_state` gains `checksRunning`, `checksAt`, `checksFailed`, `checksFailedNames`. The window's « Vérifications » button goes
through the same adapter path as the tool, so coverage is satisfied without a duplicate. The log view's « Copier » is an
`Exempt("copies to the clipboard; get_log gives the same text")`, matching how `ExchangeViewModel.CopyCommand` is handled. A
new side bar view id `diagnostics` joins `SideViews`, so `set_options side_view` reaches it too.

## Risks / Trade-offs

- A check that talks to a stopped service can hang → every check keeps the client's own timeout, and the run has an overall
  cancellation; the view shows « en cours » and lets the agent join the same run instead of starting another.
- Voice checks synthesise audio for every allowed voice, which is slow and noisy → on demand, only the selected voice is
  synthesised; the full list stays a startup behaviour.
- Red-by-pattern can miss a future wording or mark an innocent line → the pattern list lives in one tested helper, and the log
  view shows every line regardless of colour, so nothing is hidden by a wrong match.
- Copying a big log into a chat exceeds what the other side can read → cap at the newest 200 ko with a first line saying so;
  the user can also ask the agent for `only_errors`.
- Reading the log while the app writes it → open with `FileShare.ReadWrite`, and treat an unreadable file as "no lines yet"
  rather than an error.
