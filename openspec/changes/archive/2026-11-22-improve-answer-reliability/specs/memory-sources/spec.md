# Spec Delta

## ADDED Requirements

### Requirement: Only relevant memories
The proxy SHALL give the model only memories scoring at least `MEM0_THRESHOLD` (default 0.66) and no more than 0.08 below the best-scoring one, at most `MEM0_TOP_K`. When none qualifies, no memory SHALL be given and no memory header returned.

#### Scenario: Unrelated memories dropped
- **WHEN** the question is « Combien de pattes a une araignée ? » and the closest memories are about Ottawa's history, scoring about 0.62
- **THEN** no Ottawa memory is given to the model

### Requirement: Memories given as dated past notes
Each memory SHALL be given to the model with the date it was stored, under a header saying they are notes from past conversations, to use only when directly relevant, never as current information (weather, times, prices, availability), and never against the question or search results.

#### Scenario: Old temperature
- **WHEN** a memory from 20 November says the temperature in Jonquière was 10.7 °C and the user asks the current temperature on 22 November
- **THEN** the answer does not give 10.7 °C as the current temperature

### Requirement: Memories about the user, from the user
New memories SHALL be extracted from the user's message only, not from the assistant's answer.

#### Scenario: Assistant's answer not stored
- **WHEN** the assistant answers a question with a long explanation about Ottawa's history
- **THEN** no memory is stored from that explanation
