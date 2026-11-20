# Design

## Context

See proposal.md - Why. What the control point plugs into today:

- `MainViewModel` (WPF, UI thread) owns everything an agent needs: the options (observable properties persisted through `QueueSave`), `Exchanges` (history cards and `ConversationSeparator`), `StopAllCommand`, `Listening` / `VadState`, the pending search, and `ProcessAudioAsync(frames, rate, stopTimestamp)`, the single path from a recording to the answer. Every UI change goes through `Post` to the dispatcher.
- `AnswerPipeline.RunAsync(AnswerRequest)` always starts from `AnswerRequest.Wav`: it transcribes it, then builds the answer requests. It yields `QuestionReady`, `TextDelta`, `SearchProposed`, `SearchStarted`, `SpeakerIdentified`, `Completed`.
- Microphone frames (1024 samples at the device rate) reach the voice detection through one handler, `OnMicFrame`, on the capture thread. `SpeechQueue.SpeakingChanged` tells when the voice plays.
- No ASP.NET Core in the solution yet; the app is published framework-dependent single-file, the installer self-contained.

## Goals / Non-Goals

**Goals:**
- One adapter between the control point and the view model, so the tools never touch WPF types and can be tested without a window.
- A text question and an injected recording reuse the existing answer path; no second implementation of relay, search or conversation.

**Non-Goals:**
- Remote access, several users, or authentication beyond one shared token.
- Driving enrolment ("Ajouter une voix"), renaming or deleting voice profiles, or editing `.env` through the control point.
- MCP resources, prompts or server-push notifications: tools only (see decision 5).

## Decisions

### 1. MCP over Streamable HTTP with the official C# SDK, hosted by Kestrel in the app
The app is a GUI started by the user, so an agent cannot spawn it as a stdio server. It runs a Streamable HTTP MCP endpoint at `/mcp`, built with `ModelContextProtocol` + `ModelContextProtocol.AspNetCore` on a Kestrel host bound to `127.0.0.1:<CONTROL_MCP_PORT>` only. The host starts after the window is shown and stops with the app; a failure to bind (port in use) is logged and shown in the settings panel, never fatal. An agent registers it with, for example, `claude mcp add --transport http personalassistant http://127.0.0.1:8765/mcp --header "Authorization: Bearer <token>"`.

*Alternatives:* a hand-written JSON-RPC server on `HttpListener` (no ASP.NET dependency, but we would maintain the protocol and its session handling ourselves); a separate stdio bridge process talking to the app over a named pipe (two processes to install and keep in step). The SDK keeps the protocol correct and current; the cost is the ASP.NET Core runtime (see Risks).

### 2. A separate Control project behind an `IAssistantController` interface
New project `src/PersonalAssistant.VoiceChat.Control` (net10.0, references Core and ASP.NET Core): the host, the token middleware, the tool classes, `ControlEventLog` and the `IAssistantController` interface (state, options, ask text, ask audio, stop, history). The App implements it in `AssistantControlAdapter`, which marshals each call to the dispatcher (`InvokeAsync`) and maps view-model state to plain records. Tool tests run in the existing test project against a fake controller, through the SDK's MCP client over a real loopback connection.

*Alternative:* tools directly in the App project. Rejected: they would need a WPF dispatcher in tests and would pull ASP.NET types into the view model.

### 3. Text questions skip the transcription inside the pipeline
`AnswerRequest` gains `QuestionText`. When it is set (Répondre mode), `RunAsync` uses it as the transcribed question: no transcription request, no speaker recognition, `AnswerFrom = "text"`, `QuestionReady` emitted at once; everything after (search reply classification with a pending search, search decision, relay, conversation window) is unchanged. In the view model, `ProcessAudioAsync` is split so its body runs from either frames or a question text, with the same cancellation of the older question, streaming card, speech queue, conversation turn and history entry. The entry gets a `Source = Control` flag shown as « via contrôle IA » next to the question label.

*Alternative:* synthesise the text with Voice Studio and send the audio. Rejected: slower, adds a dependency on the TTS for a text request, and tests the transcription instead of the answer.

