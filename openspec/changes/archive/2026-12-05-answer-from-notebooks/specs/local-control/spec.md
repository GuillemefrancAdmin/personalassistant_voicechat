# Spec Delta

## ADDED Requirements

### Requirement: Notebooks option and state
An agent SHALL be able to read and change « Carnets NotebookLM » through the `set_options` option `notebooks`, with the same effect and memory as the checkbox. `get_state` SHALL report the option, whether notebook answers are available (with the reason when not), and the notebook titles currently known.

#### Scenario: Turn notebooks off
- **WHEN** an agent sets `notebooks` to false
- **THEN** the checkbox is unchecked, `get_state` reports it off, the next question about a notebook gets no notebook decision, and it is still off after a restart

#### Scenario: Read the notebooks
- **WHEN** an agent calls `get_state` while the proxy offers two notebooks
- **THEN** the state reports `notebooks` on, available, and both titles

### Requirement: Follow a notebook answer
Events SHALL let an agent follow a notebook answer, each with the answer's id. `notebook_started` gives the notebook and question. `notebook_wait` fires on each wait line. `notebook_asked_which` and `notebook_not_found` give the titles. `notebook_failed` gives the reason: `timeout`, `stopped` or `error`. `notebook_created` gives a created notebook's id, title and address. The result of a question the agent waited for SHALL give the notebook, the sources cited and the notebooks created.

#### Scenario: Follow the wait
- **WHEN** an agent asks « Qu'est-ce que dit mon carnet sur la gestion de projet à propos des risques ? » with wait, and the notebook takes 30 s
- **THEN** it receives `notebook_started` and one `notebook_wait` before the completion, and the result names the notebook and its sources

#### Scenario: Stopped by the agent
- **WHEN** an agent calls `stop` during a notebook wait
- **THEN** it receives `notebook_failed` with reason `stopped`, and the next `ask_text` is answered normally

#### Scenario: Notebook created
- **WHEN** an agent asks « Crée un carnet pour mon plan de rénovation » with wait, and the proxy reports the new notebook
- **THEN** it receives `notebook_created` with the id, title and address before the completion, and the result lists the notebook

### Requirement: Open a notebook
An agent SHALL be able to open a notebook with the `open_notebook` tool, by its id or title. The tool SHALL take the same path as clicking the notebook's line: Chrome, else the default browser, NotebookLM addresses only. An unknown id or title SHALL return an error naming the known notebooks.

#### Scenario: Open by title
- **WHEN** an agent calls `open_notebook` with the title « Plan de rénovation »
- **THEN** Chrome opens that notebook's page, as a click on its line would

#### Scenario: Unknown notebook
- **WHEN** an agent calls `open_notebook` with « Cuisine », which is no notebook
- **THEN** the tool returns an error listing the notebook titles, and nothing opens
