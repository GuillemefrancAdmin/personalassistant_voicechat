# Proposal

## Why

**Memory.** The assistant should remember what the user tells it about themselves and find it again when asked. Two gaps get in the way today:
- **Writing.** Mem0 receives each spoken turn alone. A reply to the assistant's own question (« Oui, deux. » after « Tu as des enfants ? ») or the end of a sentence cut by a pause (« de création CNC et imprimante 3D. ») means nothing on its own, so the fact is lost.
- **Reading.** Memories are found by comparing the question with English notes and keeping the five closest. « Quel genre de projet est-ce que j'aime ? » can miss the note that says it, and the assistant then says it does not know.

**Conversation.** The assistant never speaks first. The user wants it to invite them to talk after launch, and again after a long silence.

## What Changes

**Memory**
- **Replies understood in context.** With each question, the app sends the assistant's last sentence before it (its question, or a relance) in a new `X-Mem0-Context` header. The proxy gives it to the extraction as context only, to understand the reply; it never stores it as a fact.
- **Questions about the user.** The app recognises a question about the user themselves or what the assistant remembers (« Qu'est-ce que tu sais de moi ? », « Comment s'appelle ma fille ? », « Tu te souviens de mon projet ? »). For those, it asks the proxy for the user's whole profile with a new `X-Mem0-Profile` header. The proxy adds the user's stored facts (newest first, capped) to the memories it gives.
- **Answering from memory.** For such a question, the prompt tells the model to answer from these memories. When none holds the answer, it says it does not know yet and invites the user to tell it.
- **Facts that stand alone.** The extraction rules ask for facts that name their subject (« The user's daughter is called Léa »), and treat a reply together with its context.

**Relances (conversation nudges)**
- **At launch.** If nobody has spoken, the assistant invites the user to talk 60, 120 and 180 seconds after launch, then waits.
- **After a long silence.** After 10 minutes with nothing heard, it tries once more, and again 10 minutes later, then waits until someone speaks. Any speech starts the count again.
- **What it says.** A short spoken question built from memory (« Alors, ta nouvelle imprimante 3D, elle tourne bien ? »), made by Gemma from the user's profile, never twice the same. When memory has nothing, or the model fails, it says a general invitation from editable phrases.
- **When it stays quiet.** Never while something is recorded, generated, spoken or replayed, during a registration or an enrolment, while asleep or paused, when reading aloud is off, or when hands-free listening is off. It does relance while the window is hidden in the notification area.
- **The reply.** The relance is shown as a notice. The user's reply is understood with it: the relance goes before the question in the model's context and in `X-Mem0-Context`.
- **Settings.**
  - A remembered **Relances** toggle in the centre of the window, under the voice display, next to the round button.
  - The same option and its timings and phrases in Assistant.
  - For agents: `set_options nudges`, a `nudge` tool to say one now, a `nudged` event, and `get_state` reporting the option and the next relance.

## Capabilities

### New Capabilities
- `conversation-nudges`: when and how the assistant invites the user to talk, its toggle and settings.

### Modified Capabilities
- `memory-sources`: replies stored with their context, and the user's profile given for questions about the user.
- `local-control`: the `nudges` option, the `nudge` tool, the `nudged` event and the state.

## Impact

- **App repo:**
  - Core:
    - `MemoryHeaders`: the context and profile headers;
    - new `PersonalQuestions` (detection);
    - `AnswerPipeline`: the context turn and the about-the-user prompt;
    - new `ConversationNudges` (scheduling rules, phrase choice);
    - `AppSettings`, `SettingsCatalog`, `SettingsHelp` and `DefaultPrompts`: the nudge settings and prompts, and `ABOUT_USER_PROMPT`.
  - App: `MainViewModel` (timer, toggle, notice), `MainWindow.xaml` (centre toggle, Assistant section), `AssistantControlAdapter` and `ControlCoverage`.
  - Control: `ControlTools` and `Contracts`.
  - Tests: Core, plus the App coverage test.
  - README and `deploy/litellm/README.md`.
- **LiteLLM stack** (`D:\Github\memory\mem0\litellm`, outside the repo, backups kept as before):
  - `mem0_guard_callback.py`: the context in the stored turn, the profile retrieval, and the extraction rules;
  - `test_stack.py`: a memory round-trip check.
- **Data:** live checks use clearly fake facts and delete them afterwards.
