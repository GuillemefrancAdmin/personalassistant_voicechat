# Design

> Historical design: `publish-safe-installer-updates` supersedes the decisions below about embedding the publisher's `.env` and replacing client settings. Its design and the reconciled `app-updates` specs describe the current behavior.

## Context

See proposal.md for the motivation. What exists today:

- `installer\build-installer.ps1` publishes the app self-contained and builds an Inno Setup installer. The installer
  carries the developer's `.env` (keys included, server host set to this PC's Tailscale address), installs per user in
  `%LOCALAPPDATA%\Programs\PersonalAssistantVoiceChat`, and keeps the old `.env` as `.env.previous`.
- Since 0.1.44, the installer asks before upgrading, except in a silent install.
- The app holds a single-instance mutex (`AppMutex=PersonalAssistantVoiceChat`). Setup refuses to install while that
  is held.
- `App.Restart` relaunches with `--restart`, which skips the startup greeting.
- `MainViewModel.AppVersion` comes from the assembly's informational version, `0.1.45+<commit>`.
- The repo `GuillemefrancAdmin/personalassistant_voicechat` is private and has no releases yet. `gh` is signed in on
  this PC.

## Goals / Non-Goals

**Goals:**
- One command publishes a version, and each copy offers it within hours. One click installs it.
- An update never interrupts an answer, and never runs a file that failed its checksum.

**Non-Goals:**
- Installing without a click (the user chose « ask, then install »).
- Delta updates or rollbacks. The previous installer can still be installed by hand: it asks before going back.
- Release channels (beta or stable), or building in GitHub Actions.
- Keeping each PC's own `.env` on update. The release carries the full installer by choice, so an update replaces
  `.env` the same way a manual install does (the old one is kept as `.env.previous`).

## Decisions

**D1. GitHub Releases API with a fine-grained token.**
- `GET https://api.github.com/repos/{GITHUB_UPDATE_REPO}/releases/latest`, with `Authorization: Bearer <token>`,
  `Accept: application/vnd.github+json` and a generic `User-Agent`.
- Assets download from `GET /repos/{repo}/releases/assets/{id}` with `Accept: application/octet-stream`. GitHub answers
  with a redirect to signed storage, and `HttpClient` drops the `Authorization` header when the redirect changes host,
  so the token is not sent there.
- The token is fine-grained: this repo only, Contents read-only. A leaked token can read the code and the releases,
  and cannot write.
- *Alternative:* a public releases repo with no token. Rejected by the user.

**D2. Versions compared on `x.y.z`.** The tag is `v<x.y.z>`. The running version is `AppVersion` without its `+commit`
suffix. Both are parsed with `Version`, and a tag that doesn't parse is ignored and logged. Drafts and pre-releases
are skipped, since `releases/latest` never returns them.

