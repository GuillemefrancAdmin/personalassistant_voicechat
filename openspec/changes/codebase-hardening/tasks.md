# Tasks

## 1. Repository hygiene

- [x] 1.1 Add the local-only directories to `.gitignore`: `.venv/`, `.pytest_cache/`, `TestResults/`, `x/`, `profiles/`, `.openspec-ui/`. Verify: after `dotnet test` writes `TestResults`, `git status --porcelain` shows no entry for it.
- [x] 1.2 Stop tracking `.openspec-ui/audit.jsonl`, `.openspec-ui/runs/8e2c8f00-95d6-44a0-8e06-0d7d5bde645e.jsonl`, `.openspec-ui/workbench-runs.json` and `Model load/gpu-split-cache.json` (`git rm --cached`), keeping the files on disk. Verify: `git ls-files` no longer lists them, the files still exist, and `git status` shows them as ignored.
- [x] 1.3 Commit the pending `deploy/litellm/README.md` edit (`gemma-stt` removed from `MEM0_EXCLUDED_MODELS`) so the tree is clean. Verify: `git status --porcelain` is empty and `installer\publish-release.ps1` no longer refuses on a dirty tree.

## 2. Style configuration

- [x] 2.1 Add `.editorconfig` at the root encoding the style the 131 source files already use. Verify: `dotnet build` still succeeds with 0 warnings and `git status` shows no source file reformatted.

## 3. Dependency updates

- [x] 3.1 Bump `org.k2fsa.sherpa.onnx` 2.0.2 → 2.0.3 (Core) and `Microsoft.Playwright` 1.65.1 → 1.65.2 (Browser). Verify: `dotnet list package --outdated` no longer lists them, and `dotnet build` + `dotnet test` pass.
- [x] 3.2 Bump the test packages: `Microsoft.NET.Test.Sdk` 17.14.1 → 18.12.0, `xunit.runner.visualstudio` 3.1.4 → 4.0.1, `coverlet.collector` 6.0.4 → 10.1.1, `Microsoft.Extensions.TimeProvider.Testing` 10.0.0 → 11.0.1. Verify: the test count stays 1,455 Core + 18 App; if the runner stops discovering tests, revert that line alone.

## 4. CI gate

- [x] 4.1 Add `.github/workflows/ci.yml`: `windows-latest`, restore, `dotnet build PersonalAssistantVoiceChat.sln`, then the two test projects, on `push` to `main`, on `pull_request` and on `workflow_dispatch`. Verify: the YAML parses, and the steps cover the whole solution.
- [x] 4.2 Collect coverage for the Core tests with `--collect "XPlat Code Coverage" --results-directory TestResults` and print the total in the job summary. Verify: the Cobertura root gives 13,973 / 18,185 lines = 76.8 %; no threshold blocks the run.

## 5. Code quality

- [x] 5.1 Inspect the two `Thread.Sleep` calls in `src` (`Core\Speakers\SpeakerProfileStore.cs:123`, `App\Controls\Head3DView.cs:420`) and keep both. Verify: `Head3DView.cs:420` is the fallback of `FrameTimer.Wait`, the 30 Hz pacing of a dedicated render thread with no async context; `SpeakerProfileStore.cs:123` backs off a locked atomic replace while `_lock` is held, bounded at 900 ms, and converting it would make `Save`/`Add`/`Rename`/`Delete` async on the path the window and the MCP adapter share. `grep Thread\.Sleep` in `src` still returns only those two.
- [x] 5.2 Route the behaviour-bearing clock reads through the injected `TimeProvider`: `MainViewModel.Registration.cs:505,528` (`_time.GetLocalNow().DateTime`), `Core\Nudges\NudgeWriter.cs:87` (new optional `TimeProvider` ctor parameter), `Core\Speakers\SpeakerProfileStore.cs:161` (new optional `TimeProvider` ctor parameter), `Core\Commands\CommandTraining.cs:77` (`UtcNow`, matching `SpeakerProfile.Created`). `SpeakerPrompts.Apply` keeps an explicit `now` parameter and only names `TimeProvider.System` as the fallback. Verify: `SpeakerProfileStoreTests.An_injected_clock_stamps_the_created_date_of_a_new_profile` passes; the omitted provider still means the wall clock.
- [x] 5.3 Add `App\HttpClients.cs` — one factory with `Llm()`, `Voice()` and `Releases()` — and use it at `App.xaml.cs:55,56` and `MainViewModel.Updates.cs:37`, keeping `AllowAutoRedirect = false` on the GitHub client. Verify: `new HttpClient(` appears only inside the factory; `HttpClientsTests` (3 new App tests) shows the update client stopping at 302 after one request while the relay client follows to `/signed` after two.
- [x] 5.4 Fix the `SpeakingChanged` ordering race in `SpeechQueue.Refresh`: it decided `_speaking` under `_lock` but raised the event outside it, so two concurrent `Refresh()` calls could emit `[false, true]` instead of `[true, false]`. Verify: `SpeechQueueTests.Stats_and_speaking_state`, which failed about once per 9 full-suite runs at `-v q` before, passes 20 runs in a row.

