## 1. Proxy memory maintenance

- [x] 1.1 `X-Mem0-Maintain: list | add | delete` in `mem0_guard_callback.py`: store from `memory_scope`, ownership check on delete, `mock_response` JSON, read-only (nothing stored)
- [x] 1.2 `test_stack.py` scenario `memory_maintain`: list, add as given, delete, another store's id refused, answered by the proxy itself
- [x] 1.3 `deploy/litellm/README.md`: the maintenance header and its JSON

## 2. Core: tasks and schedules

- [x] 2.1 Task model, schedule kinds (once, daily, weekdays, every N hours) and next-run computation with `TimeProvider`
- [x] 2.2 `TaskStore` (`tasks.json`, atomic write, `.bad` fallback, built-in memory check created on first load, unread results)
- [x] 2.3 `TaskPlanner` (named so to not clash with `System.Threading.Tasks.TaskScheduler`): due runs with single catch-up, never twice for one scheduled time, one run at a time
- [x] 2.4 Core tests: schedules, catch-up after closed app, « once » turns off, store round-trip and bad file

## 3. Core: memory check and instruction tasks

- [x] 3.1 `MemoryMaintenanceClient` (list / add / delete through LiteLLM with the speaker header)
- [x] 3.2 Day collection: exchanges of the local day grouped by `MemorySpeaker` (null: the account store), excluding control-point questions and the « Tâches » conversation
- [x] 3.3 Review prompt and JSON parsing; code guards (today-only removals, 20-change cap, duplicate adds dropped); French report
- [x] 3.4 Instruction task: `AnswerRequest` with the person's settings, automatic search, no history, `StoreNothing` (`X-Mem0-Readonly`)
- [x] 3.5 Core tests with fake HTTP: missed fact added, noise removed, old note kept, nobody spoke (no call), memory unreachable (no change), instruction stores nothing

## 4. App

- [x] 4.1 Scheduler timer and quiet gate in the view model; run at start-up after the checks
- [x] 4.2 « Tâches » conversation, tray notification, spoken delivery when present, unread results said before the next answer
- [x] 4.3 « Tâches » view in Outils: list with next/last run, add/edit instruction task, on/off, delete with confirmation, « Lancer maintenant », open last result
- [x] 4.4 « Tâches programmées » option in Réglages (remembered, shared)
- [x] 4.5 Voice creation: Gemma decision outcome, schedule extraction call, repeat and pending confirmation with « oui / non »
- [x] 4.6 French strings in `Strings.resx`

## 5. Control point

- [x] 5.1 `IAssistantController` + `AssistantControlAdapter`: list, create, update, delete (confirm, memory check refused), run, runs; same code path as the view
- [x] 5.2 `ControlTools`: `list_tasks`, `create_task`, `update_task`, `delete_task`, `run_task`, `get_task_runs`; `scheduled_tasks` in `set_options` and `OptionNames`
- [x] 5.3 `get_state` fields and events `task_started`, `task_completed`, `task_failed`
- [x] 5.4 `ControlCoverage` entries for every new command and the setting; Core.Tests against `FakeController`

## 6. Check

- [x] 6.1 Release build with warnings as errors, Core and App tests pass (including `ControlCoverageTests`)
- [x] 6.2 Live check through the control MCP: create and run an instruction task; run the memory check on a test day with a seeded missed fact and a noise note on a throw-away store; results in « Tâches », notification, unread mention at the next question; clean up
