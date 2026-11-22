# Design

## Context

- The control point is split in two:
  - `PersonalAssistant.VoiceChat.Control` (net10.0) holds the MCP tools (`ControlTools`), the contracts (`IAssistantController`, the state and option records) and the event log. It is tested in Core.Tests against a `FakeController`.
  - The App implements `IAssistantController` in `AssistantControlAdapter`. It runs every call on the UI thread through the view model, so refusals and persistence match the window.
- Several window actions are tied to their dialogs and can't be reused as they are:
  - `DeleteConversationAsync` and `DeleteSpeaker` show a `MessageBox`.
  - `ChooseFaceModel` opens a file dialog.
  - `OpenConversation` and `ToggleReplay` take view-model items and return silently on refusal.
  - Enrolment is a multi-step UI flow driven by the record button.
- The head turn lives only inside `Head3DView` (`_targetYaw`/`_targetPitch`, volatile, read by the render thread), so the view model can't see or set it.
- There is no App test project. Core.Tests is net10.0 and cannot reference the WPF App.

## Goals / Non-Goals

**Goals:**
- Each new tool reuses the code path the window uses. Only the dialog is replaced, by an explicit argument (`confirm`, a path).
- One place states, for every window command and remembered preference, how an agent reaches it. A test keeps that list complete.

**Non-Goals:**
- Changing the control point's transport, its token or its loopback rule.
- Controlling things that are not app actions: divider widths, window size and position, clipboard, focus. These are listed as exemptions.
- A UI-driven enrolment through the control point (step-by-step with the record button). `enroll_speaker` takes the three recordings at once instead.

## Decisions

### 1. Split each dialog-bound action into a core method plus the window wrapper
- `MainViewModel` gets internal methods that return a result or throw `ControlException`-style refusals. The window's handlers call them after their dialog. Each method checks the same conditions it does today.
  - `TryOpenConversation(id)`
  - `DeleteConversationCoreAsync(id)`
  - `PlayEntry(number)` / `PlayAll()` / `StopReplay()`
  - `RenameSpeakerCore(id, name)` / `DeleteSpeakerCore(id)`
  - `EnrollAsync(name, wavs)`
  - `LoadFaceModelCoreAsync(path | head)`, which returns the load error instead of falling back silently
- Refusals are reported through a small `ActionRefused` result: the window shows it in `Error`, and the adapter throws a `ControlException`.
- *Alternative:* the adapter calls the window commands and reads `Error` afterwards. This was rejected: it's racy, can't tell success from silence, and would still open dialogs.

### 2. Confirmation as an argument
- Destructive tools take `confirm: true`. Without it they are refused, with no dialog.
- *Alternative:* show the window's dialog to the person at the PC. This was rejected because the agent may be running unattended, and a modal box would block the UI thread for the control call.

### 3. Face model and layout go into `set_options`
- They are remembered preferences, just like the existing options, so they belong in the same call with the same check-everything-first rule.
- `face_model` accepts `female`, `male` or an absolute path. A path is loaded before anything else is applied. If the load fails, the whole call is refused and the previous model stays.
- Layout options: `side_view`, `side_bar` and `history_pane`.

### 4. Head turn moves into the view model
- `MainViewModel` gets `HeadYaw`/`HeadPitch` target properties and a `ResetHead` command.
- `Head3DView` gets `TurnYaw`/`TurnPitch` dependency properties, bound two-way to them. Mouse and keys write the DPs; the render thread keeps reading a volatile copy updated in the DP change callback.
- Pitch is clamped to `ModelTurn.MaxPitchDegrees` in the view model, so the reported state matches what is shown.
- The turn is not remembered: it isn't a preference.
- *Alternative:* the adapter reaches into the view through a service. This was rejected because state would then live in a control and couldn't be read from `get_state`.

### 5. Push-to-record: `record` tool with `action`
- `start` calls the same `StartRecording` as Enregistrer.
- `stop` calls `StopRecording` (send).
- `cancel` sets `_cancelRecording` and stops, as Escape does for a recording.
- With `wait=true`, `stop` returns the question outcome. It ties a `ControlQuestion` to the recording, as `ask_audio` does.

### 6. Enrolment from WAVs
- `enroll_speaker(name, recordings[3])`. Each recording has a path or base64 and goes through the same decode and size limits as `ask_audio`.
- The recordings are resampled to 16 kHz mono and checked with `SpeakerAudio.Prepare(...).SpeechMs ≥ EnrollmentMinSpeechMs`, then passed to `_speakers.Enroll`.
- Refused while a UI enrolment is in progress.

### 7. Coverage map and test
- `App/Control/ControlCoverage.cs` holds two dictionaries:
  - Each command property name of the view-model types (`MainViewModel`, `ExchangeViewModel`, `ConversationItemViewModel`, `SpeakerProfileViewModel`) maps to `Tool("open_conversation")`, `Option("history_pane")` or `Exempt("reason")`.
  - Each `UserPreferences` property maps the same way.
- New `tests/PersonalAssistant.VoiceChat.App.Tests` (net10.0-windows, xUnit, references App and Control). It checks by reflection that:
  - every `IRelayCommand` property on those types is in the map;
  - every `UserPreferences` property is in the map;
  - every tool named exists as a `[McpServerTool]` name on `ControlTools`;
  - every option named is in `ControlTools.OptionNames`.
- The failure message names the missing command or setting and says to add a tool or an exemption.
- *Alternative:* attributes on each command. This was rejected because source-generated commands can't carry attributes easily, and one table is easier to review.

### 8. The rule in project instructions
- `openspec/config.yaml`: a `context` line stating the rule, and `rules.tasks` and `rules.specs` entries. The OpenSpec instructions then remind every new change to add its control tool, scenario and coverage entry.
- New `AGENTS.md` at the root (read by Claude Code, Codex and Copilot agents) gets the same rule and points to `ControlCoverage.cs`. The same rule goes in a short section of `.github/copilot-instructions.md`, outside the auto-generated block.

## Risks / Trade-offs

- [Reflection test misses actions that are not commands, such as a click handler in code-behind] → Code-behind handlers for app actions are not used today (the window binds commands). AGENTS.md states that new actions are commands.
- [Agents can now delete user data] → Delete needs `confirm: true`, every call is logged, and the control point stays opt-in, local and token-protected.
- [Recording with the real microphone through an agent picks up the room] → This is the same as pressing Enregistrer. The microphone indicator and the record button show the recording in the window.
- [Two-way head-turn binding fires on every drag pixel] → It's a property change on the UI thread with no save. That's negligible beside the render.
- [A new test project adds build time] → It's small, and it only references assemblies that are already built.
