# spoken-answers Specification

## Purpose
Answers the user's spoken question (Répondre mode). It shows the transcribed question and then the streamed answer. The answer can come from Gemma alone or be relayed to a stronger model, and can use an expressive spoken style.

## Requirements

### Requirement: Two-step answer from text
When `ANSWER_FROM_TEXT` is on (the default), the app SHALL first transcribe the question with the transcription prompt in a non-streaming request, with `temperature` = `TRANSCRIBE_TEMPERATURE` (answer requests send no temperature). It SHALL then stream the answer from the configured model, with `ANSWER_TEXT_PROMPT` as the system message, the question text as the user message, and `max_tokens` 2000.

#### Scenario: Question then answer
- **WHEN** the user asks "Combien de pattes a une araignée ?" in Répondre mode
- **THEN** the question text is shown in the "Ta question" block before any answer token, and the answer is generated from that text

### Requirement: Fallback to answering from the audio
If the transcription of the question fails, or `ANSWER_FROM_TEXT` is off, the app SHALL stream the answer straight from the audio, using `ANSWER_PROMPT` and `max_tokens` 500. When `ANSWER_FROM_TEXT` is off, the question SHALL be transcribed in parallel and shown as soon as it is ready, even if answer tokens are already streaming. An answer without a question SHALL still be shown and kept.

#### Scenario: Transcription step fails
- **WHEN** the question transcription request fails with ANSWER_FROM_TEXT on
- **THEN** the answer is generated from the audio, the stats report `answer_from` = `audio`, and the history entry has the answer and no question

#### Scenario: Parallel question
- **WHEN** ANSWER_FROM_TEXT is off and the transcription finishes after three answer tokens
- **THEN** the question block appears while the answer keeps streaming

### Requirement: Expressive style
When reading aloud is on and "Expressions (rires, soupirs…)" is checked, the app SHALL append `EXPRESSIVE_PROMPT` to the answer prompt. That covers the text system prompt, the audio prompt and the relay continuation's system prompt. Expressive style SHALL NOT apply in Transcrire mode or when reading aloud is off.

#### Scenario: Expressive answer
- **WHEN** expressions and reading aloud are on and the user asks a question
- **THEN** the answer prompt includes the expressive instructions, so the answer may contain tags like `[laughter]`

### Requirement: Sound tags hidden on screen
The answer shown on screen and kept in the history SHALL NOT contain Voice Studio sound tags (`[laughter]`, `[sigh]`, `[confirmation-*]`, `[question-*]`, `[surprise-*]`, `[dissatisfaction-*]`, in any case) or the space before them. The tags SHALL still be passed to speech synthesis.

#### Scenario: Tag removed from display
- **WHEN** the answer is "C'est drôle ! [laughter] Voilà."
- **THEN** the screen shows "C'est drôle ! Voilà." and the speech text keeps "[laughter]"

### Requirement: Relay opening by Gemma
When "Relais modèle avancé" is checked, the question was transcribed, and `CONTINUE_MODEL` is set, Gemma SHALL be asked for only a brief spoken reaction (`OPENER_PROMPT`, `max_tokens` 100) of at most 12 words, that may name the subject only with the user's own words and adds no fact, name, number, description or opinion about it. In any other case, relay SHALL be off for that answer.

#### Scenario: Relay off without continue model
- **WHEN** relay is checked but CONTINUE_MODEL is empty
- **THEN** the answer is generated normally and the stats report `relay` = false

#### Scenario: Unknown brand
- **WHEN** the question is « reconstiteur d'eau de marque Avalon. »
- **THEN** the opening says nothing about what Avalon makes, for example « Avalon, voyons ça. »

### Requirement: Relay opening length cap
If the relay opening runs past `RELAY_MAX_WORDS` words, the app SHALL stop Gemma at the end of the first sentence (`.`, `!`, `?` or `…` followed by whitespace) that ends past that word count. It SHALL record `opener_cut` = true.

#### Scenario: Rambling opener cut
- **WHEN** RELAY_MAX_WORDS is 25 and Gemma's opening reaches 27 words and then ends a sentence
- **THEN** the opening is kept up to that sentence end, Gemma's stream is closed, and `opener_cut` is true

### Requirement: Relay continuation
After a non-empty opening, the app SHALL stream the continuation from `CONTINUE_MODEL`, sending `reasoning_effort` when one is configured. It SHALL strip `*` and `#` and remove the `[FIN]` marker, even when it is split across tokens. The continuation SHALL start with a single space, and the stats SHALL record whether a continuation was produced.

#### Scenario: Continuation appended
- **WHEN** the opening is "Les araignées, voilà un sujet fascinant." and the continuation model streams "**Elles** ont huit pattes.[FI" then "N]"
- **THEN** the answer reads "Les araignées, voilà un sujet fascinant. Elles ont huit pattes." and `continued` is true

#### Scenario: Continuation model fails
- **WHEN** the continuation request returns a non-200 status
- **THEN** the answer ends with the opening and `continued` is false

### Requirement: Newer question replaces the current one
Submitting a new question while an answer is still being generated SHALL cancel the earlier answer's model requests. Only the newer answer SHALL be shown.

#### Scenario: Hands-free follow-up
- **WHEN** a second question is submitted while the first answer is still streaming
- **THEN** the first answer stops streaming and is not added to the history, and the second answer is shown

### Requirement: Continuation does not repeat the opening
If the continuation starts by repeating text already said (the opening, or `SEARCH_ACCEPTED_TEXT`), compared without case, punctuation or extra spaces, the repeated part SHALL be removed before it is shown or spoken. The continuation prompt SHALL tell the model never to build on the opening's content.

#### Scenario: Repeated search acknowledgement
- **WHEN** after « D'accord, je lance la recherche. » the continuation streams « D'accord, je lance la recherche. Ah, j'ai trouvé… »
- **THEN** the answer reads « D'accord, je lance la recherche. Ah, j'ai trouvé… » with the sentence once

### Requirement: Specifics are not guessed
The answer prompts SHALL tell the model that when it does not know a specific product, brand, local business, place or person, it says so plainly and asks for a detail or offers a web search, instead of describing it.

#### Scenario: Unknown product
- **WHEN** the user asks about « un réchaud 10 L d'eau de la marque Avalon » with web search off
- **THEN** the answer says it doesn't know this product and asks for a detail, without inventing its features
