# End-to-end checks

Run on 2026-11-21 against the real stack (LiteLLM, `gemma-audio`, `reasoning-local` in LM Studio, Voice Studio, SearXNG), with the Release build driven through the local control point (`127.0.0.1:8765`) and the window (UI Automation).

## 7.1 Conversations, restart and replay

| Step | Result |
| --- | --- |
| Répondre, Conversation on, voice on; `ask_text` « Je m'appelle Félix. », `ask_text` « Comment je m'appelle ? », `ask_audio` (recording) « Quelle est la capitale du Canada ? » | All completed. The second answer recalls Félix. `get_history`: one conversation titled « Je m'appelle Félix. », entries #1–#3 with turns 1–3. |
| Audio on disk | `q3.wav` (recording) and `a1.wav`, `a2.wav`, `a3.wav` (about 20 s, 24 kHz) written once the voice ended. `hasAnswerAudio` was false while the voice was still playing and true after. Text questions have no `q<n>.wav`. |
| `new_conversation`, then « Combien de pattes a une araignée ? » | `get_history` was empty with a new id before the question. `list_conversations`: the spider conversation first and current, then the Félix conversation (3 exchanges). |
| Restart the app | Log: `conversations: 2`. `list_conversations` gives both, neither current (the app starts on a new empty conversation, 0 turns). `conversation.json`: every entry kept its server and TTS stats, its audio file names and its turn, plus 3 saved turns. |
| Reopen « Je m'appelle Félix. » in the window, ask « Comment je m'appelle ? » | `conversationTurns` = 3 after opening; the answer names Félix; new entry #4 · tour 4. |
| Click another conversation while an answer is generated | The list items are disabled; the click is refused; the current conversation is unchanged. |
| ▶ on exchange #3 | Replay starts: the entry is highlighted, scrolled into view, its button shows ■, and Arrêter is enabled. `stop` (same command as Arrêter) ends it and Arrêter is disabled again. |
| ▶ Tout lire | Starts at exchange #1 (oldest); the button reads « ■ Arrêter »; Arrêter is enabled. Escape in the window ends it. |
| Hands-free listening on, a replay playing, a spoken question sent as microphone audio | Log: speech started, `speech confirmed, interrupting the assistant` 0.2 s later (the replay counted as the assistant speaking), the replay stopped, and the question was answered as entry #6. |
| ✕ on « Combien de pattes… » then No | Nothing deleted (list and folder intact). |
| ✕ then Yes | Gone from the list; its folder removed from disk. |
| Fold « Réglages »; set the divider to 360 px in the preferences; restart | `settingsExpanded: false` saved; after the restart, Réglages is folded and the list is 360 px wide. |

Not checked live:
- Whether replay is audible. Playback was confirmed through the UI state, the highlight and the scheduler, not by ear; the operator should listen once to « ▶ » and « Tout lire ».
- Dragging the divider with the mouse (it saves through the same two-way binding as the restore that was checked).
- « Recording stops the replay » with push-to-record (hands-free was on). `StartRecording` stops the replay; the hands-free path above was checked.

## 7.2 Build, tests, validation, publish

| Check | Result |
| --- | --- |
| `dotnet test` | 393 passed, 0 failed |
| `openspec validate --all --strict` | 12 passed, 0 failed |
| `dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true` | Succeeded |
| Published exe started from an empty folder holding only the publish output and `.env` | Settings read from that folder; the `conversations` folder created at startup with its lock file; the first question (« Bonjour, test du programme publié. ») created its conversation folder with `conversation.json`, listed by `list_conversations`. |
