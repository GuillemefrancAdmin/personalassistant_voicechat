## Why

The conversation list grows every day, and a conversation can no longer be deleted for 24 h (the nightly memory check needs
it). The user wants the conversations that are done with moved out of the way, into one archive group, as an option.

## What Changes

- New option « Archiver les conversations après 24 h » (on by default, remembered): a conversation whose newest exchange is
  more than 24 h old is listed in a folded « Archives » group at the bottom of the list instead of under its date.
- The conversation in use and the « Tâches » conversation are never archived. Adding an exchange to an archived conversation
  brings it back to the dated groups. Archived conversations still open and delete as before.
- The list follows time passing while the app runs (checked every 30 s).
- Control: `set_options(archive_conversations)`, `get_state.archiveConversations`, `list_conversations` gives `archived`.

## Impact

- Core `ConversationLibrary.IsArchived`, `UserPreferences.ArchiveConversations`; the window's conversation list (group and
  option check box); the control contracts, tools and adapter; ControlCoverage; Core tests.
