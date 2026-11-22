# Proposal

## Why

The local control point (MCP) lets an agent drive the app, but it covers only part of the window: an agent cannot open or delete a saved conversation, replay audio, manage recognised voices, choose the face model, turn the head, change the layout, reload the voices or press Enregistrer with the real microphone. Each new feature so far has been added to the window first and to the control point only sometimes, so the gap keeps growing and agents cannot test or use what is new.

## What Changes

- New control tools:
  - `open_conversation` and `delete_conversation` (with an explicit `confirm`, since the window asks first).
  - `replay`: play one entry's saved audio or all of it (« Tout lire »), or stop the replay.
  - `list_speakers`, `rename_speaker`, `delete_speaker` (with `confirm`), and `enroll_speaker` (a first name and three WAV recordings).
  - `record`: start, stop and send, or cancel a push-to-record recording with the real microphone, like Enregistrer.
  - `turn_head`: turn the 3D head to a yaw and pitch, or reset it.
  - `refresh_voices`: reload the voice list from Voice Studio.
- New `set_options` options:
  - `face_model`: `"female"`, `"male"` or the path of a `.vrm` / `.glb` file.
  - `side_view` (`conversations`, `settings`, `voices`, `server`), `side_bar` and `history_pane`.
- `get_state` also reports the face model, the layout, the head turn, whether a replay or an enrolment is in progress, and the number of recognised voices.
- New events: `replay_started`, `replay_stopped`, `conversation_opened`, `conversation_deleted`, `speakers_changed`.
- **BREAKING (spec)**: the rule "Selecting, deleting or replaying conversations SHALL NOT be offered to an agent" is removed. Agents can now do all three.
- **Rule for new development**: every action a user can take in the window must have a control tool or option, or be listed as an exemption with its reason. The rule is enforced in three places:
  - A coverage requirement in the `local-control` spec.
  - A new App test project with a coverage test. It fails when a view-model command or a remembered preference has neither a tool nor an exemption.
  - Project instructions: `openspec/config.yaml` context and rules, a new `AGENTS.md`, and `.github/copilot-instructions.md`. These make every new proposal include its control tool, spec scenario and test.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `local-control`:
  - New requirements: conversation selection and deletion, replay, recognised-voice management, push-to-record, head turn, voice reload, and a control-coverage rule.
  - Changed requirements: "Change the options" (face model and layout options), "Read the state" (new fields), "Live events" (new events), and "List conversations" (the prohibition removed).

## Impact

- `src/PersonalAssistant.VoiceChat.Control`:
  - `ControlTools.cs`: new tools and options.
  - `Contracts.cs`: new controller members, state fields and records.
- `src/PersonalAssistant.VoiceChat.App`:
  - `Control/AssistantControlAdapter.cs`: implements the new members.
  - `MainViewModel`: exposes the open, delete, replay, speaker, enrolment and recording actions without dialogs, and holds the head-turn target.
  - `Controls/Head3DView.cs`: reads the head-turn target from the view model.
  - New `Control/ControlCoverage.cs`: maps each command and preference to its tool, option or exemption.
- New test project `tests/PersonalAssistant.VoiceChat.App.Tests` (net10.0-windows), added to the solution.
- `tests/PersonalAssistant.VoiceChat.Core.Tests/ControlTests.cs`: tests for the new tools against the fake controller.
- Docs and rules: `README.md` (control section), `openspec/config.yaml`, new `AGENTS.md`, and `.github/copilot-instructions.md`.
- No new dependencies. No change to the settings or to the control point's opt-in, loopback and token rules.
