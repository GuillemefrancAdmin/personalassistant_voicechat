# Tasks

## 1. Window and shared navigation

- [x] 1.1 Separate main-sidebar and tool selection while retaining the existing `SideView` contract and persisted values; test old tool and main-view preferences, new selections and backward-readable persistence.
- [x] 1.2 Add one non-modal owned Tools window and a wrench view-model command, with left navigation and centered first placement; test opening, activation without duplicates, keyboard navigation, closing, owner hide/restore and quit using WPF windows.
- [x] 1.3 Move Serveur, Vérifications and Journal content into the window with the shared view model; test that switching tools and reopening preserves unsaved edits, save/cancel behavior, check results and main-sidebar selection.
- [x] 1.4 Relocate the update-check and restart actions to the Tools menu without changing their pipelines; adapt the existing WPF update-command tests to cover progress, results and explicit installation approval, and verify restart remains on its existing command.
- [x] 1.5 Update user-facing documentation for the wrench, navigation, update and restart locations; verify it describes the implemented UI.

## 2. Local control

- [x] 2.1 Add `tools_window` to `set_options`, controller and adapter on the same path as the UI; map commands and remembered selections in `ControlCoverage`, then run `ControlCoverageTests`.
- [x] 2.2 Route existing `side_view` tool values to the new window, retain other values and `sideView`, and report `mainSideView`, `toolsView` and `toolsWindowOpen`; add Core fake-controller tests for compatibility, idempotent open/close and independent selection.
- [x] 2.3 Emit the specified window and tool-selection events without server-setting values; test events and state for UI and agent actions, including no duplicate events on no-op requests.
- [x] 2.4 Update control documentation for the options, state, events and relocated legacy values; verify documented requests against Core tests and a live local MCP session.

## 3. Specification reconciliation and integration

- [x] 3.1 Reconcile the pending `add-tools-update-check` delta according to design and archive order; validate each affected change and confirm the resulting update requirement retains every scenario, approval behavior and only the new location.
- [x] 3.2 Run focused App and Core tests for navigation, server edits, diagnostics, update checking, lifecycle and control; report results and resolve regressions.
- [x] 3.3 Exercise the live local MCP to open, select and close Tools, observe state and events, and verify existing tool routes; confirm the main window remains usable and no secrets appear in navigation events.
- [x] 3.4 Validate this OpenSpec change strictly and inspect the resulting specs for contradictions before archive.

## Workflow follow-up

- Archive the reconciled changes after review and implementation are complete.
