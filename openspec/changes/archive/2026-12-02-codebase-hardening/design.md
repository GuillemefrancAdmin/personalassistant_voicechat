# Design

## Context

The solution is four projects (`Core`, `App`, `Control`, `Browser`) plus two test projects. `Directory.Build.props`
already sets `Nullable=enable` and `TreatWarningsAsErrors=true`, so the build is strict and a clean build is a
meaningful signal. The App project targets `net10.0-windows` with `UseWPF` and `UseWindowsForms`, which decides the
runner. `MainViewModel` is a `partial` class already spread over 8 files; the 3,105-line main file is the remainder.

## Decisions

### D1 — Windows runner, solution-wide, no separate restore job
`tests\PersonalAssistant.VoiceChat.App.Tests.csproj` targets `net10.0-windows`; a Linux runner cannot build it. The
workflow therefore uses `windows-latest` and runs `dotnet build PersonalAssistantVoiceChat.sln` then
`dotnet test PersonalAssistantVoiceChat.sln`. Solution-wide commands mean adding a project needs no workflow edit.
`TreatWarningsAsErrors=true` makes the build step a real gate, not a formality.

### D2 — Coverage is reported, not enforced
`coverlet.collector` is already referenced by Core.Tests. Coverage is collected with
`--collect-coverage` and the total printed. No threshold: the App project is at 18 tests today, and a threshold set
now would either be meaningless or block every change. The number is the thing that moves, so it is shown.

### D3 — Split `MainViewModel.cs` by moving members, not by rewriting them
The class is `partial`, so moving a member to a new `MainViewModel.<Area>.cs` file changes no call site, no access
level and no behaviour. The split follows the same naming convention as the existing siblings
(`MainViewModel.Commands.cs`, `.Updates.cs`, `.Registration.cs` …). Each move is verified by `dotnet build` and the
unchanged test result, which is the whole safety argument: a partial-class move cannot change semantics.

### D4 — Only behaviour-bearing clock reads move to `TimeProvider`
`DateTime.Now` appears 12 times. Six of them are log stamps (`AppLog.cs:26,33`), backup-file names
(`PersonalSettings.cs:144`, `SpeakerProfileStore.cs:88`) and message-id entropy
(`MainViewModel.cs:2713`, `MainViewModel.Registration.cs:477`) — the wall clock is correct there and injecting a
provider would only add noise. The other six decide behaviour and become provider reads: the welcome phrase and the
startup greeting (`MainViewModel.Registration.cs:505,528`, both time-of-day sensitive), the nudge prompt date
(`NudgeWriter.cs:84`), the `About` fallback (`SpeakerPrompts.cs:65`), the created speaker profile
(`SpeakerProfileStore.cs:158`) and `CommandTraining.Trained` (`CommandTraining.cs:76`).

### D5 — One factory, three handlers
`App.xaml.cs:55` (relay/LLM), `App.xaml.cs:61` (voice) and `MainViewModel.Updates.cs:36` (GitHub) each build an
`HttpClient` over its own `SocketsHttpHandler`. The GitHub one must keep `AllowAutoRedirect = false`, because a
redirect off the GitHub API host would drop the `Authorization` header and leak the token's absence into a confusing
404. The factory keeps that per-client choice explicit and centralises only the defaults (connect timeout, user agent).
Pooling stays per-client on purpose: the three hosts are unrelated, and sharing one pool across them would buy nothing.

### D6 — `Thread.Sleep` stays where a dedicated thread is being held

The two `Thread.Sleep` calls in `src` were inspected rather than converted, and both are correct as written.

`Head3DView.cs:420` is the fallback of `FrameTimer.Wait`, the pacing of a render loop that runs on its own
background thread at 30 Hz. `Task.Delay` there would allocate a state machine and a timer 30 times a second on a
thread that has no async context, and would add jitter to a loop whose whole purpose is a precise wait. The fast
path is already a high-resolution waitable timer; the sleep only runs when that handle could not be created.

`SpeakerProfileStore.cs:123` backs off while retrying an atomic file replace that an antivirus or the search indexer
is holding. Converting it would make `Save` async, then `Add`, `Rename` and `Delete`, which are the same code path the
window and the MCP control adapter call — a wide refactor of the command surface for a wait that is bounded at 900 ms
and only occurs under that race. The sleep also happens while `_lock` is held, so an async version would not release
anything either.

What is left alone for the same reason: the bounded `.Wait(TimeSpan)` calls at `App.xaml.cs:221`,
`MainViewModel.cs:3102` and `ConversationStore.cs:174`, which run on synchronous exit paths where an async dispose
cannot be awaited.

### D7 — `.editorconfig` describes the existing style, it does not impose a new one
No `.editorconfig` exists. The new one encodes what the 131 source files already do (UTF-8, CRLF on Windows, four
spaces, final newline, `file-scoped` namespaces where used) so that adding it produces no diff. `EnforceCodeStyleInBuild`
is left off in the same change: turning it on is a separate decision that would surface name-style findings across
the whole code base and would drown this one.

## Risks

- **The split is the largest diff and the only one that touches shipped code without adding a feature.** Mitigation:
  move members in a few large verified steps, and check `dotnet test` counts before and after — the number must not
  change.
- **`xunit.runner.visualstudio` 3.1.4 → 4.0.1** is a major bump on a v2 xunit stack. Mitigation: bump it alone, run
  the full suite, and revert that one line if the runner stops discovering tests.
- **CI cannot run the live checks** the other three changes still need (a second PC, a microphone, Chrome). CI covers
  the automated half only; it does not make `auto-update-from-github` 5.3, `hands-free-by-default` 1.2 or
  `answer-from-notebooks` 6.3/6.4 pass.
- **Untracking `.openspec-ui` and `Model load\gpu-split-cache.json`** deletes them from a fresh clone. If either is
  actually needed at runtime, that is a mistake to catch here rather than after the merge.
