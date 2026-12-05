# Tasks

## 1. Publishing

- [x] 1.1 Write `installer\publish-release.ps1` (D6): version from `Directory.Build.props`, refuses on a dirty tree, an unpushed `main` or an existing `v<ver>` release; runs `build-installer.ps1` (parameters passed through), writes `<installer>.sha256`, and creates the release with `gh release create`. Verify: running it with an existing tag or a dirty tree stops with the reason and creates nothing.
- [x] 1.2 Document publishing in README (Installer section) and the script header. Verify: README names the script, the `.sha256` asset and the token.

## 2. Release client and settings (Core)

- [x] 2.1 Add `GITHUB_UPDATE_REPO` (default `GuillemefrancAdmin/personalassistant_voicechat`), `GITHUB_UPDATE_TOKEN` (secret) and `UPDATE_CHECK_HOURS` (6, 0 = off) to `AppSettings`, `SettingsCatalog` (`SettingKind.Secret` for the token), `SettingsHelp` and `.env.example`, and `UserPreferences.AutoUpdate` (default on). Verify: `ConfigurationTests` reject `UPDATE_CHECK_HOURS=souvent` by name, the token never appears in `get_server_settings` values, and the preferences round trip keeps `AutoUpdate`.
- [x] 2.2 Add `ReleaseVersion` (tag and `AppVersion` parsing, comparison) and `GitHubReleaseClient` (D1: latest release, asset list, download to a file through `.partial`, outcomes for 401/404/network/timeout) and `Sha256File` (D3). Verify: tests with a fake handler cover a newer, equal and older release, an unparsable tag, a redirect that drops `Authorization`, a 401, a hash match from `.sha256` and from `digest`, and a mismatch deleting the file.

## 3. Installing (installer and App)

- [x] 3.1 In `PersonalAssistantVoiceChat.iss`, add the `/UPDATE` mode (D5): wait up to 30 s for the app's mutex, and relaunch with `--restart` after a silent update. Check on the real installer whether Setup's `AppMutex` check comes before `InitializeSetup`, and pick the hand-over from design's Risks if it does. Verify: with the app running, starting the installer with `/VERYSILENT /SUPPRESSMSGBOXES /UPDATE` and then quitting the app installs and relaunches it.
- [x] 3.2 Add the App's `UpdateService` (D4): first check 1 minute after start, then every `UPDATE_CHECK_HOURS`, only with the option on and a token set; download, verify, keep `Ready`, clean older installers; log every outcome without showing failures. Verify: Core tests of the scheduling and state with a fake client and `FakeTimeProvider` (no check without token or option, retry at the next interval after a failure, reuse of a verified download).
- [x] 3.3 Add the banner « Version x.y.z prête » with « Mettre à jour » / « Plus tard », and Réglages' « Vérifier les mises à jour » with « Vérifier maintenant », the version, last check and outcome (`InstallUpdate`, `DismissUpdate`, `CheckUpdates` as `[RelayCommand]`s). `InstallUpdate` waits for a quiet moment (also no registration, enrolment or onboarding), saves the preferences, starts the installer with `/UPDATE` and quits; on failure it shows the error and keeps the banner. Verify: the banner appears with a fake ready update in a debug run, and « Plus tard » hides it until restart.

## 4. Control

- [x] 4.1 Add `check_updates`, `install_update` (`confirm: true`, refused with « aucune mise à jour prête » when none), the `auto_update` option (`ControlTools.OptionNames`), the `get_state` fields `auto_update`, `update_ready`, `update_last_check`, `update_status`, and the events `update_available` and `update_installing`, through `IAssistantController` and `AssistantControlAdapter` on the window's code path. Map them in `ControlCoverage` (`DismissUpdateCommand` exempt: it only hides the banner). Verify: `ControlCoverageTests` pass, and `ControlTests` against `FakeController` cover both tools, the refusal and the option.

## 5. End to end

- [x] 5.1 Run `dotnet build` and `dotnet test`. Verify: all pass.
- [x] 5.2 After you add `GITHUB_UPDATE_TOKEN` to `.env`: bump the version, commit, push, run `publish-release.ps1`, and install that version on this PC. Then bump again and publish once more. Through the control MCP: `check_updates` finds it, `update_available` arrives, `get_state` reports `update_ready`, and `install_update` with `confirm: true` installs it and the new version answers `get_state` with its version.
- [x] 5.3 You check on the remote PC that, after the manual install of the first version with updates, the next published version appears as the banner and installs with « Mettre à jour ».

## Workflow follow-up

- Commit on `main` and push (never `.env`).
- Archive the change once 5.3 passes.
