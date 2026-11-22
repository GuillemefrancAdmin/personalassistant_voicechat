# Agent instructions

## Every feature has its control command

The app has a local control point (MCP, `src/PersonalAssistant.VoiceChat.Control`) that lets an AI agent drive it. Every
action a user can take in the window, and every setting remembered between runs, must also be reachable through it:

- Add the window action as a view-model command (`[RelayCommand]`), not a code-behind click handler.
- Give it an MCP tool in `ControlTools.cs`, or an option of `set_options` (add it to `ControlTools.OptionNames`), backed
  by `IAssistantController` and implemented in `App/Control/AssistantControlAdapter.cs` on the same code path as the
  window. Replace dialogs with arguments (`confirm: true`, a file path).
- Map it in `App/Control/ControlCoverage.cs`. Only exempt what an agent has no use for (clipboard, divider widths), and
  give the reason.
- Report what changed in `get_state`, add events for what an agent needs to follow, and add Core.Tests against
  `FakeController`.
- In OpenSpec changes, add the `local-control` requirement or scenario and the tasks for the tool.

`tests/PersonalAssistant.VoiceChat.App.Tests/ControlCoverageTests.cs` fails when a command or a remembered setting has
no route, naming it.

## Workflow

- Plans go through OpenSpec (`openspec/`): propose, apply, archive.
- When a change is done, commit on `main` and push to origin. Never commit `.env`.
