# Design

## Context

See the proposal for motivation. MainWindow currently expands Outils in the sidebar and uses one `SideView` for both regular sidebar views and tool views. The main view model owns the server editor, diagnostics, log and updater state; selecting Server currently refreshes settings. The existing MCP adapter sets `SideView` directly and reports it through `get_state`. The preference is persisted.

The pending `add-tools-update-check` delta requires the update action in the expanded sidebar. It must be reconciled with this change before either is archived; neither specification should be silently discarded.

## Goals / Non-Goals

**Goals:**
- Keep one shared source of business and presentation state while separating the two navigation surfaces.
- Retain existing control clients and persisted tool selections, and expose the new window state.
- Preserve in-flight work and editable values across navigation and window lifetime.

**Non-Goals:**
- Changing service checks, server-setting storage, the update or restart pipeline, or introducing a modal dialog.
- Opening one window per tool, or publishing an installer as part of this change.

## Decisions

### One owned, non-modal window

Use one WPF window owned by the main window, centered on its owner on first opening. The wrench command creates or activates that window; closing it leaves the app running. Coordinate the child with owner hide, restore and shutdown so it cannot be stranded over a hidden main window. The left menu selects shared Server, Checks and Log content; update and restart remain actions. Give the layout reasonable minimum dimensions, keyboard navigation and scrolling for constrained displays.

This preserves simultaneous access to the conversation. A modal dialog would block it, and multiple per-tool windows would complicate navigation and duplicate lifecycle handling.

### Shared view model and separate navigation

Bind the window and extracted views to the existing shared view model rather than making copies of services or state. Track the main sidebar selection separately from the Tools selection; the existing logical `SideView` remains available for compatibility. Route selection through common commands so opening a tool from diagnostics, the UI, or MCP produces the same result. Selecting a tool must not replace the main sidebar content.

Do not refresh the server editor simply because the view is reselected or the window is recreated: retain pending edits until the existing save or cancel action. Retain check and update progress and results in shared state when Tools closes. Continue to show update progress and outcomes on reopening.

### Settings and control compatibility

Keep accepting existing `side_view` values and reporting `sideView`; the three tool values now open and select Tools rather than occupying the main sidebar. Expose `mainSideView`, `toolsView` and `toolsWindowOpen` separately, plus `set_options tools_window` and window/selection events described in the local-control delta. Opening/closing and selecting via MCP and the UI use the same commands; events contain navigation data only, not server-setting values.

Retain the persisted `SideView` preference. If its saved value is a tool, restore it as the last selected tool and use the normal conversation default for the main sidebar; opening Outils selects that tool. If it is a main view, restore it as before and use Server as the default tool. Do not automatically open a new window merely because a previous version saved a tool selection. Persist subsequent logical selections in a backward-readable way and test both old and new preference values.

Replacing `side_view` with only new control names would break existing agents; leaving tools in the sidebar as a compatibility path would contradict the requested window layout.

### Update specification reconciliation

During implementation, coordinate the pending update-check change with this change: either revise its delta before it is archived or, if it is archived first, add a full MODIFIED `app-updates` delta here. In either order the resulting main spec must locate the action in Outils, retain all update-check scenarios and approval semantics, and have no conflicting sidebar requirement. Validate the applicable changes before archive.

## Risks / Trade-offs

- [Owned-window behavior varies when the owner is hidden or restored] → Exercise close-to-tray, restore, quit and repeat-open with real WPF windows.
- [Existing selection setters refresh Server and discard edits] → Move refresh to an explicit safe lifecycle and test edits across view switches and window reopening.
- [Existing clients rely on `sideView`] → Keep the field and old option values; document the relocated presentation and test existing clients alongside new fields.
- [Two pending changes disagree about update placement] → Reconcile their deltas deliberately and verify the resulting effective specification before archive.

## Migration Plan

Implement and test the window and its control routes together. Read existing preference values without a destructive migration, retaining a backward-readable selection. Reconcile the update delta in the order actually used for archive. Roll back by reverting the implementation and its spec changes together; the retained preference values remain readable by the previous app.
