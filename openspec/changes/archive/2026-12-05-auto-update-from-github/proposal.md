# Proposal

> Publishing and installer configuration were subsequently revised by `publish-safe-installer-updates`: releases do not carry the publisher's `.env`, and updates preserve the client's `.env`. The reconciled `app-updates` specs describe the current behavior.

## Why

Every new version means building the installer, copying it to each PC and running it by hand. That already happened
three times today (0.1.43 to 0.1.45), and the remote PC fell behind. The app should find new versions on its own and
install them with one click.

## What Changes

- A new script, `installer\publish-release.ps1`, builds the installer for the version in `Directory.Build.props` and
  publishes it as a GitHub Release `v<version>` of the private repo, with its SHA-256. It refuses when that tag
  exists or the work is not committed and pushed. The installer is the full one, `.env` keys included, as chosen: the
  keys sit in the private repo's release.
- The installed app checks GitHub for the latest release at startup and every `UPDATE_CHECK_HOURS` (6), with a
  read-only token, `GITHUB_UPDATE_TOKEN`, shipped in `.env`. When the release is newer than the running version, it
  downloads the installer in the background and verifies its SHA-256.
- Once it is ready, the window shows a banner, « Version 0.1.46 prête — Mettre à jour », with « Plus tard ».
  « Mettre à jour » waits for a quiet moment (nothing recorded, generated or spoken), runs the installer silently, and
  the new version starts by itself. Nothing is installed without that click.
- A remembered option, « Vérifier les mises à jour » (on by default), and a « Vérifier maintenant » button in Réglages.
- Agents get `check_updates` and `install_update` (`confirm: true`), the `auto_update` option, the update state in
  `get_state`, and `update_available` / `update_installing` events.
- The installer gets a silent update mode: it waits for the closing app to release its single-instance name, and
  starts the new version when the update asks it to.

## Capabilities

### New Capabilities

- `app-updates`: publishing a version to GitHub, and the installed app finding, downloading, verifying and (on
  request) installing it.

### Modified Capabilities

- `local-control`: new requirements for `check_updates`, `install_update`, the `auto_update` option and the update
  state and events.

## Impact

- Core: a GitHub release client (latest release, asset download, SHA-256 check) and the version comparison.
- App: the update service (timer, download folder, launching the installer and quitting), the banner and Réglages
  option, `AssistantControlAdapter`, `ControlCoverage`.
- Control: the two tools, the option, the state fields and the events.
- Installer: `publish-release.ps1`, and in `PersonalAssistantVoiceChat.iss` the wait for the app to close and the
  relaunch after a silent update.
- Settings: `GITHUB_UPDATE_REPO`, `GITHUB_UPDATE_TOKEN` (secret), `UPDATE_CHECK_HOURS`, in `.env.example`, the
  settings catalog and the README.
- Needs from you, once: a fine-grained GitHub token for this repo with Contents: read-only, put in `.env` as
  `GITHUB_UPDATE_TOKEN`, and `gh` signed in on the PC that publishes. PCs installed before this change need one manual
  install of the first version that has it.
