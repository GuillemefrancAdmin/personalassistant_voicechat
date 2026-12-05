# app-updates Specification

## Purpose

Enables the publisher to distribute safe installers through private GitHub releases and lets configured clients receive updates without losing their local settings.

## Requirements

### Requirement: Release artifacts exclude local secrets
Release installers SHALL NOT contain the publisher's `.env`, private tokens, API keys, or other local secrets. Their initial configuration SHALL come only from a reviewed credential-free template. Publication SHALL NOT offer a mode that embeds the publisher's local configuration.

#### Scenario: Local environment contains credentials
- **WHEN** the publisher builds a release on a machine whose `.env` contains a GitHub token and API keys
- **THEN** neither the `.env` nor those values occur in the installer or other uploaded assets

#### Scenario: Legacy key-stripping option
- **WHEN** a release is requested with an old key-stripping or server-configuration option
- **THEN** it cannot cause local `.env` values or secrets to be included

### Requirement: Existing client configuration is preserved
Installing, updating or reinstalling SHALL leave an existing app `.env` and user settings intact. A fresh install without `.env` SHALL receive a credential-free starter configuration.

#### Scenario: Update an existing client
- **WHEN** an existing client installs a new version with a configured `.env`
- **THEN** the file remains unchanged and its settings and GitHub update token remain usable after restart

#### Scenario: Fresh installation
- **WHEN** the installer runs where there is no app `.env`
- **THEN** it installs a credential-free starter configuration for the user to configure locally

### Requirement: Private updates use client-local access
Each client SHALL use its own locally configured read-only token for the private repository; the installer SHALL NOT distribute that token. A client without a valid token SHALL report why it cannot check updates and SHALL NOT claim to be up to date.

#### Scenario: Client without a token
- **WHEN** a client has no configured GitHub update token
- **THEN** it reports that update checks are not configured and does not download an update

#### Scenario: Client with a token
- **WHEN** automatic checks are enabled and a configured client finds a newer published release
- **THEN** it downloads and verifies the installer and offers it for the user's approval

### Requirement: Release and client setup guidance
The release documentation SHALL explain version bumping, commit and push, the release command, client-specific token setup, client configuration preservation, and recovery when an old installer replaced settings. It SHALL state that update installation requires user approval.

#### Scenario: First remote setup
- **WHEN** an operator follows the documented first-install steps
- **THEN** they can configure server settings and a repository-scoped read-only token locally without placing either in the release

### Requirement: Check for updates from Tools
The left menu of the « Outils » window SHALL offer « Vérifier les mises à jour ». Activating it SHALL run the same manual check as « Vérifier maintenant » in Réglages, even when automatic checks are off. Outils SHALL show progress while checking and the outcome after the check.

#### Scenario: An update is ready
- **WHEN** the user checks from Outils and a newer release is downloaded and verified
- **THEN** Outils reports the ready version and the existing update banner offers installation without installing it automatically

#### Scenario: Already current
- **WHEN** the user checks from Outils and the running version is current
- **THEN** Outils reports « À jour »

#### Scenario: Missing token or failed check
- **WHEN** the user checks from Outils without an update token or the check fails
- **THEN** Outils shows the reason and does not report success

#### Scenario: Checking in progress
- **WHEN** a check is running
- **THEN** Outils shows that verification is in progress rather than presenting a previous outcome as the new result

### Requirement: Publish a version
`installer\publish-release.ps1` SHALL build the installer for the version in `Directory.Build.props` and create the GitHub Release `v<version>` with the installer and a `.sha256` file. It SHALL refuse to publish when the tag or release exists, the working tree has uncommitted changes, the current branch is not `main`, or `main` is not pushed.

#### Scenario: New version published
- **WHEN** the version is 0.1.46, the work is committed and pushed, and no `v0.1.46` release exists
- **THEN** the release `v0.1.46` holds `PersonalAssistantVoiceChat-Setup-0.1.46.exe` and its `.sha256`

