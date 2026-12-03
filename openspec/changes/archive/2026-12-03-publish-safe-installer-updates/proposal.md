# Proposal

## Why

Publishing a release currently bundles the developer's `.env`, including credentials, and an update replaces the remote client's configuration. A release must be straightforward to publish without disclosing secrets or breaking the client's next update.

## What Changes

- Provide a straightforward, documented release command for a new version on a clean, pushed `main`, producing a private GitHub release with a verified installer and checksum.
- Build release installers only from a credential-free configuration template, never the developer's local `.env`, regardless of existing key-stripping options.
- **BREAKING**: Preserve an existing client's `.env` on update and reinstall instead of replacing it; new installations need their own configuration.
- Keep the existing private GitHub update mechanism: each client supplies its own repository-scoped read-only token, and the user still approves installation of a verified update.
- Document one-time remote setup, versioning, publication, recovery and the limitations of clients already running older installers.

## Capabilities

### New Capabilities

- `app-updates`: Safe publication and delivery of installers to configured clients, including preservation of local settings.

### Modified Capabilities

- None.

## Impact

- Installer build and release scripts, Inno Setup configuration, release documentation and installer/release verification.
- Existing update checker and control commands remain in use; no new window action or remembered option is proposed.
- `app-updates` is also described in the active `auto-update-from-github` change but has not yet been synced to the main specifications. Its overlapping publishing and installation requirements must be reconciled before either change is archived; this proposal supersedes its requirement to replace `.env`.
