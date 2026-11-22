# Proposal

## Why

An AI agent (Claude Code, for example) can only drive the desktop app through the Windows accessibility tree today: it sees what is on screen, clicks, and reads `app.log` afterwards. It cannot ask a question without someone speaking into the microphone, cannot follow an answer as it streams, and cannot reproduce a barge-in. Every voice test of the port (search confirmation, Découpage, interruption) therefore needs a person at the microphone, and bugs such as the doubled « D'accord, je lance la recherche. » are found only by reading the log after the fact. A local control point lets the agent run those scenarios itself and watch them in real time.

## What Changes

- **New opt-in control server in the desktop app**: a [Model Context Protocol](https://modelcontextprotocol.io) server (Streamable HTTP) started with the app when `CONTROL_MCP_ENABLED=1`. Off by default; with it off, the app behaves and starts exactly as today.
- **Local only, with a token**: it listens on `127.0.0.1` only (`CONTROL_MCP_PORT`, default 8765) and every request must carry `CONTROL_MCP_TOKEN` as a bearer token. Enabled without a token, the app shows a startup error naming the setting and does not start the server.
- **Tools** for an agent:
  - `get_state`: mode, options, voice, hands-free listening state (off / listening / speech detected), whether an answer is being generated or spoken, the pending search, the last error.
  - `set_options`: change the same options a user can change in the window (mode, reading aloud, relay, web search, conversation, speaker recognition, expressions, Découpage, voice, live preview, hands-free), and start or stop hands-free listening. Persisted like a click in the window.
  - `ask_text`: ask a question as text. It skips the transcription and runs the rest of the answer exactly as a spoken question (relay, web search and its confirmation, conversation, reading aloud, history entry), and can wait for the answer to finish.
  - `ask_audio`: send a 16 kHz-or-higher WAV either **as a recording** (processed like push-to-record) or **as the microphone** (fed in real time to the voice detection, so speech start, the pause, barge-in and dropped bursts behave exactly as with a person, including while the assistant speaks).
  - `stop`: the same as Arrêter / Escape.
  - `get_history`: the history entries with their question, answer, search lines, turn number, speaker and stats.
  - `get_events`: the live event stream (question ready, answer text, search proposed or started, speaker, completed with stats, voice started and stopped, hands-free state, speech started, confirmed, ended or dropped, errors), read with a sequence number and an optional wait, so an agent can follow an answer as it happens.
- **Visible in the window**: when enabled, the settings panel shows the control address and the app logs each tool call; questions asked through the control are marked in the history.
- **No change** to the voice path, the answers, the existing settings or the UI when the option is off.

## Capabilities

### New Capabilities
- `local-control`: the opt-in local control point of the desktop app: enabling and securing it, the state an agent can read, the options it can change, questions it can ask as text or audio, stopping, the history, and the live event stream.

### Modified Capabilities
<!-- None: openspec/specs/ is empty. The behaviour the tools trigger (answers, search
     confirmation, conversation, voice capture, barge-in) is specified by the unarchived
     port-to-dotnet-wpf, add-conversation-mode and add-speaker-recognition changes and
     stays unchanged; this change only adds a way to drive it. -->

## Impact

- **Code**: a new project `src/PersonalAssistant.VoiceChat.Control` (the MCP server, its tools, the event log and an `IAssistantController` interface), an adapter in the App over `MainViewModel`, a text-question path in `AnswerPipeline` (`AnswerRequest.QuestionText`), an audio-injection path next to `MicrophoneCapture`, settings in `AppSettings`, and new tests.
- **Dependencies**: the official MCP C# SDK (`ModelContextProtocol`, `ModelContextProtocol.AspNetCore`) and ASP.NET Core (Kestrel). A framework-dependent publish then needs the ASP.NET Core Runtime 10 next to the .NET Desktop Runtime; the installer, which publishes self-contained, needs nothing more.
- **Configuration**: `CONTROL_MCP_ENABLED`, `CONTROL_MCP_PORT`, `CONTROL_MCP_TOKEN` in `.env.example` and the README, plus how to register the server with an agent (for example `claude mcp add --transport http …`).
- **Security**: a process on the same PC that knows the token can make the app speak, listen and send questions to the models. Nothing is reachable from the network. Keys from `.env` are never returned.
- **Ordering**: builds on port-to-dotnet-wpf, add-conversation-mode and add-speaker-recognition (all implemented, not archived).
