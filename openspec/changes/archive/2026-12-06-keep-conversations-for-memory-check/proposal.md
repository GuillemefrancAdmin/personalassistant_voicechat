## Why

The nightly memory check rereads the conversations of the day. A conversation deleted before 23:30 is lost to it, so the
facts said in it are never checked.

## What Changes

- A conversation can be deleted only 24 h after its newest exchange, while « Tâches programmées » and the memory check are on.
- « Supprimer » refuses it with the time it becomes possible; « Tout supprimer » deletes the others and says how many were kept.
- The control point follows the same rule: `delete_conversation` is refused with the reason, `delete_all_conversations` reports `kept`.
- The « Tâches » conversation is not held back (the check does not read it).

## Impact

- Core `ConversationLibrary` (`KeptUntil`, `DeleteAllAsync(keep)`), the window's delete commands, the control adapter and contracts.
