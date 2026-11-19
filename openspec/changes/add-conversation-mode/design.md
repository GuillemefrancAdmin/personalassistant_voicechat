# Design

## Context

See proposal.md - Why. Today each Répondre answer is built from the new question alone, in both apps:

- **.NET** (port-to-dotnet-wpf): `AnswerPipeline.RunAsync(AnswerRequest)` builds every request through `ChatPayloads`: `Text` (system + question) for the direct answer and the relay opener, `Audio` for the answer from the audio, `Continuation` (system, question, assistant opener, "Continue ta réponse…") for the relay, `SearchContinuation` after a confirmed search, and `GemmaLine` for the search decision and the reply classification. `MainViewModel.ProcessAudioAsync` adds an `ExchangeViewModel` when an answer completes.
- **Python**: `stream_answer` builds the same requests (`build_text_payload`, `build_payload`, `relay_continuation`, `decide_search`, `classify_reply`); the page posts each recording to `/transcribe` as a form and adds an entry to `transcripts` when the stream ends. The server holds no session state other than the pending searches.

Constraints: Gemma (`gemma-audio`, llama.cpp) gets 32k tokens per request by default, 8k with `GEMMA_CONTEXT=16384`; LM Studio's relay model is set to 16k–32k. The first word must stay fast.

## Goals / Non-Goals

**Goals:**
- One history format and one windowing rule per app, applied the same way to every answer request.
- With the option off, requests byte-identical to today's (existing tests unchanged).

**Non-Goals:**
- Saving conversations, several conversations, a text box (see proposal).
- Summarizing old turns: they are dropped, not condensed.
- Recording only the part of an answer that was actually heard before a barge-in.

## Decisions

### 1. A turn is (question text, answer text)
A turn is the transcribed question, as shown in "Ta question", and the answer as shown on screen: one line, sound tags stripped. Tags are stripped so the model does not copy or pile them up, and the expressive prompt asks for new ones anyway. In .NET: `record ConversationTurn(string User, string Assistant)` in Core. In Python and the page: `{"user": "...", "assistant": "..."}`.

*Alternative:* store the raw model text with tags. Rejected: the history would teach the model to produce more tags each turn.

### 2. The client keeps the conversation; the answer code windows it
- **.NET**: `MainViewModel` owns a `Conversation` (turn list plus a generation number) and passes all turns in `AnswerRequest.History`. `AnswerPipeline` applies the window, `Conversation.Window(turns, settings.ConversationMaxChars)`: the latest whole turns whose `User.Length + Assistant.Length` total fits. A single latest turn larger than the cap is left out. 0 sends nothing.
- **Python**: the page keeps the turns in React state (not localStorage, so a reload ends the conversation) and sends them all as a `history` form field (a JSON array). `stream_answer` applies the same window with `CONVERSATION_MAX_CHARS` from the server's `.env`. Malformed `history` (not JSON, wrong shape) is ignored with a log line, and the answer is made without context.

The cap lives in one place per app, next to the other model settings. The client never needs to know it.

*Alternative:* keep the conversation on the Python server, keyed by a session id. Rejected: it adds server state and expiry for a session-only feature, and the page already holds the turns to display them.

### 3. Where the turns go in each request
With `H` = the windowed turns as `user`/`assistant` message pairs:

| Request | Messages |
|---|---|
| Direct answer, relay opener | system, `H`, user question |
| Answer from the audio (fallback, parallel mode) | `H`, user [audio + prompt] |
| Relay continuation | system, `H`, user question, assistant opener, user "Continue ta réponse…" |
| Answer after a confirmed search | system (with opener), `H`, user original question + `WEB_SEARCH_HINT`, assistant `tool_calls`, tool result |
| Search decision (Gemma, one line) | system, user `CONTEXT + question` (below) |
| Reply classification (oui/non/autre) | unchanged, no context |

The search decision is a one-line classifier. Chat turns placed before it make Gemma tend to answer the question instead of replying NON or a query. So the last 2 turns are folded into the user text as plain context: `Conversation récente :\nQ : …\nR : …\n\nNouvelle question : …`, with each answer cut to 300 characters. That keeps the decision near its measured ~150 ms. With no turns, the user text is exactly the question, as today.

After a confirmed search, `H` ends with the confirmation turn (question → « Voulez-vous que je cherche ? »), and the original question is repeated as the final user message, as today. The reply « oui » itself isn't in the request; it becomes a turn once the answer completes.

### 4. When a turn is recorded
The client records a turn when the answer stream completes normally, has a question, and was made from the text. It uses the generation number captured when the recording was submitted. "Nouvelle conversation" and turning the option off bump the generation and clear the turns, so an answer that was in flight is not recorded into the new conversation. Answers that are cancelled (Arrêter, or replaced by a newer question) never reach the recording step. That is the same rule as today's history entries.

### 5. Settings and preferences
- `CONVERSATION_MAX_CHARS` (default 8000) in `AppSettings` (validated as an integer of 0 or more, like `RELAY_MAX_WORDS`), in `server.py` (read at startup) and in `.env.example`.
- The option is `UserPreferences.Conversation` (default false) in .NET and a `personalassistant_voicechat.conversation` localStorage key in the page. It is shown only in Répondre mode, next to Relais and Recherche web.

### 6. History list
- **.NET**: `ExchangeViewModel` gets an optional `Turn` number, so the header becomes "Échange #7 · tour 3". The list also accepts a `ConversationSeparator` item, a second `DataTemplate` showing a thin line labelled "Nouvelle conversation". `Exchanges` becomes a collection of both kinds, and the existing count label counts exchanges only.
- **Page**: `transcripts` entries gain `turn`, plus `{ type: "separator" }` entries rendered as the same line.

The "Nouvelle conversation" button sits with the options and is visible when the option is on and the conversation has at least one turn.

## Risks / Trade-offs

- [Longer prompts slow the first word: up to ~2,500 extra tokens for Gemma and for the relay model.] → The cap bounds it. A task measures first token with 0, 4 and 10 turns on the real stack and adjusts the default if the relay's first word slows by more than about 0.5 s.
- [Gemma's opener may start answering from the context instead of staying generic.] → `RELAY_MAX_WORDS` still caps it. Check the relay behaviour in the manual test.
- [A barge-in records the whole generated answer, so the model believes the user heard all of it.] → Accepted (non-goal); a later change can cut the turn at the last spoken chunk.
- [Folded context in the search decision could make Gemma search more often.] → The manual test covers both « Et demain ? » (should search) and a follow-up « Et pourquoi ? » on a timeless topic (should not).
- [The Python work is lost at the port's cut-over.] → Accepted by the user; the .NET side carries the behaviour forward. If the cut-over happens first, the Python tasks are dropped.

## Migration Plan

No data to migrate: the option defaults off, so existing users see no change until they check it. Rollback means unchecking the option, or reverting the change. With the option off, requests are unchanged.
