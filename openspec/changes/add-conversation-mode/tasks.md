# Tasks

## 1. Conversation model and settings (.NET Core)

- [x] 1.1 Add `ConversationTurn(User, Assistant)` and `Conversation` (turn list, `Add`, `Clear`, a `Generation` number bumped by `Clear`, and the static `Window(turns, maxChars)` of design decision 2). Verify with unit tests: the window keeps the latest whole turns that fit, oldest first; 20,000 characters of turns with a cap of 8000 keep only what fits; a single latest turn larger than the cap is left out; a cap of 0 gives no turns; `Clear` empties the list and changes `Generation`.
- [x] 1.2 Add `CONVERSATION_MAX_CHARS` to `AppSettings` (default 8000, integer of 0 or more, an error naming the setting otherwise), `Conversation` to `UserPreferences` (default false), and the setting to `.env.example` with a one-line comment. Verify with tests: the default, `CONVERSATION_MAX_CHARS=beaucoup` and `-1` reported by name, the preference round-trip and default, and `.env.example` still passing `Validate()`.

## 2. Context in the answer requests (.NET Core)

- [x] 2.1 Add `History` to `AnswerRequest` and put the windowed turns in the direct answer, relay opener, answer from the audio, relay continuation and search continuation requests, following the table in design decision 3. Verify with fake-handler tests that check the message roles and order for each request with two turns, that the window is applied, and that every existing pipeline and payload snapshot test passes unchanged with no history.
- [x] 2.2 Fold the last 2 turns into the search decision's user text (`Conversation récente :` … `Nouvelle question :`, each answer cut to 300 characters) and leave the reply classification without context. Verify with tests: the decision request's user text with turns, the plain question without them, and a classification request without any turn.

## 3. Desktop UI (.NET App)

- [x] 3.1 Wire the conversation in `MainViewModel`: the "Conversation" checkbox (Répondre mode only, persisted), `History` passed with each answer, a turn recorded when an answer from the text completes and the generation captured at submit still matches, the conversation cleared when the option is turned off, and a "Nouvelle conversation" button (visible when the option is on and there is at least one turn). Verify manually: ask « Combien de pattes a une araignée ? » then « Et une fourmi ? » and get an answer about ants; press Arrêter during an answer and check that the next answer ignores it; press "Nouvelle conversation" and check the next answer has no context; restart and find the option still checked and the conversation empty.
- [x] 3.2 Show the turn number on history entries ("Échange #7 · tour 3") and add a "Nouvelle conversation" separator item (its own template) when a conversation is started over or the option is turned off after at least one turn. The count label counts exchanges only. Verify manually after two turns and a new conversation: the turn numbers and the separator appear, and Copy still copies only the question and answer.

## 4. Web app (Python server and page)

- [x] 4.1 In `server.py`: read `CONVERSATION_MAX_CHARS` (default 8000), accept a `history` form field (a JSON list of `{user, assistant}`; malformed input ignored with a log line), apply the window, and put the turns in `build_text_payload`, `build_payload`, `relay_continuation` (both layouts) and `decide_search`, as in design decision 3. Verify with pytest: the messages for each request with two turns, the window, malformed `history` ignored, and the existing 49 tests passing unchanged with no history.
- [x] 4.2 In `personalassistant-voicechat.jsx`: the "Conversation" option (Répondre mode, localStorage), the turns kept in React state and sent as `history`, a turn recorded on completion with a generation ref, the "Nouvelle conversation" button, and the turn numbers and separators in the list. Document the option and `CONVERSATION_MAX_CHARS` in `README.md`. Verify manually in the browser with the same four checks as 3.1, plus a page reload ending the conversation.

## 5. Checks on the real stack

- [x] 5.1 Measure the first token of Gemma's answer and of the relay continuation with 0, 4 and 10 turns (about 8000 characters) in each app, and record the results in this change folder as `latency.md`. Verify that the relay's first word slows by no more than about 0.5 s at the cap; otherwise lower the default `CONVERSATION_MAX_CHARS` and record the new value.
- [x] 5.2 Check the search follow-ups in both apps with web search on: « Quelle est la météo à Montréal aujourd'hui ? » then « Et demain ? » proposes a search about tomorrow's weather in Montréal; « Pourquoi le ciel est bleu ? » then « Et pourquoi la nuit il est noir ? » proposes no search; a confirmed search followed by « Et en degrés Fahrenheit ? » is answered from the earlier result. Record the results in `latency.md` under a "Search follow-ups" heading.

## Workflow follow-up

- Archive order: `add-relay-web-search`, then `port-to-dotnet-wpf`, then this change.
- The port's README rewrite (port-to-dotnet-wpf task 11.2) should also describe the Conversation option and `CONVERSATION_MAX_CHARS`.
- If the port's cut-over (its group 11) happens before group 4, drop group 4 and the web-app half of 5.1 and 5.2.
