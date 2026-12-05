# Design

## Context

The existing Réglages button invokes `CheckUpdatesCommand`, which updates `CheckingUpdates`, `UpdateSummary` and the ready banner. `ControlCoverage` already maps that command to `check_updates`. The Outils menu currently has no update action or update status. The pending `auto-update-from-github` delta specifies the existing update checker and control interface; this change adds a second entry point without changing those contracts.

## Goals / Non-Goals

**Goals:**
- Keep the window and agent on the existing update-check path and display its outcome where the user initiated it.
- Make the entry keyboard accessible and distinguish an in-progress check from an earlier result.

**Non-Goals:**
- Change release publishing, client token configuration, automatic-check scheduling, or installer approval.
- Introduce a new control tool, setting, or duplicate update checker.

## Decisions

- Bind the Outils button to `CheckUpdatesCommand`, not a new wrapper or code-behind handler. This preserves the existing `check_updates` mapping and shares the Settings behavior.
- Display the existing update summary beside the menu action, replacing it with a checking indicator while `CheckingUpdates` is true. This provides feedback without switching side views or introducing a modal dialog. Keep the existing banner as the installation entry point.
- Keep the existing tool, update state and event contracts. Test that the agent's path still produces the same ready and not-configured outcomes; extend them only if implementation exposes a genuine gap.

## Risks / Trade-offs

- [The side menu has limited space] → Use wrapping status text and check narrow-window and keyboard behavior.
- [A stale outcome could look like the result of a running check] → Show the in-progress indicator instead of the prior summary until the check finishes.
- [The in-flight update change has unsynced specs] → Keep requirement names distinct and verify both deltas remain compatible when either is archived.

## Migration Plan

No persisted data migration is needed. Ship the UI change with the next normal release; reverting it removes the menu entry without changing update configuration or installation behavior.
