## Why

The assistant only acts when someone speaks to it or at launch. The user wants it to wake up on a schedule and do work on
its own. The first job: every evening, reread the day's conversations and check that the long-term memory kept what each
person said, correctly and in the right person's store. Tests on 2026-12-06 showed this is needed: the extraction once
missed « Mon chien s'appelle Pistache », and noise had to be cleaned by hand (871 notes down to 37). The same mechanism
should then run any instruction the user gives it (« Chaque matin à 7 h, donne-moi la météo »).

## What Changes

- **Scheduled tasks**: a list of tasks the app runs on its own while it is running (window open or in the notification
  area). Each task has a name, a schedule (once, daily at a time, on chosen weekdays, or every N hours), whom it is for (a
  recognised person, the guest, or nobody), and whether it is on. A run missed while the app was closed happens once at
  the next start. A task waits while the user is talking, an answer is being produced or spoken, and runs once the app is
  quiet.
- **Built-in task « Vérifier la mémoire »**, on by default every day at 23:30: for each person who spoke that day
  (recognised people, the shared guest), reread that day's exchanges, compare with the notes in that person's memory,
  add the facts that were missed, and remove that day's notes that are noise (question logs, the assistant's own words,
  copies) or that do not match what was said. Every change is listed in its report. It never deletes a note from an
  earlier day.
- **Instruction tasks**: a task can be a sentence the user wrote (« Résume-moi les nouvelles du Québec »). At run time it
  is answered like a typed question from that person, by the relay model with memory, web search and notebooks, and
  stores nothing in the memory.
- **Results**: each run is saved as an exchange in a dedicated « Tâches » conversation; a Windows notification gives its
  first line; it is said aloud at once when someone is there (window shown, not asleep, nobody talking, reading aloud on);
  otherwise the assistant mentions the unread results the next time that person speaks to it.
- **Managing tasks**: a « Tâches » view in Outils lists the tasks with their next and last run; the user can add, edit,
  turn off, delete and « Lancer maintenant ». A task can also be created by voice (« Chaque soir à 22 h, fais-moi le
  résumé de ma journée »): the assistant repeats the schedule and creates it after « oui ». A « Tâches programmées »
  setting turns every task off.
- **Memory maintenance through the proxy**: the Mem0 hook answers three requests itself, scoped like any memory request
  to the key's account and the `X-Mem0-Speaker` person: list a person's notes, add a fact as given (no extraction), delete
  a note by id. The app never talks to Qdrant.
- **Control point**: tools to list, create, update, delete and run tasks and read their runs; the setting in
  `set_options`; events when a task starts, ends or fails; tasks in `get_state`.

## Capabilities

### New Capabilities
- `scheduled-tasks`: the task list, schedules and catch-up, quiet-time running, the memory check, instruction tasks,
  results and their delivery, creating a task by voice, the « Tâches » view and setting.

### Modified Capabilities
- `memory-sources`: maintenance requests (list, add as given, delete by id) answered by the proxy for one person's store.
- `local-control`: tools, option, events and state for scheduled tasks.

## Impact

- Core: a `Tasks` area (task model and store, schedule computation, runner, memory review), `MemoryHeaders`
  maintenance requests, prompts for the review and for recognising a task asked by voice.
- App: scheduler timer in the view model, « Tâches » view in Outils, « Tâches » conversation, tray notification, greeting
  mention, settings and remembered task file (`tasks.json` next to the preferences).
- Control: `ControlTools`, `IAssistantController`, `AssistantControlAdapter`, `ControlCoverage`, contracts, events.
- Proxy (outside this repo, `D:\Github\memory\mem0\litellm`): `mem0_guard_callback.py` maintenance header, answered with
  LiteLLM's `mock_response` so no model is called; `test_stack.py` scenario; `deploy/litellm/README.md`.
- Load: the review calls the relay model (Qwen4) once per person who spoke that day, at night when nobody is waiting.
