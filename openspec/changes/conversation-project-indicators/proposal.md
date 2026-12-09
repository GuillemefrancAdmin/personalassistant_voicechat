# Proposal

## Why

The left pane currently lists every conversation but does not indicate which conversations belong to projects. A compact project-name badge will make existing associations visible without replacing or restructuring the conversation list.

## What Changes

- Keep the existing conversation list, ordering, date groups, archive group, and current-conversation selection behavior.
- Show the associated project's name as a compact, accessible indicator on each project-associated conversation row.
- Refresh the indicator when a conversation becomes associated through the existing project creation or association flows.
- Do not add a separate project-folder list or change project-association rules.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `conversation-projects`: Require project-associated conversations to be identifiable in the existing left-pane conversation list.

## Impact

- WPF conversation-row presentation in `MainWindow.xaml` and `ConversationItemViewModel`.
- Conversation list refresh and project association flows in `MainViewModel`.
- Focused App tests for associated and unassociated conversation rows and refresh behavior.
- No new window action, remembered setting, or local-control tool; existing project creation and association routes remain unchanged.
