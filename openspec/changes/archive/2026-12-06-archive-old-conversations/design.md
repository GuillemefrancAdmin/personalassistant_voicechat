## Decisions

- **Grouping, not moving files.** Archiving is how the list shows a conversation; the files stay where they are, so nothing
  can be lost and turning the option off brings everything back under its date at once.
- **Rule in Core.** `ConversationLibrary.IsArchived(id, after)`: true when `after > 0`, the conversation has entries, is
  neither current nor « Tâches », and its newest entry is at least `after` old. `after` is `ArchiveAfter` (24 h) when the
  option is on, zero otherwise.
- **Order.** Archived items are put after the others in `Conversations`, so the « Archives » group is always last (WPF groups
  follow the first item of each group).
- **Folded.** The « Archives » group is an expander, folded at each start; its state is not a setting.
- **Time.** The existing 30 s task timer also refreshes the list when the set of archived conversations changes.
