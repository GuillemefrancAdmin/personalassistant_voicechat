# Spec Delta

## ADDED Requirements

### Requirement: Assistant name sent to the proxy
Every chat request to the LiteLLM proxy SHALL carry the header `X-Assistant-Name` with the active person's assistant name, percent-encoded UTF-8, read when the request is sent. A blank name SHALL send no header.

#### Scenario: Accented name
- **WHEN** the active person named the assistant « Hélène » and asks a question
- **THEN** the request carries `X-Assistant-Name: H%C3%A9l%C3%A8ne`

#### Scenario: Renamed assistant
- **WHEN** the assistant is renamed « Georges » between two questions
- **THEN** the second request carries `X-Assistant-Name: Georges`
