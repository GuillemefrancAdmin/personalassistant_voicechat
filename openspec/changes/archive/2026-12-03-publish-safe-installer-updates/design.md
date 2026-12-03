# Design

## Context

The current release script publishes the version already in `Directory.Build.props` after a clean-tree and pushed-HEAD check. The installer builder reads the root `.env`; `-StripKeys` removes only names ending in `_API_KEY`, not `GITHUB_UPDATE_TOKEN`. Inno Setup replaces the installed `.env` and renames the old file to `.env.previous`. The update checker already downloads and verifies releases and offers an installation, rather than installing without consent.

The active `auto-update-from-github` change has an unsynced `app-updates` delta. Its publish and install requirements are reconciled there to preserve the existing check, verification and explicit-install behavior while requiring the client's `.env` to remain unchanged. This change adds distinct requirements so either delta can be archived first.

## Goals / Non-Goals

**Goals:**
- Keep the existing single release command and its clean, pushed version workflow.
- Make publishing independent of local secrets and preserve each installed client's configuration.
- Keep clients' existing update commands and user confirmation behavior.

**Non-Goals:**
- Creating an update broker, public release repository or shared token.
- Changing the update check schedule, adding an unattended installation, or changing the window or control APIs.
- Publishing a real release as part of proposal work.

## Decisions

1. **A credential-free template is the only release configuration source.** Remove the release path's use of the local `.env`, including indirect forwarding of legacy flags. Package only a reviewed template with blank secrets and no local private configuration. Prevent stale files in output directories from entering the installer and inspect packaged content in tests using synthetic canary values. Filtering key names from the local file is rejected because unknown names and values can contain secrets.

2. **Preserve an installed `.env` byte-for-byte.** Install a starter file only if `.env` does not already exist, and remove the backup-and-replace behavior. Continue leaving `%APPDATA%` overrides untouched. Test fresh, update, and reinstall cases using an isolated install location. A merge of old and new templates is rejected because it can change or expose client settings.

3. **Per-client read-only GitHub token.** The private GitHub release API and existing checker remain unchanged; each client receives a separately provisioned, revocable token locally. Document the required repository access, local setup, error status, and restart. A broker adds infrastructure; embedding a shared token in releases exposes it.

4. **Existing explicit release flow.** The operator bumps the version, commits and pushes, then runs the existing release command. Harden its checks for an existing tag as well as release, distinguish a missing release from authentication/network failures, and report actionable failures without automatically committing or pushing unrelated work. Keep checksum generation and expected asset names compatible with existing clients.

5. **Compatibility and control.** The new installer preserves settings even when launched by an older installed app. Existing updater controls (`check_updates`, `install_update`, `auto_update`) and approval semantics are unchanged, so no new local-control route is required.

## Risks / Trade-offs

- [An older client lacks a valid token or updater] → Document a one-time authenticated manual download/install and local configuration; automatic delivery cannot bootstrap itself.
- [An older installer replaced configuration] → Explain how to inspect and restore `.env.previous` safely before configuring the token; never upload that file.
- [Fresh install is not immediately connected] → Document client-specific server and credential setup.
- [Private token exposure] → Use a distinct repository-scoped read-only token per client and document revocation and rotation.
- [Partial GitHub publication or network failure] → Stop with an explicit error and document how to inspect and recover a partial draft/release without overwriting an existing version.
- [Testing a release can affect users] → Run packaging and publication checks against isolated temporary directories and a fake GitHub interface; require an explicitly configured disposable repository for any live test, never a production release.

## Migration Plan

Implement and verify safe packaging and install preservation, then update the release guide. Before real publication, bump and push a new version; publish it once using the documented command. Configure any existing client without a token locally, and confirm the client checks, verifies and offers the new release. Rollback by publishing a newer corrected release; an older installer can replace `.env`, so back up local configuration before any manual downgrade.
