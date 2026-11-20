# Tasks

## 1. Settings and project

- [x] 1.1 Add `CONTROL_MCP_ENABLED` (default off), `CONTROL_MCP_PORT` (default 8765, whole number 1–65535) and `CONTROL_MCP_TOKEN` (required when enabled) to `AppSettings`, and document them in `.env.example`. Verify with tests: the defaults, `CONTROL_MCP_PORT=abc` and `70000` reported by name, enabled with an empty token reported as `CONTROL_MCP_TOKEN`, and `.env.example` still passing `Validate()`.
- [x] 1.2 Create `src/PersonalAssistant.VoiceChat.Control` (net10.0, references Core, `Microsoft.AspNetCore.App` framework reference, `ModelContextProtocol` and `ModelContextProtocol.AspNetCore`), add it to the solution and reference it from the App and the test project. Verify that `dotnet build -c Release` succeeds with warnings as errors, and that `dotnet publish` of the App still produces a working exe when the setting is off.

## 2. Control server (Control project)

- [x] 2.1 Add `IAssistantController` and its plain records (state, options, question result, history entry), and the Kestrel host bound to `127.0.0.1:<port>` with the MCP endpoint at `/mcp` and a bearer-token middleware (constant-time comparison, 401 otherwise). Verify with tests over a real loopback connection: a request without a token and with a wrong one get 401 and reach no tool, the right token lists the tools, and the host does not listen on a non-loopback address.
- [x] 2.2 Add `ControlEventLog` (2,000 events, increasing `seq`, `Read(afterSeq, waitMs, max)` with a wait signal and `missed`). Verify with unit tests: order and numbering, a wait released by a new event, a wait that times out empty, `waitMs` capped at 30 s, eviction reported as `missed`, and concurrent writers.
- [x] 2.3 Add the tools of design decision 6 (`get_state`, `set_options`, `ask_text`, `ask_audio`, `stop`, `get_history`, `get_events`, `new_conversation`) over `IAssistantController`, with argument validation (all options validated before any is applied, unknown option or value named in the error). Verify with tests through the SDK's MCP client against a fake controller: each tool's arguments and result, an invalid option leaving the fake untouched, and no API key or token in any result.

## 3. Text questions (Core pipeline)

- [x] 3.1 Add `AnswerRequest.QuestionText`: when set in Répondre mode, `RunAsync` emits `QuestionReady` at once and skips the transcription and speaker recognition, with `AnswerFrom = "text"`. Verify with fake-handler tests: no transcription request is sent, the direct answer, relay, search decision, a pending search answered « oui » and the conversation window build the same requests as for a transcribed question, and every existing pipeline test passes unchanged.

## 4. App integration

- [ ] 4.1 Split `MainViewModel.ProcessAudioAsync` so its body runs from recorded frames or from a question text (same cancellation of the older question, streaming card, speech queue, conversation turn and history entry), and add the `Source` flag shown as « via contrôle IA » on history cards. Verify that all tests pass and, by running the app, that a push-to-record question still works as before.
- [x] 4.2 Add `AudioInjector` (WAV decode of 16-bit PCM or 32-bit float, mono or stereo, ≥ 16 kHz, ≤ 60 s, resampled to the microphone rate, 1024-sample frames paced in real time, then 1.5 s of silence) and the `microphone` path through `OnMicFrame`, with real microphone frames dropped meanwhile; and the `recording` path through the push-to-record entry. Verify with unit tests on the decoder and framing (rates, channels, a too-long or malformed file rejected), and that the frames fed to a `VoiceActivityDetector` from a test clip start and end speech like the same clip fed directly.
- [x] 4.3 Implement `AssistantControlAdapter : IAssistantController` in the App (calls marshalled to the dispatcher, options applied through the same properties as the window so they persist, the same refusals as the window, events appended from the pipeline, `SpeakingChanged`, `VadState`, VAD events and `Error`), start the host after the window is shown when enabled, stop it on exit, log each call to `app.log`, and show the address or the reason it is not running in the settings panel. Verify by running the app with the setting on and off: off opens no port (`Get-NetTCPConnection -LocalPort 8765` is empty); on, the panel shows the address and a port already in use shows the reason without stopping the app.
- [x] 4.4 Document the control point in `README.md`: what it is for, the three settings, the security notes (loopback only, token, what a local process with the token can do), the tools, the `claude mcp add --transport http …` registration, and the ASP.NET Core Runtime 10 requirement for framework-dependent publishes. Verify that the documented registration command connects and lists the tools.

## 5. End-to-end checks on the real stack

- [x] 5.1 From Claude Code connected to the running app: `get_state`, `set_options` (turn relay off and on, change the voice, then restart the app and find them kept), `ask_text` « Combien de pattes a une araignée ? » with `wait` (answer read aloud, entry marked « via contrôle IA »), the web search flow by text (the Saguenay weather question, then « oui », then « non »), `stop` during an answer, and `get_events` following an answer as it streams. Record what was run and the results in this change folder as `checks.md`.
- [x] 5.2 With hands-free listening on and the assistant reading an answer: `ask_audio` as the microphone with a recorded spoken question (the voice stops after confirmation and the question is sent) and with a 0.2 s knock (the answer keeps playing, the burst is dropped); and `ask_audio` as a recording in Transcrire mode. Record the results and the events seen in `checks.md`.

## Workflow follow-up

- Archive after port-to-dotnet-wpf, add-conversation-mode and add-speaker-recognition.
- The doubled « D'accord, je lance la recherche. » seen on 2026-11-20 is a good first bug to reproduce with `ask_text` once 5.1 works.
