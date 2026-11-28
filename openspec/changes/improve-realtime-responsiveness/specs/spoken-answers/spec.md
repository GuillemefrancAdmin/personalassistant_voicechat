# spoken-answers delta

## ADDED Requirements

### Requirement: Réactivité choice
A « Réactivité » choice (Rapide, Équilibré, Qualité) SHALL be offered in Répondre mode and remembered between runs, defaulting to Équilibré. It SHALL control how eager the answer pipeline is for speed: Rapide allows a smaller/faster continuation route than `CONTINUE_MODEL`; Équilibré keeps today's models; Qualité never starts the continuation before the opener is final. Changing it mid-answer SHALL apply from the next answer.

#### Scenario: Default is balanced
- **WHEN** the app starts with no saved Réactivité
- **THEN** the choice reads Équilibré and answers use `CONTINUE_MODEL` as before

#### Scenario: Rapide keeps answering when the fast route is missing
- **WHEN** Réactivité is Rapide and the configured fast continuation route fails or is not set
- **THEN** the continuation falls back to `CONTINUE_MODEL` and the answer completes normally

### Requirement: Speculative continuation
When Réactivité is Équilibré or Rapide and relay applies, the app SHALL open the continuation request as soon as the question text is ready, in parallel with Gemma's opener stream, and the opener's final text SHALL be part of what the continuation completes. A speculative stream that must be discarded SHALL produce no answer text. The stats SHALL record `continueOpenMs` alongside `continueFirstTokenMs`.

#### Scenario: Continuation overlaps the opener
- **WHEN** relay answers with Équilibré and Gemma's opener takes 400 ms while the continuation's first token arrives 2 s after its request opened
- **THEN** the first continuation word is available within about 1.6 s of the opener finishing, and `continueOpenMs` is non-null

#### Scenario: Cut opener discards the speculation
- **WHEN** the opener reaches `RELAY_MAX_WORDS` and is cut mid-sentence
- **THEN** the speculative continuation stream is closed, no discarded text appears in the answer, and the continuation restarts with the final opener text

#### Scenario: Search path after speculation
- **WHEN** a web search is confirmed after the speculative continuation was opened
- **THEN** the speculative stream is discarded and the search continuation runs as today

#### Scenario: Newer question discards speculation
- **WHEN** a new question replaces the answer while a speculative continuation is open
- **THEN** the speculative stream is closed at once and only the newer answer is shown

## MODIFIED Requirements

### Requirement: Relay continuation
After a non-empty opening, the app SHALL stream the continuation from `CONTINUE_MODEL` (or, when Réactivité is Rapide, from the configured fast continuation route falling back to `CONTINUE_MODEL`), sending `reasoning_effort` when one is configured. The request MAY have been opened before the opening was final (see Speculative continuation). It SHALL strip `*` and `#` and remove the `[FIN]` marker, even when it is split across tokens. The continuation SHALL start with a single space, and the stats SHALL record whether a continuation was produced.

#### Scenario: Continuation appended
- **WHEN** the opening is "Les araignées, voilà un sujet fascinant." and the continuation model streams "**Elles** ont huit pattes.[FI" then "N]"
- **THEN** the answer reads "Les araignées, voilà un sujet fascinant. Elles ont huit pattes." and `continued` is true

#### Scenario: Continuation model fails
- **WHEN** the continuation request returns a non-200 status
- **THEN** the answer ends with the opening and `continued` is false
