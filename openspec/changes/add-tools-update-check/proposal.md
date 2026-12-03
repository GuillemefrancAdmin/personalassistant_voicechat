# Proposal

## Why

The manual update check is currently buried in Réglages, making it hard to find when testing a remote client's update. A direct entry in Outils makes the check and its result easier to discover.

## What Changes

- Add « Vérifier les mises à jour » to the expanded Outils menu, triggering the same check as « Vérifier maintenant » in Réglages.
- Show checking progress and the result in Outils, including missing-token and failure reasons; keep the existing update banner and explicit installation approval.
- Preserve the existing `check_updates` control tool, state and events as the agent-accessible route for the same action.

## Capabilities

### New Capabilities

- None.

### Modified Capabilities

- `app-updates`: Expose a manual check and its result from Outils.
- `local-control`: Specify parity between the Outils check and the existing `check_updates` tool.

## Impact

- WPF Outils menu and existing update view-model bindings, tests and README.
- No new updater, authentication method, remembered setting or unattended installation.
- The active `auto-update-from-github` change has unsynced update and control requirements; the new requirements must remain compatible with those deltas.
