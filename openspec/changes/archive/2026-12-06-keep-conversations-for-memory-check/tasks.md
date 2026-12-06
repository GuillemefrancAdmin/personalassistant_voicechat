## 1. Rule

- [x] 1.1 `ConversationLibrary.KeptUntil` and `DeleteAllAsync(keep)`; the « Tâches » conversation is never held back
- [x] 1.2 Window: « Supprimer » refused with the time, « Tout supprimer » keeps recent ones and says how many
- [x] 1.3 Control: `delete_conversation` refused with the reason, `delete_all_conversations` reports `kept`; tool descriptions
- [x] 1.4 Core tests: kept 24 h after the newest exchange, nothing held when the check is off, delete-all keeps recent ones
