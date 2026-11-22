# memory-sources Specification

## Purpose
Shows, for each answer, which long-term memories the LiteLLM proxy's Mem0 hook gave the model, and which sentences
rely on them, so the user can tell remembered facts from the model's own answer.

## Requirements

### Requirement: Memories reported by the proxy
When the proxy adds long-term memories to an answer request, its response SHALL carry the header `x-mem0-count` (the number of memories) and the header `x-mem0-memories`: base64 of a UTF-8 JSON list whose items have a `tag` (`M1`, `M2`… in the order given to the model) and a `memory` (the text). This SHALL hold for streamed and non-streamed answers. A response without memories SHALL carry neither header.

#### Scenario: Streamed answer with memories
- **WHEN** an opted-in key streams an answer from a model group that receives memories and three memories match
- **THEN** the response headers say `x-mem0-count: 3` and `x-mem0-memories` decodes to three tagged memories

#### Scenario: No memories
- **WHEN** no memory matches the question, or the model group is one the hook skips
- **THEN** the response has no `x-mem0-*` header

### Requirement: Citation tags on request
When a request carries the header `X-Mem0-Cite: 1`, the proxy SHALL give the memories to the model with their tags (`[M1] …`) and ask it to end each sentence that relies on a memory with that memory's tag, and to add no tag otherwise. Without that header, the memories SHALL be given as before, untagged. The tags SHALL be removed from the answer before new memories are extracted from it.

#### Scenario: Cited answer
- **WHEN** the app asks « Quand commence l'école de ma fille ? » with citations on, and a memory says the school year starts on September 3
- **THEN** the sentence giving the date ends with that memory's tag, for example `[M2]`

#### Scenario: Other clients
- **WHEN** another client of the proxy sends a request without `X-Mem0-Cite`
- **THEN** its answer has no tags, as before this change

### Requirement: Memories shown with the answer
When an answer request returns memories, the history entry of that answer SHALL show a « Mémoire » block listing each memory with its tag. A memory whose tag appears in the answer SHALL be marked « cité ». The answer text SHALL keep its tags on screen. An answer without memories SHALL show no such block. The memories SHALL be saved with the entry and shown again when its conversation is reopened.

#### Scenario: Answer from memory
- **WHEN** an answer used two memories and cites `[M1]`
- **THEN** its entry shows the answer with `[M1]`, then « Mémoire » with M1 marked « cité » and M2 without the mark

#### Scenario: Reopened conversation
- **WHEN** the user reopens a conversation whose answer used memories
- **THEN** the entry shows the same « Mémoire » block

### Requirement: Tags never spoken nor sent back
Memory tags SHALL NOT be read aloud. They SHALL be removed from the answer's text in the conversation turns sent back to the model as context.

#### Scenario: Spoken answer
- **WHEN** an answer containing `[M1]` is read aloud
- **THEN** the voice does not say the tag

#### Scenario: Next question in a conversation
- **WHEN** the next question of a conversation is sent with the previous turn as context
- **THEN** that turn's answer has no memory tag

### Requirement: Citation option
Réglages SHALL offer « Citer la mémoire » (default on), remembered between runs. When it is on, the app's answer requests SHALL ask the proxy for citation tags. When it is off, they SHALL NOT, and the memories SHALL still be listed under the answer, none marked « cité ».

#### Scenario: Turned off
- **WHEN** the user turns « Citer la mémoire » off and asks a question that matches memories
- **THEN** the answer has no tags and the « Mémoire » block still lists the memories, and the option is still off after a restart

### Requirement: Memories found from the question
When an answer request names the user's question in the header `X-Mem0-Query` (base64 of UTF-8), the proxy SHALL search the long-term memories with it and store it as the user's turn, instead of the last user message; a missing or undecodable header SHALL leave the last user message in use. The app SHALL name its question on every answer stream made from the question's text, including the relay continuation.

#### Scenario: Relay continuation
- **WHEN** the app's relay continuation is sent for « Quel temps fera-t-il à Jonquière ce week-end ? »
- **THEN** the memories are searched with that question, not with the instruction to continue, and no memory about continuing an answer is stored

#### Scenario: Other clients
- **WHEN** a client sends no `X-Mem0-Query`
- **THEN** memories are searched and stored from the last user message, as before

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