### 4. Audio injection: as a recording, or into the detector in real time
- **As a recording**: the WAV is decoded to mono float frames at its own rate and handed to the same entry as a push-to-record stop (`ProcessAudioAsync` with the decoded frames), so resampling to 16 kHz and everything after are the existing code.
- **As the microphone**: an `AudioInjector` replays the decoded file through `OnMicFrame`, resampled to the microphone's rate and cut into 1024-sample frames, paced by a timer at real time, followed by 1.5 s of silence at the current noise floor so the pause can end. While it runs, frames from the real microphone are dropped in `OnMicFrame`. The detector, barge-in (`SpeechConfirmed`), the recording and the latency stamp therefore run unchanged.

Accepted formats: RIFF WAV PCM 16-bit or IEEE float 32-bit, mono or stereo, 16 kHz or more, at most 60 s; given as a file path on this PC or base64. A path is read by the app, so it is limited to existing files the user can read.

### 5. Events: a ring buffer read by a long-poll tool
`ControlEventLog` keeps the last 2,000 events (`seq`, time, type, payload) in memory. The adapter appends to it from the pipeline events it already consumes, `SpeechQueue.SpeakingChanged`, `VadState` changes, the VAD events in `OnMicFrame`, and `Error`. `get_events(after_seq, wait_ms ≤ 30000, max ≤ 500)` returns what is newer, waiting on a signal when there is nothing yet, plus `missed: true` when `after_seq` has been evicted. Text deltas are kept per event, not merged, so an agent can measure timing.

*Alternative:* MCP server notifications or resource subscriptions. Rejected for now: agent clients handle them unevenly, while a polling tool works with any MCP client.

### 6. Tool surface
| Tool | Arguments | Returns |
|---|---|---|
| `get_state` | — | the state of the `Read the state` requirement |
| `set_options` | any of `mode`, `speak`, `relay`, `web_search`, `conversation`, `recognize_speakers`, `expressive`, `chunking`, `voice`, `live`, `hands_free`, `listening` | the new state, or an error naming the first invalid option (nothing applied) |
| `ask_text` | `question`, `wait` (default false), `timeout_s` | `id`, and with `wait` the question, answer, searches, stats |
| `ask_audio` | `path` or `wav_base64`, `as` (`recording` / `microphone`), `wait` | as `ask_text`; for `microphone`, the id of the question if speech ended in one |
| `stop` | — | the new state |
| `get_history` | `limit` (default 20) | entries and separators, newest first |
| `get_events` | `after_seq`, `wait_ms`, `max` | events, `last_seq`, `missed` |
| `new_conversation` | — | the new state |

Options are validated all together before any is applied. A change that the window would refuse (mode while busy) returns the same refusal.

### 7. Settings
`CONTROL_MCP_ENABLED` (default off), `CONTROL_MCP_PORT` (default 8765, 1–65535), `CONTROL_MCP_TOKEN` (required when enabled, compared in constant time). Validated in `AppSettings` like the other settings, documented in `.env.example` and the README. The settings panel shows « Contrôle IA : http://127.0.0.1:8765/mcp » (never the token), or the reason it is not running.

## Risks / Trade-offs

- [ASP.NET Core adds a runtime requirement] → A framework-dependent publish needs the ASP.NET Core Runtime 10 next to the Desktop Runtime; the README says so, and the installer (self-contained) is unaffected. The Control project is loaded only when enabled, but the runtime must still be present for the app to start; this is the price of decision 1.
- [Any local process with the token can make the app talk and query the models] → Off by default, loopback only, token required, every call logged and visible in the history.
- [An injected recording and the real microphone at the same time] → The real microphone is ignored for the injection's duration; a person speaking then is not heard, which is written in the tool description.
- [A long-poll ties up a request] → `wait_ms` is capped at 30 s; Kestrel handles concurrent requests.
- [Text questions bypass transcription, so they don't test it] → `ask_audio` exists for that.

## Migration Plan

Nothing to migrate: with `CONTROL_MCP_ENABLED` unset nothing changes. To use it: set the three settings, restart the app, register the server with the agent. Rollback: unset `CONTROL_MCP_ENABLED`, or revert the change.
