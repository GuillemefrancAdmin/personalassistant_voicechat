# Spec Delta

## ADDED Requirements

### Requirement: Long-term memory of an answer
An agent SHALL be able to read and change « Citer la mémoire » through the option `cite_memory` of `set_options`, reported in `get_state`, with the same effect and memory as the checkbox. When an answer's memories arrive, a `memories` event SHALL give the answer's id and each memory's tag and text. The completion event and the result of a question the agent waited for SHALL list each memory with its tag, text and whether the answer cites it.

#### Scenario: Turn citations off
- **WHEN** an agent sets `cite_memory` to false
- **THEN** the checkbox in Réglages is unchecked, `get_state` reports it off, and it is still off after a restart

#### Scenario: Waited answer with memories
- **WHEN** an agent asks a question with wait, and the answer used two memories and cites `M1`
- **THEN** the result lists M1 as cited and M2 as not cited, with their texts

#### Scenario: Follow the memories
- **WHEN** an agent reads the events while an answer that uses memories streams
- **THEN** it receives a `memories` event with the answer's id and the tagged memories before the completion
