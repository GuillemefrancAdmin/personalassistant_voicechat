## ADDED Requirements

### Requirement: Scheduled tasks through the control point
An agent SHALL be able to list the tasks (`list_tasks`), create an instruction task (`create_task`), change a task
(`update_task`: name, instruction, schedule, person, on), delete one (`delete_task`, needing `confirm: true`, refused for
the memory check), run one now (`run_task`), and read the recent runs with their results (`get_task_runs`), on the same
code path as the « Tâches » view.

#### Scenario: Agent creates and runs a task
- **WHEN** an agent calls `create_task` with the instruction « Quelle heure est-il à Tokyo ? », daily at 9 h, for nobody,
  then `run_task` with its id
- **THEN** `list_tasks` shows it with its next run at 9 h, and the events show `task_started` then `task_completed` with
  the answer

#### Scenario: Memory check cannot be deleted
- **WHEN** an agent calls `delete_task` with the memory check's id and `confirm: true`
- **THEN** the call is refused, naming the reason, and the task stays

### Requirement: Scheduled tasks setting, state and events
The « Tâches programmées » setting SHALL be the `set_options` option `scheduled_tasks`. `get_state` SHALL report the
setting, the number of tasks, the next due task and time, and the task running if any. Events SHALL report `task_started`,
`task_completed` (with its result) and `task_failed` (with its reason).

#### Scenario: Setting
- **WHEN** an agent calls `set_options` with `scheduled_tasks: false`
- **THEN** `get_state` reports the option off and no task runs

#### Scenario: Run followed by events
- **WHEN** a task runs
- **THEN** the events show `task_started`, then `task_completed` with its result or `task_failed` with its reason
