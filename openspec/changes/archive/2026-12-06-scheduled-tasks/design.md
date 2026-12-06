## Context

- The app is a WPF tray app; timers run on the dispatcher (relances use a 1 s `DispatcherTimer` in
  `MainViewModel.Nudges.cs`). The tray icon can already show a balloon (`TrayIcon.Notify`).
- Conversations are saved per conversation folder (`ConversationStore`); each `SavedEntry` has `Time`, `Question`,
  `Answer`, `Speaker` (first name when recognised), `FromControl` and `Stats.Server` (`AnswerStats`), which since
  commit 6283859 carries `MemorySpeaker`: the exact memory store the answer used (profile id, `guest`, or null).
- The app reaches the memory only through LiteLLM (no Qdrant address or key in the app). The Mem0 hook decides the store
  from the key's account and `X-Mem0-Speaker`; it has no list / add / delete for clients today.
- Answers run through `AnswerPipeline.RunAsync(AnswerRequest)`, including typed questions (`QuestionText`), with the
  person's `Persona` and settings.

## Goals / Non-Goals

**Goals:** one scheduler for every kind of task; a memory check that is safe to run unattended; instruction tasks that
reuse the answer pipeline unchanged; every action reachable through the control point.

**Non-Goals:** waking the PC or starting the app when it is closed (Windows Task Scheduler); tasks that run code or
tools other than what an answer already uses; reviewing days other than the one due (no back-filling of past weeks);
cleaning notes from before the day checked.

## Decisions

### D1. Scheduler in the app, not Windows Task Scheduler
A `TaskPlanner` in Core computes due runs from the task list, the clock (`TimeProvider`, testable) and each task's
`LastScheduledFor`; the view model ticks it from a 30 s dispatcher timer and at start-up after the checks. Catch-up: for
each task, the latest scheduled time in `(LastScheduledFor, now]` is due once; earlier missed times are skipped.
*Alternative:* a Windows scheduled task launching the app. Rejected by the user (runs only while the app runs); also
needs installer and elevation work.

### D2. Quiet-time gate and one run at a time
A due task is queued; the runner starts it only when the view model reports quiet (no recording, generating, speaking,
replay, enrolment, onboarding) and holds a "task running" flag. A user question while a task runs is not blocked: the task
uses its own `LiteLlmClient` calls and never touches the speech queue until delivery. Spoken delivery waits for quiet too.

### D3. Task storage
`tasks.json` next to the preferences (`%LOCALAPPDATA%\PersonalAssistantVoiceChat\`), written atomically like the other
stores. Fields: `id` (GUID, `memory-check` for the built-in one), `name`, `kind` (`memory_check` | `instruction`),
`instruction`, `schedule` (`kind`: once | daily | weekdays | every_hours; `time`, `date`, `days`, `hours`), `person`
(profile id, `guest`, or null), `enabled`, `lastScheduledFor`, `lastRun` (`start`, `end`, `outcome`, `entry`). Unread
results are a list of entry references per person in the same file. An unreadable file falls back to the built-in task
only, and the bad file is set aside as `tasks.json.broken-<time>` like the other stores.

### D4. Memory maintenance through the proxy with `mock_response`
New request header `X-Mem0-Maintain: list | add | delete` on a chat completion to `CONTINUE_MODEL` (the key already
allowed for it). The Mem0 pre-call hook, for an opted-in key, resolves the store exactly as for reads (`memory_scope`),
performs the operation (`get_all`, `add(..., infer=False)`, `get` + ownership check + `delete`), and sets
`data["mock_response"]` to a JSON string so LiteLLM returns it without calling a model; it also marks the request
read-only so the logging hook stores nothing. Body: the user message carries the JSON argument (`{"text": …}` or
`{"id": …}`). *Alternatives:* a custom HTTP route (LiteLLM pass-through auth needs Enterprise); giving the app a Qdrant key
(breaks « everything through LiteLLM » and the tenant rule).

### D5. Memory check algorithm
1. Collect the day's exchanges from all conversations except « Tâches »: `Kind == exchange`, `Time` within the local day,
   not `FromControl`, with a question. Group by store: `Stats.Server.MemorySpeaker`; for older entries without it, the account store (null).
2. Per store with exchanges: `list` its notes; split into today's notes and older ones.
3. One relay-model call per store (JSON mode, `reasoning_effort: none`, temperature 0): input = the person's questions
   (with the assistant's preceding sentence as context, like `X-Mem0-Context`), today's notes with ids, older notes as
   text. Output `{"add": [fact…], "remove": [{"id", "reason"}], "comment": …}`. The prompt reuses the proxy's extraction
   rules (lasting facts about the person, standalone wording, never the assistant's words, never question logs).
4. Guards in code, not trusted to the model: `remove` ids must be among today's notes; at most 20 changes per store; an
   added fact equal (case/punctuation-insensitive, without a leading « The user ») to an existing note is dropped.
5. Apply with `add` / `delete`; the report lists per person what was added and removed (French text written by the app
   from the results, not by the model).

### D6. Instruction tasks reuse the answer pipeline
An instruction task builds an `AnswerRequest` with `QuestionText = instruction`, `Mode = Answer`, `Relay`/`WebSearch`/
`BrowsePages`/`Notebooks` from the task person's settings, `AutoSearch = true` (no confirmation), no history, the
person's `Persona`, and a new flag `StoreNothing` that adds `X-Mem0-Readonly: 1` to the memory headers. Text only
(`speak: false`); spoken delivery is a separate step (D7).

### D7. Results and delivery
The runner appends the exchange to the « Tâches » conversation (created on first use, found by a fixed id
`tasks`), then: tray notification; if present (window shown, not asleep, quiet, reading aloud on) speak the result in
the person's voice and mark it read; else add it to the person's unread list. On the next question by that person (or any
person for a task for nobody), the pipeline gets a `Preamble` sentence (« Cette nuit, j'ai vérifié ta mémoire : … ») said
before the answer, then the unread list is cleared.

### D8. Creating a task by voice
Gemma's existing one-line decision step (as for notebooks) gets a `TÂCHE` outcome when the question asks for something at
a time or on a schedule. A small relay-model call then turns the sentence into `{name, instruction, schedule}` JSON; the
app repeats it (« Je programme "Résumé de ma journée", chaque soir à 22 h. D'accord ? ») and keeps a pending task, like a
pending search, confirmed by the same « oui / non » classifier.

## Risks / Trade-offs

- The model may propose a wrong « missing fact » → mitigated by the 20-change cap, today-only removals, the report, and
  the backup-free nature of adds (an add is easy to remove). Accepted: the user chose fix-and-report.
- A long review at 23:30 can take Qwen4 for ~10–30 s per person; a question asked meanwhile may wait one model call. The
  quiet gate starts the review only when idle.
- Exchanges saved before 0.2.1 have no `MemorySpeaker`; they count as the account store.
- `mock_response` handling depends on LiteLLM; the proxy test scenario guards it after upgrades.
- Voice creation can misread a schedule; the confirmation step and the « Tâches » view make it visible and editable.

## Migration Plan

New file `tasks.json` created with the built-in memory check on first start; nothing else migrates. Rollback: turn off
« Tâches programmées », or delete `tasks.json`. The proxy header is ignored by older proxies (the app then reports the
check as failed: memory unreachable).

## Open Questions

None blocking. Defaults chosen: check at 23:30, at most 20 changes per person, unread results mentioned once.
