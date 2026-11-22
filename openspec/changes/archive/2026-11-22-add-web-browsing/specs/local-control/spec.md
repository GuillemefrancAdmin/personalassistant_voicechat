# Spec Delta

## ADDED Requirements

### Requirement: Web browsing of an answer
An agent SHALL be able to read and change « Lire les pages web » through the option `browse_pages` of `set_options`, with the same effect and memory as the checkbox, and `get_state` SHALL report it and whether the browser is available. A `page_opened` event SHALL give the answer's id and each page's title and address as it is read, and `page_failed` its address and reason. The result of a question the agent waited for SHALL list the pages read.

#### Scenario: Turn browsing off
- **WHEN** an agent sets `browse_pages` to false
- **THEN** the checkbox is unchecked, `get_state` reports it off, and it is still off after a restart

#### Scenario: Follow the pages
- **WHEN** an agent asks a question with wait whose confirmed search reads two pages
- **THEN** it receives two `page_opened` events before the completion, and the result lists both pages
