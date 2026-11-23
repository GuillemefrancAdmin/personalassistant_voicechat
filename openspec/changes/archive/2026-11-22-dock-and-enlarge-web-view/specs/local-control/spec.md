## ADDED Requirements

### Requirement: Enlarge the web view
The tool `expand_web_view` SHALL enlarge the web view to the window (`expanded=true`) or put it back (`expanded=false`), exactly as its ⛶ button, and SHALL be refused when no page is shown. `get_state` SHALL report whether the web view is enlarged.

#### Scenario: Enlarge for a look
- **WHEN** an agent calls `expand_web_view` with `expanded=true` while a page is shown
- **THEN** the page fills the window and `get_state` reports the web view as expanded

#### Scenario: No page
- **WHEN** an agent calls `expand_web_view` while no page is shown
- **THEN** the request is refused with « No page is shown in the web view. »
