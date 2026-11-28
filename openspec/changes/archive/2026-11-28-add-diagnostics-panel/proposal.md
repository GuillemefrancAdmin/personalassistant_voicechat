# Proposal

## Why

When the app misbehaves on another machine, there is no way to tell which dependency is at fault: a stopped container, a
wrong host in `.env`, a model file the installer did not carry, an unreachable port. The only trace is `app.log`, and the
startup checks that already probe every service (`warm-up: … ok / failed`) are written to that log and never shown in the
window — so the user reads a raw log file by hand and pastes it into another AI chat hoping the answer is in there.

## What Changes

- A **Vérifications** action in the side bar runs every dependency check on demand, not only at startup: LiteLLM, the
  transcription model (Whisper and Gemma), the relay model, Voice Studio voices, web search, the speaker-recognition model
  file, the command model, the browser helper, and the settings themselves. Each check reports ok / failed with its reason
  and its duration, in French, in the window.
- The same results become an agent-visible state and event through the control point, so an AI agent can diagnose a remote
  machine without reading files over a shoulder.
- A **Journal** action opens the app log inside the window: error lines coloured red, newest first, with the file path shown.
- A **Copier** button on that view copies the whole log (or its tail, when it is large) to the clipboard, ready to paste into
  another AI chat.

## Capabilities

### New Capabilities

- `diagnostics`: what the app checks to decide it can run, how each result is worded and shown, and how the log file is
  displayed and shared.

### Modified Capabilities

- `app-configuration`: the startup model-loading requirement now keeps its results visible as the last check run, not only
  in the log.
- `local-control`: new agent route for running the checks and reading their results; the log view's copy button is listed as
  a clipboard exception.

## Impact

- `src/PersonalAssistant.VoiceChat.Core` — a diagnostics service that owns the check list, reusing the warm-up probes that
  already exist (`Models loaded at startup`) instead of writing new ones.
- `src/PersonalAssistant.VoiceChat.App` — side-bar view for checks and for the log, view-model commands, red line styling.
- `src/PersonalAssistant.VoiceChat.Control` — a tool to run the checks and read results, `get_state` fields, an event when a
  check fails; `ControlCoverage.cs` mapping (plus the clipboard exemption for the copy button).
- Tests: Core.Tests for the check list and wording, App.Tests for coverage; no new dependency. The log stays a plain text
  file — no rotation change, no new format.
