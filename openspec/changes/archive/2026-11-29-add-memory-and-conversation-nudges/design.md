# Design

## Context

**Memory lives in the LiteLLM proxy**, in `mem0_guard_callback.py` under `D:\Github\memory\mem0\litellm`. That folder is outside this repo, is not version-controlled, and is backed up with `.bak-*` copies.
- **Read path, `async_pre_call_hook`:**
  - It searches the question named by `X-Mem0-Query`, top 5, with `MEM0_THRESHOLD` and `MEM0_RELATIVE_GAP` from docker-compose (0.28 and 0.06).
  - It runs the fixed identity queries (assistant's name, user's name).
  - It injects a dated « notes from past conversations » block.
- **Write path, `async_log_success_event` then `_store`:**
  - It calls `memory.add([{"role": "user", "content": user_text}])`, with the user text alone; the extraction is done by `chat-model`, following `_EXTRACTION_RULES`.
  - It deletes question-log notes (`is_question_log`).
  - `X-Mem0-Readonly` turns writes off.
- **Both relay streams name the question** (opener and continuation), so a turn is added twice; Mem0 merges the duplicate.

**On the app side:**
- `MemoryHeaders` builds the request headers, `MemorySink.HeadersFor` attaches them to answer streams, and `AnswerRequest.History` carries the conversation turns.
- The startup greeting is `GreetAtStartup` and spoken lines go through `SayLine`.
- `VadState`, `IsRecording`, `IsProcessing`, `_speech` speaking, `Asleep`, `Paused`, `RegistrationOpen`, enrolment, replay and command training say what the app is doing.
- The centre row under the voice display holds « Arrêter » and « Pause » (`MainWindow.xaml`, after the round button).

## Goals / Non-Goals

**Goals:**
- Personal facts told in conversation, including short replies, are stored as self-standing facts.
- Questions about the user reliably bring those facts, even when worded differently or in French against English notes.
- The assistant invites the user to talk at launch and after long silences, personally when it can. This is cheap, never interrupts, and is easy to turn off from the centre of the window.

**Non-Goals:**
- **Not a new memory store, embedding model or query rewriting by a model:** each would cost an extra model call per question.
- **No proactive relance on a timer while the user is talking:** relances happen only in silence.
- **No change to how the assistant's own answers are excluded from memory:** they remain context only.
- **No in-window list of stored memories:** an agent or `memory_viewer` covers it.

## Decisions

1. **Context header instead of sending the assistant turn as a message.**
   - The app sends `X-Mem0-Context` (base64, ≤ 300 chars):
     - the last sentence of the previous answer, its final question when it has one;
     - or the pending relance.
   - The proxy stores `[{"role": "user", "content": "(Contexte, dit par l'assistant juste avant : « … ») <user text>"}]`.
   - The extraction rules gain:
     - « Text in parentheses at the start is only what the assistant had just said: use it to understand the reply, never store it as a fact. »
     - « Each fact must name its subject and make sense alone. »
   - Rejected: an assistant-role message. Mem0's extractor then stores assistant claims, which is why only the user turn is sent today.
