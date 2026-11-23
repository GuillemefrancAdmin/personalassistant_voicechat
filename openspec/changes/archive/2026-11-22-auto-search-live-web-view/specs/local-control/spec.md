## ADDED Requirements

### Requirement: Automatic search option
An agent SHALL be able to read and change « Recherche automatique » through the `set_options` option `auto_search`, with the same effect and memory as the checkbox, and `get_state` SHALL report it. The completion of an answer SHALL report whether its search ran automatically.

#### Scenario: Turn automatic search off
- **WHEN** an agent sets `auto_search` to false
- **THEN** the checkbox is unchecked, `get_state` reports it off, the next decided search is proposed instead of run, and it is still off after a restart

#### Scenario: Automatic search followed
- **WHEN** an agent asks « Quels films au cinéma Opéra de Jonquière ce soir ? » with wait while `auto_search` is on
- **THEN** it receives `search_started` without `search_proposed`, and the result lists the pages read and stats marking the search as automatic

### Requirement: Web view option and state
An agent SHALL be able to read and change « Afficher la page web » through the `set_options` option `show_web_view`, with the same effect and memory as the checkbox. `get_state` SHALL report the option and the panel: whether it is shown, and the title and address of its page. The events `web_view_shown` (with title and address, when the panel appears or changes page) and `web_view_hidden` SHALL follow the panel.

#### Scenario: Turn the panel off
- **WHEN** an agent sets `show_web_view` to false
- **THEN** the checkbox is unchecked, later browsing shows no panel, and it is still off after a restart

### Requirement: See and close the web view
The tool `get_web_view` SHALL return the picture the panel currently shows (JPEG) with its title and address, or say that no page is shown. The tool `hide_web_view` SHALL close the panel exactly as its × button.

#### Scenario: See what the assistant reads
- **WHEN** an agent calls `get_web_view` while the panel shows the cinema's page
- **THEN** it receives the page's current picture, « Cinéma Opéra — Jonquière » and its address

#### Scenario: Close the panel
- **WHEN** an agent calls `hide_web_view` while the panel is shown
- **THEN** the panel disappears in the window, a `web_view_hidden` event follows, and `get_state` reports it hidden

#### Scenario: Nothing shown
- **WHEN** an agent calls `get_web_view` while no panel is shown
- **THEN** it is told that no page is shown, with no picture
