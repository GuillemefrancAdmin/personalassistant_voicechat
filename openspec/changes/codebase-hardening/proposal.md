# Proposal

## Why

The app has 1,455 Core tests and 18 App tests, and nothing runs them before a version is published: `.github/workflows`
holds only `copilot-setup-steps.yml`, which installs the OpenSpec CLI and builds nothing. A release is cut by
`installer\publish-release.ps1` and installed on several PCs, so a regression that the test suite already catches can still
ship. The App project is the least covered part of the code base: `MainViewModel.cs` is 3,105 lines and its only tests
check the control-coverage map, the head turn and single-instance. Six NuGet packages are behind, and the working tree
carries local-only artefacts (`.venv`, `TestResults`, `.openspec-ui` logs) that are not declared in `.gitignore`.

## What Changes

- A CI workflow builds the solution and runs both test projects on every push and pull request, on a Windows runner
  (the App tests target `net10.0-windows`). A failing test blocks the merge.
- Coverage is collected with the `coverlet.collector` already referenced by Core.Tests, and reported in CI.
- The App command surface gets real behaviour tests, not only the coverage map: the update, notebook and listening
  commands, driven through the existing `FakeController` pattern.
- `MainViewModel.cs` is split along the `partial` convention already used by its 8 sibling files, so the new App tests
  have a reviewable unit to target. No behaviour change.
- NuGet updates: `org.k2fsa.sherpa.onnx`, `Microsoft.Playwright`, `Microsoft.NET.Test.Sdk`,
  `xunit.runner.visualstudio`, `coverlet.collector`, `Microsoft.Extensions.TimeProvider.Testing`.
- An `.editorconfig` at the root, matching the style the 131 source files already use.
- Code quality: the clock reads that change behaviour (the startup greeting and the welcome phrase, the speaker-profile
  timestamps, the nudge prompt date) go through the injected `TimeProvider` instead of `DateTime.Now`. Log stamps,
  backup-file names and message ids keep the wall clock on purpose — they are not behaviour. The two `Thread.Sleep`
  calls are inspected and kept: both park a dedicated thread that is being paced or is retrying a locked file (D6).
- One shared HTTP client factory for the three `HttpClient` instances, keeping the GitHub client's
  `AllowAutoRedirect = false`.
- `.gitignore` declares the local-only directories, and the machine-generated `.openspec-ui` logs and
  `Model load\gpu-split-cache.json` stop being tracked.

## Capabilities

### New Capabilities

- `build-verification`: the build and the test suites run automatically, and a failure blocks the change.

### Modified Capabilities

None: no user-visible behaviour, option, window action or remembered setting changes. Every item is build, test,
configuration or an internal refactor, so `ControlCoverage.cs` and `ControlTools.cs` are untouched and
`ControlCoverageTests` stays green by construction.

## Impact

- `.github/workflows/ci.yml`, `.editorconfig`, `.gitignore`.
- `Directory.Build.props` (style enforcement), the four `PackageReference` blocks.
- `src\PersonalAssistant.VoiceChat.App\ViewModels\MainViewModel*.cs` (split, no behaviour change).
- `src\PersonalAssistant.VoiceChat.App\App.xaml.cs`, `MainViewModel.Updates.cs` (HTTP factory).
- `src\PersonalAssistant.VoiceChat.Core\Speakers\SpeakerProfileStore.cs`, `Nudges\NudgeWriter.cs`,
  `Speakers\SpeakerPrompts.cs`, `Commands\CommandTraining.cs` (clock and sleep).
- `tests\PersonalAssistant.VoiceChat.App.Tests\` (new command tests).
- No new MCP tool, no new option, no new `get_state` field.
