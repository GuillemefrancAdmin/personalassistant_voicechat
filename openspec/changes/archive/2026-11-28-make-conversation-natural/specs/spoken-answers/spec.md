# spoken-answers delta

## MODIFIED Requirements

### Requirement: Fallback to answering from the audio
If the transcription of the question fails, or `ANSWER_FROM_TEXT` is off, the app SHALL stream the answer straight from the audio, using `ANSWER_PROMPT` and `max_tokens` 500. When `ANSWER_FROM_TEXT` is off, the question SHALL be transcribed in parallel and shown as soon as it is ready, even if answer tokens are already streaming. An answer without a question SHALL still be shown and kept. A hands-free recording that started while the assistant was speaking SHALL NOT be answered from the audio; when its transcript is empty or fails, it is dropped (see voice-capture, Echo recordings dropped).

#### Scenario: Transcription step fails
- **WHEN** the question transcription request fails with ANSWER_FROM_TEXT on
- **THEN** the answer is generated from the audio, the stats report `answer_from` = `audio`, and the history entry has the answer and no question

#### Scenario: Parallel question
- **WHEN** ANSWER_FROM_TEXT is off and the transcription finishes after three answer tokens
- **THEN** the question block appears while the answer keeps streaming

#### Scenario: Barge-in never answered from the audio
- **WHEN** a recording made over the assistant's voice gets an empty transcript
- **THEN** no answer is generated from its audio

### Requirement: Relay opening by Gemma
When "Relais modèle avancé" is checked, the question was transcribed, and `CONTINUE_MODEL` is set, Gemma SHALL be asked for only a brief spoken reaction (`OPENER_PROMPT`, `max_tokens` 100) of at most 12 words, that may name the subject only with the user's own words and adds no fact, name, number, description or opinion about it. The request SHALL list the last three openings of the session as wording not to reuse. In any other case, relay SHALL be off for that answer.

#### Scenario: Relay off without continue model
- **WHEN** relay is checked but CONTINUE_MODEL is empty
- **THEN** the answer is generated normally and the stats report `relay` = false

#### Scenario: Unknown brand
- **WHEN** the question is « reconstiteur d'eau de marque Avalon. »
- **THEN** the opening says nothing about what Avalon makes, for example « Avalon, voyons ça. »

#### Scenario: Openings vary
- **WHEN** the last openings were « Le téléphone, bonne question. » and « Mars, bonne question. »
- **THEN** the next opener request names them as wording not to reuse, and the next opening does not contain « bonne question »

## ADDED Requirements

### Requirement: Spoken-length answers
The answer prompts (direct, relay continuation and speculative continuation) SHALL ask for a spoken turn: two to four sentences for a simple or conversational question, ending naturally (just stopping once the question is answered: no habitual offer to say more or question for the user, and no summary). Long content the user asks for (a story, a detailed explanation) SHALL still be written in full.

#### Scenario: Simple question
- **WHEN** the user asks « Combien de lunes a Mars ? »
- **THEN** the answer is at most four sentences

#### Scenario: Answers do not all end the same way
- **WHEN** five simple questions are answered in a row
- **THEN** at most two of the answers end with an offer to say more or a question for the user

#### Scenario: Story requested
- **WHEN** the user asks « Raconte-moi une histoire de pirates »
- **THEN** the story is told in full, not shortened to four sentences

### Requirement: Clear questions answered, not questioned back
The continuation prompts SHALL tell the model to answer a clear question directly and never ask the user what to develop or say it is unsure what they want; it MAY ask for a detail only when the question names something it doesn't know (see Specifics are not guessed).

#### Scenario: Clear factual question
- **WHEN** the user asks « Combien de lunes a la planète Mars ? »
- **THEN** the answer does not contain « je ne suis pas sûre de comprendre » or a request for what to develop
