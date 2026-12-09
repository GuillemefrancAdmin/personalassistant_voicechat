# Design

## Context

See the proposal for motivation and the spec delta for observable behavior. The left pane is rebuilt from the conversation library as `ConversationItemViewModel` rows. `ProjectRegistry` already resolves a project by conversation id, and both user and local-control project creation or association use the same project operations. The existing row's automation name is currently its conversation title.

## Goals / Non-Goals

**Goals:**
- Derive the marker from the persisted conversation-to-project association.
- Refresh the row immediately after project creation or association.
- Preserve the current conversation list, grouping, archive placement, and selected row.
- Make the project name visible and available to assistive technology.

**Non-Goals:**
- Adding a project-folder list, project picker, or new association action.
- Changing how conversations are created, associated, or moved.
- Adding a setting, local-control tool, or persisted field to conversation summaries.

## Decisions

1. **Resolve association data while building conversation rows.** Pass the project name resolved by `ProjectRegistry` for each conversation id into its `ConversationItemViewModel`. This keeps `ProjectRegistry` as the source of truth and avoids scanning project folders or duplicating association state in the conversation library.

2. **Render a compact project-name chip in the existing row.** Keep the conversation title and controls intact, and use the existing chip background and border resources. Include the project name in the row's accessible name using localized UI text. A text badge is preferred over an icon alone because it identifies which project owns the conversation without requiring a tooltip.

3. **Refresh after the shared association operations succeed.** Rebuild the conversation rows after the common create-project and associate-project paths update the registry. This covers both assistant-driven and local-control operations while preserving existing list ordering and grouping rules.

4. **Keep local-control routes unchanged.** Project creation and association already have local-control tools, and the marker adds no user action or remembered setting. No new control tool or coverage exemption is needed.

## Risks / Trade-offs

- **A project name can be long and crowd the row** -> Keep the chip compact, trim its visible text when necessary, and expose the full project name through its tooltip and accessible name.
- **The UI can become stale if an association path skips refresh** -> Refresh in the shared association paths and test both creation and explicit association, including the local-control-backed route.
- **Adding project text to the accessible name can make it verbose** -> Use a concise localized format that includes both the project name and conversation title.

## Migration Plan

No persisted data migration is required. Existing associations are read from the current registry when the conversation list is built. Removing the UI and row-data change restores the prior display without affecting project documents or associations.