## 6. Split MainViewModel and test the App commands

- [x] 6.1 Move the listening/VAD, answer-pipeline and speech-playback members out of `MainViewModel.cs` into `MainViewModel.Listening.cs`, `MainViewModel.Pipeline.cs` and `MainViewModel.Speech.cs`, following the existing `partial` convention. Verify: `dotnet build` succeeds, the test count is unchanged, and no member changed access level.
  - Cut on the existing `// ---- Section ----` banners, so every range starts and ends on a member boundary: `MainViewModel.Speech.cs` took the original lines 1663-1796 (`// ---- Replay ----` through the answer-audio members), `MainViewModel.Listening.cs` 2229-2623 (`// ---- Push-to-record ----` through `StopListening`), `MainViewModel.Pipeline.cs` 2624-3042 (`// ---- Transcription / answer ----` through the streaming-text dispatcher). `MainViewModel.cs` went 3,105 → 2,157 lines.
  - Each new file repeats the 27-line `using` block and the file-scoped `namespace PersonalAssistant.VoiceChat.App.ViewModels;`, carries one `/// <summary>` naming its concern, and declares `public partial class MainViewModel`; the primary file keeps `sealed` and its base list. No member moved to a different access level — the move is byte-identical.
  - Lossless invariant: every non-blank trimmed line of the original class body appears exactly once across the four files — 1,818 + 119 + 370 + 409 = 2,716 = the original 2,716, with `Compare-Object` reporting no difference.
  - Encoding kept as it was: `MainViewModel.cs` retains its UTF-8 BOM, the three new files are BOM-less like the other `MainViewModel.*.cs` partials, all CRLF.
  - `dotnet build` succeeds with 0 warnings; `dotnet test` is unchanged at 21 App + 1,456 Core passing.