2. **Profile retrieval by header, detected in the app.**
   - `PersonalQuestions.IsAboutUser(question)` in Core is a French regex. It matches:
     - first-person possessives and pronouns in a question: « mon/ma/mes », « je/j'/moi/me » with an interrogative;
     - « tu sais / tu te souviens / tu te rappelles / qu'est-ce que tu sais de moi »;
     - « mon nom ».
   - It excludes imperative tasks without a question about the user (« raconte-moi une histoire », « dis-moi l'heure »), with a list of verbs that only address the assistant (raconte, dis, explique, donne, trouve, cherche).
   - When it matches, the app adds `X-Mem0-Profile: 1` to the answer streams and appends `ABOUT_USER_PROMPT` to the answer prompts (opener, continuation, speculation, audio).
   - The proxy then calls `memory.get_all(filters={"user_id": …}, limit=200)`, drops question logs, sorts by `updated_at` or `created_at` (newest first), and keeps `MEM0_PROFILE_MAX` (30) notes within 2,500 characters. Order: identity, then profile, then search hits, deduplicated by `merge_identity`. If `get_all` fails, it logs one warning and goes on without the profile.
   - Rejected: always sending the profile (a longer prompt on every answer, more latency on Gemma), and translating the question with a model (an extra call).
3. **Relance scheduling in Core, `ConversationNudges`.**
   - A pure state machine driven by `Tick(now, state)`, `Heard(now)` (speech, question or answer) and `Said(now)`.
   - **At launch:** due at `start + k × NUDGE_STARTUP_SECONDS` for k = 1…`NUDGE_STARTUP_COUNT`, while nothing was heard since launch.
   - **In silence:** due at `lastHeard + n × NUDGE_SILENCE_MINUTES` for n = 1…`NUDGE_SILENCE_COUNT`, where `lastHeard` is the last speech heard, question asked or answer finished.
   - **When busy:** `Tick` returns « due » only when the snapshot is free (`NudgeBlockers`: recording, generating, speaking, replay, registration, enrolment, training, asleep, paused, speak off, hands-free listening off). A due relance waits for a free moment. A finished answer counts as heard.
   - `NextDue(now)` feeds `get_state`.
   - Testable with `FakeTimeProvider`. The view model calls `Tick` from a 1 s `DispatcherTimer`.
4. **Relance text.**
   - A non-streaming request to `LITELLM_MODEL` (Gemma), 8 s timeout, `max_tokens` 60.
   - System prompt: `NUDGE_PROMPT`, with {nom} and tu/vous, plus the last three relances to avoid. User message: « (silence) ».
   - Headers: `X-Mem0-Readonly: 1` (nothing stored), `X-Mem0-Profile: 1`, and `X-Mem0-Query` set to a fixed phrase about the user (so the search has text).
   - `x-mem0-count` > 0 marks it « from memory ».
   - Output cleaned to one sentence (≤ 20 words, `OpenerGuard`-like checks: no tags, no markdown). On failure or empty output, `NUDGE_FALLBACK_TEXT` via the existing `StartupGreeting.Choose` helper (no repeat).
5. **Saying it and replying.**
   - The relance is spoken with `SayLine` in the active voice, shown with `ShowNotice`, logged as `nudge:`, and reported as `nudged {phrase, reason, fromMemory}`.
   - The view model keeps it as `_pendingNudge` (cleared on the next question or after 2 minutes).
   - The next `AnswerRequest` gets `Preceding = _pendingNudge`. The pipeline inserts it as an assistant message before the question in every payload (`ChatPayloads.WithTurns` gains an optional preceding assistant line), and the memory context uses it.
6. **Settings and toggle.**
   - **Shared on/off option:** `UserPreferences.Nudges` (default true), not per person.
   - **Timings and phrases:** `.env` settings `NUDGE_STARTUP_SECONDS`, `NUDGE_STARTUP_COUNT`, `NUDGE_SILENCE_MINUTES`, `NUDGE_SILENCE_COUNT`, `NUDGE_PROMPT` and `NUDGE_FALLBACK_TEXT`, in a new catalog group « Relances », shown in the Assistant view (`IsAssistantGroup`) under the toggle. `ABOUT_USER_PROMPT` goes in « Prompts et phrases ».
   - **Centre toggle:** in the row of « Arrêter » and « Pause », a `ToggleButton` styled like « Pause », labelled « RELANCES » with on/off states and a tooltip saying when the next one comes. It binds to `NudgesEnabled`.
   - **Assistant view:** the same option as a checkbox in its « Relances » section.
7. **Control.**
   - `set_options nudges`, tool `nudge` (calls the view model's `NudgeNow("agent")`, which returns the refusal reason), event `nudged`, and state `nudges` with `nextNudgeSeconds`.
   - `ControlCoverage` maps `Nudges` and the `ToggleNudges` command.

8. **Only the relay model gets memories** (found during implementation). The proxy keeps Gemma (`gemma-audio`) out of Mem0 for speed, so:
   - The relance is written by `CONTINUE_MODEL` (with `CONTINUE_REASONING_EFFORT`). Without a relay model it is a general invitation.
   - For a question about the user with the relay, the Gemma opener gets `AboutUserOpener`: a short lead-in only (« Voyons ce que je sais de toi. »), never a fact, never « I don't know ». The continuation gets `ABOUT_USER_PROMPT`.
   - Without the relay, Gemma answers alone, with no memory, and `ABOUT_USER_PROMPT` makes it say it does not know yet.

## Risks / Trade-offs

- **Annoyance.** Mitigated by the limits (3 relances at launch, 2 in silence), the centre toggle, and staying quiet whenever anything happens.
- **Echo or self-hearing.** A spoken relance may trigger hands-free detection on loudspeakers. The existing echo gate covers the assistant's voice, and a relance is spoken like any answer.
- **Profile size.** 30 notes (~2,500 chars, ~700 tokens) are added only for questions about the user, so the latency is paid only there.
- **The regex misses or over-matches.**
  - A miss falls back to today's search.
  - An over-match only adds notes.
  - Covered by Core tests with real phrasings from the logs (« Quel genre de projet est-ce que j'aime ? », « Quelle est mon nom. »).
- **Stray assistant words stored.** The extraction model could still store words from the context.
  - The rules and a live check (« Tu aimes le jardinage ? » → « Pas vraiment. » stores nothing about liking gardening) cover it.
  - The callback also drops a stored note whose text appears verbatim in the context and not in the user text.
- **`get_all` API differences across mem0 versions.** Guarded by try/except, with a warning, falling back to no profile.
