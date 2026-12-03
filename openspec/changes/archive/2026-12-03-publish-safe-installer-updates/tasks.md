# Tasks

## 1. Safe installer contents

- [x] 1.1 Change the release build to use only a reviewed credential-free starter template, never the publisher's `.env`, including for legacy options and stale output; verify a synthetic `.env` containing GitHub-token, API-key and differently named secret canaries is absent from the installer and uploaded assets.
- [x] 1.2 Update the installer documentation and script help to describe the credential-free release and any changed legacy options; verify the documented commands cannot enable local-secret packaging.

## 2. Preserve client configuration

- [x] 2.1 Change Inno Setup to create `.env` only when absent and leave existing `.env` and user settings untouched; verify isolated fresh install, update and reinstall with byte-for-byte checks, including a locally configured update token.
- [x] 2.2 Document first-time local server and per-client read-only GitHub token setup, restart, and recovery from `.env.previous`; verify the instructions cover clients with missing or rejected tokens and require no secret in the release.

## 3. Reliable release workflow

- [x] 3.1 Harden the existing release command to check clean tree, pushed `main`, existing tags and releases, and explicitly distinguish GitHub errors from a missing release; verify each refusal and the successful installer-plus-checksum path using isolated repositories and a fake GitHub interface.
- [x] 3.2 Document the exact version bump, commit, push and one-command publication sequence, plus partial-release recovery; verify the steps and asset names against the script and existing update checker.

## 4. Integration and spec reconciliation

- [x] 4.1 Run the solution build and relevant update and control tests, and verify a configured client finds a newer release, verifies its checksum and offers installation while an unconfigured client reports the reason.
- [x] 4.2 Reconcile the overlapping `auto-update-from-github` delta before either change is archived: retain its existing check, verification and explicit-install behavior while replacing its `.env` replacement requirement; verify the resulting specifications have no contradictory requirements.
- [x] 4.3 Validate this OpenSpec change and exercise the release flow against an explicitly configured disposable repository or equivalent isolated fake; verify no production release is created during validation.
