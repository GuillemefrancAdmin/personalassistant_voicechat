# Tasks

## 1. Diagnostics service in Core

- [x] 1.1 Rename `ModelWarmUp` to a diagnostics service in Core, keeping the step shape and adding a stable id per check (`whisper`, `gemma-text`, `gemma-audio`, `relay`, `voice`, `speaker-model`, `command-model`, `web-search`, `settings`, `control-port`) and a `Skipped` result naming the setting; verify the existing warm-up tests still pass and a skipped step is covered
- [x] 1.2 Add the local checks: each model file path from settings (`SPEAKER_MODEL`, the Vosk command model), `AppSettings.Errors`, and the control port when enabled; verify Core.Tests cover a missing file naming its path and an unset URL naming its setting
- [x] 1.3 Add the summary (counts of ok / failed / not applicable, plus whether transcription and answer work) and the French label map; verify Core.Tests assert the summary says the app can transcribe and answer when only a voice failed
- [x] 1.4 Point startup at the renamed service with unchanged behaviour, and keep the last run's steps in memory; verify the app log still shows `warm-up:` lines as before and a test reads back the stored run

## 2. Log reading and redaction in Core

- [x] 2.1 Add a log reader that returns the last N lines newest first from `AppLog.LogPath` with `FileShare.ReadWrite`, an unreadable file giving no lines; verify Core.Tests against a temp file, including a request for more lines than exist
- [x] 2.2 Add the failure-line helper (one documented pattern list: `failed (`, `send failed`, `Whisper:`, `Voice Studio`, `HTTP 4`, `modèle introuvable`, `Exception`, `erreur`) and verify it against copied real log lines, both matching and innocent lines
- [x] 2.3 Add key redaction driven from the secret setting names (`*_API_KEY`, `CONTROL_MCP_TOKEN`), applied to shown and copied text; verify a test that a log line carrying a key value never shows or copies it

## 3. Vérifications view in the window

- [x] 3.1 Add a `diagnostics` side bar view (`SideViews`, its icon and title « Vérifications ») with the check lines (French label, ok / échoué / non configuré, duration, reason) coloured red on failure and the summary line; verify by running the app and clicking it while every service is up
- [x] 3.2 Add the `[RelayCommand]` that starts a run without blocking a question in progress, showing « en cours » until it ends; verify the app stays usable during a run and a second click does not start a second run
- [x] 3.3 Make startup's result show in the view with its date when no manual run was made; verify by opening the view right after starting the app with one service stopped

## 4. Journal view in the window

- [x] 4.1 Add the log view: path in the header, newest lines first (default 500), failed lines red, a line counting the older lines hidden; verify by opening it after producing an error and seeing that line in red
- [x] 4.2 Add the `[RelayCommand]` « Copier » that puts the log on the clipboard as plain text, capped at the newest 200 ko with a first line saying so, redacted; verify by pasting what was copied after a large-log run and checking no key appears
- [x] 4.3 Add a « Rafraîchir » path so a long-running problem can be re-read without reopening the view; verify the newest lines appear after a new request

## 5. Control point

- [x] 5.1 Add `run_checks` and `get_log` to `ControlTools`, backed by `IAssistantController` and implemented in `AssistantControlAdapter` on the same code path as the window buttons (`only_errors`, a clamped `lines`); verify an agent call returns the same wording as the view
- [x] 5.2 Add `diagnostics` and `journal` to the control `SideViews` list (the log view's id is `journal`, matching its French title, so one name works in the window, in `get_state` and in `set_options`); an App test compares that list with the window's view ids, and a Core test calls both views through the control point
- [x] 5.3 Report `checksRunning`, `checksAt`, `checksFailed`, `checksFailedNames` in `get_state`, and publish an event for each failed check; verify `get_events` after a failing run carries it
- [x] 5.4 Map `RunChecksCommand` and the log commands in `ControlCoverage.cs`, with the « Copier » button as `Exempt("copies to the clipboard; get_log gives the same text")`; verify `ControlCoverageTests` passes and names nothing

## 6. Tests against the fake controller and docs

- [x] 6.1 Add Core.Tests against `FakeController` for `run_checks` (wording, join when a run is in progress) and `get_log` (tail, only errors, redaction); verify they pass with the rest of the suite
- [x] 6.2 Document both views in README.md (what each check needs, how to share the log safely) and note the log path; verify the documented steps match the app as run
- [x] 6.3 Add the spec deltas to the OpenSpec change and run `openspec validate --all`; verify every requirement has a scenario

## 7. Integration check

- [x] 7.1 Run the full suite (`dotnet test -c Release`) with the app closed, and a live pass through the control MCP: `set_options side_view diagnostics`, `run_checks` with one container stopped, `get_log only_errors`; verify the failing check is named in the reply, in `get_state` and in the window
- [ ] 7.2 Install the built setup file on a second machine and run « Vérifications » there; verify it reports the missing model file case that motivated this change, with the path
  - Not done at archive (2026-11-28): needs a second machine; left open on purpose.

## Workflow follow-up

- Archive the change with the OpenSpec archive workflow once the live check passes; commit on `main` and push to origin.