**D3. Download and verify before offering anything.**
- The installer goes to `%LOCALAPPDATA%\PersonalAssistantVoiceChat\updates\` as `<name>.partial`, renamed when complete.
- Its SHA-256 is checked against the `.sha256` asset (the first hex token), else GitHub's `digest` field
  (`sha256:<hex>`). A mismatch or a missing hash deletes the file and offers nothing.
- An installer already downloaded and verified for the same version is reused.
- Older installers in the folder are deleted once a newer one is ready.

**D4. An `UpdateService` in the App, logic in Core.**
- Core holds the parts that can be tested: `GitHubReleaseClient` (latest release, asset download to a stream, errors
  as outcomes, never throwing except on cancellation), `ReleaseVersion` (parse and compare), and `Sha256File`.
- The App's `UpdateService` holds the timer (first check 1 minute after start, then every `UPDATE_CHECK_HOURS`), the
  folder and the state (`LastCheck`, `LastOutcome`, `Ready`).
- `MainViewModel` exposes the banner properties and `[RelayCommand]`s: `InstallUpdate`, `DismissUpdate` and
  `CheckUpdates`.

**D5. Installing: the app hands over to the installer, and the installer relaunches.**
- The app waits until it is quiet: not recording, generating, speaking or replaying. It polls every 500 ms, with no
  time limit, since the user asked.
- It then saves the preferences and starts
  `Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /UPDATE`, then quits through the normal Quit path, releasing the
  mutex.
- In the `.iss`, when `/UPDATE` is given:
  - `InitializeSetup` waits up to 30 s for the mutex `PersonalAssistantVoiceChat` to be free (`CheckForMutexes`),
    before Setup's own `AppMutex` check matters.
  - A `[Run]` entry, with `Check: IsUpdate` and `Flags: nowait runasoriginaluser`, starts the app with `--restart` (no
    greeting).
  - The existing `skipifsilent` entry still covers manual silent installs.
- If the installer fails to start (a `Win32Exception`), the app stays open with the error.
- *Alternative:* a separate updater exe. Rejected: Inno already replaces files, keeps `.env.previous` and knows the
  install folder.

**D6. Publishing script.** `installer\publish-release.ps1`:
1. Read `<Version>` from `Directory.Build.props`.
2. Check the working tree is clean, `HEAD` equals `origin/main`, and `gh release view v<ver>` fails (no such release).
3. Run `build-installer.ps1` with its usual parameters passed through.
4. Write `<installer>.sha256` (`<hex>  <file name>`).
5. Run `gh release create v<ver> <exe> <sha256> --title "<ver>" --notes <commit subjects since the previous tag> --target main`.

It does not bump the version. Bumping stays a commit, so the release matches a commit.

**D7. Control and coverage.**
- `check_updates` returns the outcome and the state. `install_update` takes `confirm`.
- The `auto_update` option is on `UserPreferences.AutoUpdate`. `get_state` reports `auto_update`, `update_ready`,
  `update_last_check` and `update_status`.
- The events are `update_available` (version) and `update_installing` (version).
- In `ControlCoverage`, `CheckUpdatesCommand` maps to `check_updates`, `InstallUpdateCommand` to `install_update`, and
  `DismissUpdateCommand` is exempt: it only hides the banner on screen, and an agent simply doesn't call
  `install_update`.

## Risks / Trade-offs

- [The keys travel in the release asset] → The user's choice. The repo is private. Mitigations: release assets are only
  readable with access to the repo; the update token is read-only. Anyone with read access to the repo can read the
  keys. That is the same circle as the code today.
- [Setup's `AppMutex` check runs before `InitializeSetup`, and refuses while the old app is still closing] → Task 3.1
  checks the order on the real installer. If it runs first, start Setup with Inno's `/NOCLOSEAPPLICATIONS` and
  `/SP-`, and drop the race by making the app start Setup through `cmd /c timeout 3 & Setup.exe …`, or wait in a
  `PrepareToInstall` hook. Only the hand-over mechanics change; the specified behavior stays the same.
- [A PC that doesn't have the token never updates] → `.env` comes from the developer's `.env`. Once the token is
  there, every installer carries it. The installs made before this change need one manual install.
- [GitHub API rate limit] → An authenticated token gets 5,000 requests an hour. One check every 6 hours is far below.
- [An update during a voice registration or onboarding] → « Quiet » also waits while a registration, an enrolment or
  an onboarding is open.

## Migration Plan

1. You create the fine-grained token and add `GITHUB_UPDATE_TOKEN` to `.env`.
2. Bump the version, commit, push, and run `publish-release.ps1`.
3. Install that version by hand once on each PC.
4. From then on, publishing is enough.

To roll back, publish a higher version built from the older commit (Setup has no downgrade path in silent mode), or
install an older installer by hand.

## Open Questions

- Whether Setup's `AppMutex` check comes before `InitializeSetup` (see Risks). This changes only the hand-over
  mechanics in task 3.1, not the behavior.
