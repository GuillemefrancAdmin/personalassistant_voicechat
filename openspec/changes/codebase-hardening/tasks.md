# Tasks

## 1. Repository hygiene

- [x] 1.1 Add the local-only directories to `.gitignore`: `.venv/`, `.pytest_cache/`, `TestResults/`, `x/`, `profiles/`, `.openspec-ui/`. Verify: after `dotnet test` writes `TestResults`, `git status --porcelain` shows no entry for it.
- [x] 1.2 Stop tracking `.openspec-ui/audit.jsonl`, `.openspec-ui/runs/8e2c8f00-95d6-44a0-8e06-0d7d5bde645e.jsonl`, `.openspec-ui/workbench-runs.json` and `Model load/gpu-split-cache.json` (`git rm --cached`), keeping the files on disk. Verify: `git ls-files` no longer lists them, the files still exist, and `git status` shows them as ignored.
- [x] 1.3 Commit the pending `deploy/litellm/README.md` edit (`gemma-stt` removed from `MEM0_EXCLUDED_MODELS`) so the tree is clean. Verify: `git status --porcelain` is empty and `installer\publish-release.ps1` no longer refuses on a dirty tree.

## 2. Style configuration

- [ ] 2.1 Add `.editorconfig` at the root encoding the style the 131 source files already use. Verify: `dotnet build` still succeeds with 0 warnings and `git status` shows no source file reformatted.

## 3. Dependency updates

- [x] 3.1 Bump `org.k2fsa.sherpa.onnx` 2.0.2 → 2.0.3 (Core) and `Microsoft.Playwright` 1.65.1 → 1.65.2 (Browser). Verify: `dotnet list package --outdated` no longer lists them, and `dotnet build` + `dotnet test` pass.
- [x] 3.2 Bump the test packages: `Microsoft.NET.Test.Sdk` 17.14.1 → 18.12.0, `xunit.runner.visualstudio` 3.1.4 → 4.0.1, `coverlet.collector` 6.0.4 → 10.1.1, `Microsoft.Extensions.TimeProvider.Testing` 10.0.0 → 11.0.1. Verify: the test count stays 1,455 Core + 18 App; if the runner stops discovering tests, revert that line alone.

## 4. CI gate

- [ ] 4.1 Add `.github/workflows/ci.yml`: `windows-latest`, `dotnet build PersonalAssistantVoiceChat.sln` then `dotnet test PersonalAssistantVoiceChat.sln`, on `push` and `pull_request`. Verify: a deliberately failing test makes the workflow report failure; the action's own run on the real suite is green.
- [ ] 4.2 Collect coverage for the Core tests with `--collect-coverage` and print the total in the job summary. Verify: the run prints a coverage percentage and no threshold blocks it.

## 5. Code quality

- [ ] 5.1 Replace `Thread.Sleep` in `Core\Speakers\SpeakerProfileStore.cs:120` and `App\Controls\Head3DView.cs:420` with `Task.Delay`, honouring cancellation. Verify: existing tests pass; the retry loop's cancellation is observed by a test.
- [ ] 5.2 Route the six behaviour-bearing clock reads through the injected `TimeProvider`: `MainViewModel.Registration.cs:505,528`, `Core\Nudges\NudgeWriter.cs:84`, `Core\Speakers\SpeakerPrompts.cs:65`, `Core\Speakers\SpeakerProfileStore.cs:158`, `Core\Commands\CommandTraining.cs:76`. Leave the log stamps, backup-file names and message ids on the wall clock. Verify: a `FakeTimeProvider` test shows the welcome and greeting phrases follow the injected date, and `grep DateTime.Now` in those six sites is empty.
- [ ] 5.3 Add one HTTP client factory and use it at `App.xaml.cs:55`, `App.xaml.cs:61` and `MainViewModel.Updates.cs:36`, keeping `AllowAutoRedirect = false` on the GitHub client. Verify: the existing redirect test still shows `Authorization` being dropped, and `new HttpClient(` appears only inside the factory.
- [x] 5.4 Fix the `SpeakingChanged` ordering race in `SpeechQueue.Refresh`: it decided `_speaking` under `_lock` but raised the event outside it, so two concurrent `Refresh()` calls could emit `[false, true]` instead of `[true, false]`. Verify: `SpeechQueueTests.Stats_and_speaking_state`, which failed about once per 9 full-suite runs at `-v q` before, passes 20 runs in a row.

## 6. Split MainViewModel and test the App commands

- [ ] 6.1 Move the listening/VAD, answer-pipeline and speech-playback members out of `MainViewModel.cs` into `MainViewModel.Listening.cs`, `MainViewModel.Pipeline.cs` and `MainViewModel.Speech.cs`, following the existing `partial` convention. Verify: `dotnet build` succeeds, the test count is unchanged, and no member changed access level.
- [ ] 6.2 Add App tests for the update commands (`InstallUpdate`, `DismissUpdate`, `CheckUpdates`) against the existing `FakeController` harness: refused without a ready version, banner hidden by « Plus tard » until restart. Verify: the new tests fail before the code path is wired and pass after.
- [ ] 6.3 Add App tests for the notebook commands (`OpenNotebookCommand`) and the listening toggles (`ToggleListening`, hands-free on/off) against `FakeController`. Verify: `ControlCoverageTests` still passes and the new tests cover each command's observable state change.

## 7. End to end

- [ ] 7.1 Run `dotnet build` and `dotnet test` for the solution. Verify: all pass, 0 warnings.
- [ ] 7.2 Confirm the CI workflow on GitHub runs green for the branch, and that a pushed failing test turns it red. Verify: the Actions run shows both projects and a coverage total.

## Workflow follow-up

- Commit on `main` and push (never `.env`).
- Archive the change once 7.2 passes.
