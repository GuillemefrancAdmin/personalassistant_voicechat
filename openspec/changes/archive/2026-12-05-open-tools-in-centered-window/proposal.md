# Proposal

## Why

The current Outils menu expands into the already narrow main sidebar, leaving little room for its tools and their content. A dedicated window gives those tools a clearer layout without taking over the conversation panel.

## What Changes

- Open one separate Outils window centered over the main app when the user clicks the wrench; its left menu lists the existing tools and actions, and its right pane shows the selected tool.
- Move Serveur, Vérifications and Journal into that window; keep update checking and restarting available from its left menu, with their current behavior.
- Keep the main window usable, retain pending server edits while navigating or closing Outils, and preserve the existing tool-control routes and saved settings.
- Let local agents open, close and navigate the Tools window and observe its state without losing existing `side_view` compatibility.
- Reconcile the pending `add-tools-update-check` delta, which currently specifies an expanded sidebar menu, before either change is archived.

## Capabilities

### New Capabilities

- None.

### Modified Capabilities

- `app-window`: Define the centered Tools window, its navigation and the relocated restart action.
- `diagnostics`: Move Vérifications and Journal from the main sidebar to the Tools window without changing their functions.
- `app-configuration`: Move the editable Serveur view into the Tools window while preserving its edit and save behavior.
- `local-control`: Expose the Tools window lifecycle and selection and preserve existing agent access to the tools.

## Impact

- WPF main window, new Tools window and shared tool views, view-model commands and navigation state.
- Local MCP options or tools, controller adapter, state and events, control coverage, tests and user documentation.
- Existing update-check, server-setting, diagnostics and restart logic remain in place; no release or installer change is proposed.