#### Scenario: Version already published
- **WHEN** the script runs while `v0.1.46` already exists
- **THEN** it stops with that reason, and nothing is built or uploaded

#### Scenario: Unsafe or duplicate release
- **WHEN** the working tree is dirty, the current branch is not `main`, HEAD differs from `origin/main`, or the version tag or release exists
- **THEN** the command explains the problem and publishes nothing

### Requirement: Check for a new version
When « Vérifier les mises à jour » is on and `GITHUB_UPDATE_TOKEN` is set, the app SHALL ask GitHub for the latest release of `GITHUB_UPDATE_REPO` 1 minute after startup and then every `UPDATE_CHECK_HOURS` hours (default 6; 0 = never on its own). A release is newer when its tag's version is greater than the running version. A failed check SHALL be logged and retried at the next interval, and SHALL never interrupt the user.

#### Scenario: Newer release found
- **WHEN** version 0.1.45 runs and the latest release is `v0.1.46`
- **THEN** the app starts downloading the 0.1.46 installer in the background

#### Scenario: Already current
- **WHEN** version 0.1.46 runs and the latest release is `v0.1.46`
- **THEN** nothing is downloaded or shown

#### Scenario: GitHub unreachable or token refused
- **WHEN** an automatic check fails (no network, 401, 404)
- **THEN** the log names the reason, no interruption or update banner is shown for the failure, the status can be read in the window, and the next check runs at the next interval

### Requirement: Download and verify
The app SHALL download the release's installer into its own `updates` folder and check its SHA-256 against the release's `.sha256` file, or against GitHub's asset digest when there is no such file. An installer that does not match SHALL be deleted and never run.

#### Scenario: Corrupted download
- **WHEN** the downloaded installer's SHA-256 differs from the release's
- **THEN** the file is deleted, the log says so, and no update is offered

### Requirement: Offer the update
Once a verified installer is ready, the window SHALL show a banner « Version <x.y.z> prête » with « Mettre à jour » and « Plus tard ». « Plus tard » SHALL hide it until the next start or a newer version. Nothing SHALL be installed without « Mettre à jour » or the agent's `install_update`.

#### Scenario: Banner shown
- **WHEN** the 0.1.46 installer is downloaded and verified
- **THEN** the banner reads « Version 0.1.46 prête » with its two buttons, and nothing is installed yet

#### Scenario: Later
- **WHEN** the user presses « Plus tard »
- **THEN** the banner goes away until the app starts again or a newer version is found

### Requirement: Install the update
« Mettre à jour » SHALL wait until nothing is recorded, generated, spoken or replayed. It SHALL then save the preferences, start the installer silently and quit. The installer SHALL wait up to 30 s for the app to close, install, and start the new version, which says nothing at startup (as after « Redémarrer »). The existing client `.env` SHALL remain unchanged.

#### Scenario: Update while an answer is spoken
- **WHEN** the user presses « Mettre à jour » while an answer is being spoken
- **THEN** the update waits for the answer to end, then the app closes and 0.1.46 starts by itself

#### Scenario: Installer fails
- **WHEN** the installer cannot start
- **THEN** the app stays open, shows the error, and the banner stays

### Requirement: Updates option and settings
Réglages SHALL offer « Vérifier les mises à jour » (on by default, remembered, shared by the computer) and « Vérifier maintenant », with the running version, the last check and its outcome. The app SHALL read `GITHUB_UPDATE_REPO` (default this repo), `GITHUB_UPDATE_TOKEN` (a secret, never shown or logged) and `UPDATE_CHECK_HOURS`; without a token, checks are off and the option says why.

#### Scenario: No token
- **WHEN** `GITHUB_UPDATE_TOKEN` is empty
- **THEN** no check runs, and the option is disabled with « GITHUB_UPDATE_TOKEN manque dans .env »

#### Scenario: Check now
- **WHEN** the user presses « Vérifier maintenant »
- **THEN** a check runs at once and Réglages shows its outcome (« À jour », « Version 0.1.46 prête », or the error)