- [x] 6.2 Add App tests for the update commands (`InstallUpdate`, `DismissUpdate`, `CheckUpdates`): refused without a ready version, banner hidden by « Plus tard » until restart. Verify: the new tests fail before the code path is wired and pass after.
  - Driven through a real `MainViewModel` instead of `FakeController`: that harness covers the MCP adapter's own code path and never runs the view model's command wiring, which is what this stage is about. The deviation from the task text is deliberate; `ControlCoverageTests` is untouched because no command or remembered setting was added.
  - The only production change is two optional constructor parameters, `updateSource` (`IReleaseSource`; GitHub's `GITHUB_UPDATE_REPO` when null) and `updatesFolder` (`UpdatesFolder` when null), handed to `InitUpdates`: 11 lines added, 6 removed across `MainViewModel.cs` and `MainViewModel.Updates.cs`. With both null the behaviour is what it was.
  - `tests/PersonalAssistant.VoiceChat.App.Tests/UpdateCommandTests.cs`, 6 tests: `InstallUpdate` refuses with nothing ready and refuses when the ready installer has disappeared; `CheckUpdates` reports the ready version after exactly one check and one download, and says checks are off without a token; `DismissUpdate` hides the banner until a newer version is ready; the banner stays while `UpdateInstalling` is set.
  - Isolation: `FakeReleases` implements `IReleaseSource`, publishing versions and writing the installer's 20 bytes itself, so nothing is downloaded; `appDirectory`, `conversationsRoot` and `updatesFolder` sit under a per-test `%TEMP%` folder, and `Assert.StartsWith(window.Updates, window.Releases.DownloadedTo)` pins the installer there. The `HttpClient` answers 503 from a local handler that counts requests to `api.github.com` only — the assistant's own warm-up probe of the local LLM passes through the same client, which is why the count is scoped to GitHub, and it reads 0.
  - Nothing else loads: `voiceDisplay: waveform` and `face: false` in the temporary `preferences.json` keep the 3D head's model out, an empty `.env` keeps the browser, the voice commands' model and the speaker model out, and the last test sets `UpdateInstalling` directly rather than calling `InstallUpdateAsync`, so no installer process starts.
  - Load-bearing check: replacing `folder ?? UpdatesFolder` with `UpdatesFolder` makes `InstallUpdate_refuses_when_the_ready_installer_is_no_longer_there` fail on the `StartsWith` assertion — and leaves a 20-byte fake installer in the real application-data folder, which is the side effect the seam prevents. Reverted, all 6 pass.
  - `dotnet build` 0 warnings; `dotnet test` 27 App + 1,456 Core passing (was 21 App).
- [x] 6.3 Add App tests for the notebook commands (`OpenNotebookCommand`) and the listening toggles (`ToggleListening`, hands-free on/off) against `FakeController`. Verify: `ControlCoverageTests` still passes and the new tests cover each command's observable state change.
  - Same deliberate deviation as 6.2: driven through a real `MainViewModel`, because `FakeController` covers the MCP adapter's code path and never runs the view model's command wiring. `ControlCoverageTests` is untouched and still passes — no command or remembered setting was added, only two test seams.
  - The harness is shared now: `tests/PersonalAssistant.VoiceChat.App.Tests/TestWindow.cs` (internal, `IDisposable`) holds the temporary folders, `FakeReleases`, the 503 handler, the fake Chrome finder and the notebook recorder, with `chromePath` and `microphoneUnavailable` as optional arguments. `UpdateCommandTests.cs` dropped its private `Window`, `FakeReleases` and `NeverUsedHandler` for it — 203 → 120 lines, its 6 tests unchanged and still passing.
  - The production change is two optional constructor parameters, `notebookOpener` (`NotebookOpener`; `ChromeLocator.Find` and `Process.Start` when null) and `microphoneStarter` (`Action<MicrophoneCapture>`; `microphones.Start()` when null), with the `_startCapture` field beside `_mic`: 12 lines added, 4 removed in `MainViewModel.cs`, and the two `_mic.Start()` calls of `MainViewModel.Listening.cs` (the record start and the listen start) now read `_startCapture(_mic)`. With both null the behaviour is what it was.
  - `tests/PersonalAssistant.VoiceChat.App.Tests/NotebookCommandTests.cs`, 8 tests: with Chrome found « 📓 Carnet » starts `C:\fake\chrome.exe` with the notebook's address as its only argument and `UseShellExecute` false; without Chrome it opens `https://notebooklm.google.com/notebook/chum` itself with `UseShellExecute` true; a line with no address and a null line start nothing; « Mains libres » turns `Listening` and `HandsFree` on with `IsListeningIdle` set and one microphone request, and the second press leaves `Listening` off with `HandsFree` still on; a microphone that cannot start leaves `Listening` off and `Error` at `MicrophoneCapture.DeniedMessage`; `HandsFree = false` stops the listening.
  - Isolation: `new NotebookOpener(() => ChromePath, info => NotebookStarts.Add(info))` records the `ProcessStartInfo` instead of starting a process, so no browser and no notebook process runs; `microphoneStarter` only counts (`MicrophoneStarts`) or, with `microphoneUnavailable: true`, throws `MicrophoneUnavailableException` the way a PC with no capture device does — WASAPI is never touched, `Microphone.SampleRate` still reads the unset 48 000 and `CommunicationsMode` stays off; `GithubCalls` stays 0.
  - `dotnet build` 0 warnings; `dotnet test` 35 App + 1,456 Core passing (was 27 App); `openspec validate codebase-hardening` valid.


## 7. End to end

- [ ] 7.1 Run `dotnet build` and `dotnet test` for the solution. Verify: all pass, 0 warnings.
- [ ] 7.2 Confirm the CI workflow on GitHub runs green for the branch, and that a pushed failing test turns it red. Verify: the Actions run shows both projects and a coverage total.

## Workflow follow-up

- Commit on `main` and push (never `.env`).
- Archive the change once 7.2 passes.
