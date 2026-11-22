# Tasks

## 1. Coverage map, test project and project rule

- [x] 1.1 Create `tests/PersonalAssistant.VoiceChat.App.Tests` (net10.0-windows, xUnit, references App and Control), add it to `PersonalAssistantVoiceChat.sln`, and verify `dotnet test` discovers it.
- [x] 1.2 Add `App/Control/ControlCoverage.cs`. It maps every command of `MainViewModel`, `ExchangeViewModel`, `ConversationItemViewModel` and `SpeakerProfileViewModel`, and every `UserPreferences` property, to a tool, a `set_options` option or an exemption with its reason.
  - Exemptions: Copy, divider widths and window size.
  - Not-yet-built tools are entered with their planned names.
  - Verify the file compiles.
- [x] 1.3 Write the coverage test. It checks by reflection that:
  - every command and preference is mapped;
  - every mapped tool exists as an `[McpServerTool]` name;
  - every mapped option is in `ControlTools.OptionNames`.
  - Verify it fails, naming the missing tools. It must pass by the end of group 6.
- [x] 1.4 Write the rule in `openspec/config.yaml` (a `context` line plus `rules.specs` and `rules.tasks`), a new root `AGENTS.md`, and a section in `.github/copilot-instructions.md` outside the generated block. Verify `openspec instructions tasks --change complete-control-tools --json` shows the new rule.

## 2. Conversations

- [x] 2.1 Split `OpenConversation` and `DeleteConversationAsync` in `MainViewModel` into core methods that take an id and return a refusal. The window's dialog stays in the wrapper. Report `conversation_opened` and `conversation_deleted` events. Verify by clicking a conversation and deleting one in the running app.
- [x] 2.2 Add `OpenConversationAsync` and `DeleteConversationAsync` to `IAssistantController`, and add the `open_conversation` and `delete_conversation(confirm)` tools. Implement them in the adapter.
  - Add Core.Tests (FakeController) for: unknown id, missing confirm, and the busy refusal passed through.
  - Verify the tests pass.
- [x] 2.3 Verify live through the control MCP: open an earlier conversation, try a delete without confirm (refused), and delete with confirm (gone from the list and from disk).

## 3. Replay and voices list

- [x] 3.1 Add core `PlayEntry(number)`, `PlayAll()` and `StopReplay()` with refusals (busy, no audio, unknown entry). Report `replay_started` and `replay_stopped`. Add the `replay(entry | all | stop)` tool with Core.Tests. Verify live that entry and all replays play and stop.
- [x] 3.2 Add the `refresh_voices` tool, calling `LoadVoicesAsync` and returning the state. Verify live that the state lists the voices.

## 4. Recognised voices

- [x] 4.1 Split rename and delete into core methods (id-based, refusal result) and report `speakers_changed`. Add the `list_speakers`, `rename_speaker` and `delete_speaker(confirm)` tools with Core.Tests (unknown id, name taken, missing confirm). Verify live that a rename shows in Voix reconnues.
- [x] 4.2 Add `EnrollAsync(name, wavs)` and the `enroll_speaker` tool. It takes three recordings (path or base64), decodes them like `ask_audio`, checks speech length, and is refused during a UI enrolment.
  - Add Core.Tests for argument checks.
  - Verify live: enrol from three WAVs, then ask a question with one of them via `ask_audio`. The entry must show « Question de <name> ».

## 5. Recording, face and layout

- [x] 5.1 Add the `record(action=start|stop|cancel, wait)` tool on the same start/stop paths as Enregistrer and Escape, with refusals (hands-free on, already recording, nothing recording). Add Core.Tests for argument parsing. Verify live that start then cancel adds nothing, and start then stop sends.
- [x] 5.2 Add `LoadFaceModelCoreAsync`, which returns the load error. Add the `face_model` option to `set_options` (female, male or a path), loaded before the other options apply. Verify live that the male head shows and stays chosen after a restart, and that a bad path is refused with the window's reason.
- [x] 5.3 Add the `side_view`, `side_bar` and `history_pane` options. Verify live that the side bar view changes and the history pane hides, and that both are remembered.
- [x] 5.4 Move the head turn into the view model:
  - Add `HeadYaw`/`HeadPitch` and `ResetHead` to the view model.
  - Bind them two-way to new `TurnYaw`/`TurnPitch` DPs on `Head3DView`; the render thread keeps reading a volatile copy.
  - Add the `turn_head(yaw, pitch | reset)` tool.
  - Verify live that the head turns to 45°, pitch 60 is clamped to 35, a mouse drag is reported in `get_state`, and the frame cost is unchanged.

## 6. State, events and docs

- [x] 6.1 Extend `ControlState`: face model, side view, side bar, history pane, head yaw and pitch, replaying (entry or all), enrolling, and the speaker count. Update `get_state`'s description and the Core.Tests state round trip. Verify `get_state` live.
- [x] 6.2 List the new events in `get_events`'s description. Verify a user click on a conversation produces `conversation_opened`.
- [x] 6.3 Update the README control section: a table row for each new tool and option, and the coverage rule. Verify the README tables match `ControlTools`.
- [x] 6.4 Run the full test suite, including the App coverage test (now passing), and `openspec validate --all --strict`. Verify both are green.

## Workflow follow-up

- Archive the change after review.
- Commit on `main` and push to origin.
