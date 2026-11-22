# Proposal

## Why

In Répondre mode every spoken question is answered on its own: the assistant forgets the previous answer, so a follow-up such as « Et pourquoi ? » or « Donne-moi un autre exemple » makes no sense to it. Talking to it should feel like ChatGPT, Gemini or Claude, where the assistant keeps the thread of the conversation.

## What Changes

- **New "Conversation" option in Répondre mode**, next to the existing options and remembered between runs (default off). Off: answers stay exactly as today, one independent question at a time. On: each answer is given with the previous questions and answers of the conversation, so follow-ups work.
- **One conversation per session, voice only.** The user still asks by voice (push-to-record or hands-free); there is no text box. A "Nouvelle conversation" button starts over. The conversation is kept in memory only: closing the app (or the browser tab) ends it.
- **Context everywhere the answer is made**: Gemma's direct answer, the relay opener and continuation, the web search decision (so « Et demain ? » after a weather question is searched correctly) and the answer after a confirmed search. The voice-confirmation turns (« Voulez-vous que je cherche ? » / « Oui ») are part of the conversation.
- **Bounded history**: only the most recent turns that fit in `CONVERSATION_MAX_CHARS` (new setting, default 8000 characters, about 2,500 tokens) are sent, so long conversations stay within the models' context and keep the first word fast.
- **History list**: answers that belong to a conversation show their turn number, and "Nouvelle conversation" leaves a visible separator in the list.
- **Both apps**: the .NET desktop app (port-to-dotnet-wpf) and the current Python web app (`server.py` + `personalassistant-voicechat.jsx`). The web page keeps the conversation in the tab and sends it with each request; the server stays stateless.
- Transcrire mode, read-aloud, chunking, voices and the Arrêter control are unchanged.

## Capabilities

### New Capabilities
- `conversation-mode`: the optional multi-turn conversation in Répondre mode: turning it on and off, starting a new conversation, which turns are remembered and how they are bounded, how the context reaches every model request (answer, relay, search decision, search confirmation), and how conversation turns appear in the history.

### Modified Capabilities
<!-- None: openspec/specs/ is empty. The single-question behaviour lives in the unarchived
     port-to-dotnet-wpf change (spoken-answers, answer-web-search); with the option off it is
     unchanged, so this change only adds requirements. -->

## Impact

- **.NET app**: `AnswerRequest` gains the conversation turns; `AnswerPipeline` and `ChatPayloads` put them in the answer, opener, continuation, search decision and search-continuation requests; `AppSettings` gains `CONVERSATION_MAX_CHARS`; `UserPreferences` gains the option; `MainViewModel` keeps the conversation and the button; the history cards show the turn number and separators. New unit tests.
- **Python web app**: `/transcribe` accepts a `history` form field (JSON list of turns) and puts it in the same requests; the JSX keeps the conversation in memory, adds the option (localStorage) and the button. New pytest tests.
- **Configuration**: `.env.example` documents `CONVERSATION_MAX_CHARS`.
- **Latency**: longer prompts make Gemma's and the relay model's first token slower; the cap bounds this, and a task measures it.
- **Ordering with other changes**: builds on port-to-dotnet-wpf (the .NET side) and add-relay-web-search (search decision and confirmation). The Python tasks only make sense while the Python app exists: done before the port's cut-over (its group 11), or dropped if the cut-over comes first.
- **Port plan**: port-to-dotnet-wpf lists "conversation memory" as a non-goal; this change is where that is added, on top of it.
