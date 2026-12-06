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

### Requirement: Relay opening length cap
If the relay opening runs past `RELAY_MAX_WORDS` words, the app SHALL stop Gemma at the end of the first sentence (`.`, `!`, `?` or `…` followed by whitespace) that ends past that word count. It SHALL record `opener_cut` = true.

#### Scenario: Rambling opener cut
- **WHEN** RELAY_MAX_WORDS is 25 and Gemma's opening reaches 27 words and then ends a sentence
- **THEN** the opening is kept up to that sentence end, Gemma's stream is closed, and `opener_cut` is true

### Requirement: Relay continuation
After a non-empty opening, the app SHALL stream the continuation from `CONTINUE_MODEL` (or, when Réactivité is Rapide, from the configured fast continuation route falling back to `CONTINUE_MODEL`), sending `reasoning_effort` when one is configured. The request MAY have been opened before the opening was final (see Speculative continuation). It SHALL strip `*` and `#` and remove the `[FIN]` marker, even when it is split across tokens. The continuation SHALL start with a single space, and the stats SHALL record whether a continuation was produced.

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

#### Scenario: Cut opener keeps the speculation
- **WHEN** the opener reaches `RELAY_MAX_WORDS` and is cut at the end of a sentence
- **THEN** the speculative continuation is still used (no second relay request), and any text repeating the opener is dropped

#### Scenario: Search path after speculation
- **WHEN** a web search is confirmed after the speculative continuation was opened
- **THEN** the speculative stream is discarded and the search continuation runs as today

#### Scenario: Fast relay model keeps the serial order in Équilibré
- **WHEN** Réactivité is Équilibré and the median `continueFirstTokenMs` of `CONTINUE_MODEL`'s last 3 continuations is at most `RELAY_FAST_MS` (default 1500; 0 turns this off)
- **THEN** the next answer opens the continuation only once the opener is final, so the model continues the spoken opener instead of writing its own introduction, and the stats record `speculationSkipped` = true; Rapide still speculates

#### Scenario: Slow relay model brings the speculation back
- **WHEN** Réactivité is Équilibré and the relay model's recent first tokens rise above `RELAY_FAST_MS` (for example after it was swapped for a slower model)
- **THEN** the following answers open the continuation early again

#### Scenario: Newer question discards speculation
- **WHEN** a new question replaces the answer while a speculative continuation is open
- **THEN** the speculative stream is closed at once and only the newer answer is shown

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

### Requirement: The assistant knows its name
Every answer prompt (the opener from text or audio, the relay continuation and the speculative continuation) SHALL include the assistant identity prompt (`ASSISTANT_IDENTITY_PROMPT`), with {nom} replaced by the assistant's name: the active person's own name for it when they chose one, otherwise `ASSISTANT_NAME` (« Georges » by default). When the setting is empty, no sentence SHALL be added.

#### Scenario: Asked its name
- **WHEN** the user asks « Quel est ton nom ? »
- **THEN** the assistant answers that it is called Georges

#### Scenario: Renamed
- **WHEN** `ASSISTANT_NAME` is « Albert » and a question is answered with the relay
- **THEN** the opener's and the continuation's prompts both name Albert, and neither names Georges

#### Scenario: Named by the person
- **WHEN** Marie named her assistant Léa during her onboarding and asks a question with the relay
- **THEN** the opener's and the continuation's prompts both name Léa, and neither names Georges

### Requirement: Character and tu or vous
Every answer prompt SHALL include, after the identity sentence, the assistant's character ({nom} replaced by the assistant's name; nothing when empty) and an instruction to address the user with « tu » or with « vous ». Both SHALL be the active person's own choices when they made them, otherwise `ASSISTANT_CHARACTER_PROMPT` and `ASSISTANT_TUTOIEMENT` (true, « tu », by default).

#### Scenario: Vouvoiement
- **WHEN** `ASSISTANT_TUTOIEMENT` is false
- **THEN** the opener's prompt asks for « vous » and never for « tu »

#### Scenario: Own character
- **WHEN** the character is « Tu es {nom}, un pirate jovial. » and a question is answered with the relay
- **THEN** the opener's and the continuation's prompts both contain « Tu es Georges, un pirate jovial. »

#### Scenario: Person's own choices
- **WHEN** Marie chose « vous » and the playful character, `ASSISTANT_TUTOIEMENT` is true, and Marie asks a question
- **THEN** the prompts ask for « vous » and hold the playful character, not the computer's character

### Requirement: Openings say something
The opener prompt SHALL ask that a remark be answered with a sentence that says something about it, never a bare exclamation (« Super ! », « Eh oui ! »). When the user only agrees or confirms (« Exactement. », « Oui. », « D'accord. »), the opening SHALL go on calmly with the topic instead of exclaiming back. The continuation prompt SHALL ask the model not to react again with an exclamation or an interjection.

#### Scenario: User confirms
- **WHEN** the user says « Exactement. » after talking about CNC machines
- **THEN** the opening is a calm sentence about the topic, not « Eh oui ! » or « Oh mais oui ! »

### Requirement: Continuation does not echo the opening's exclamation
When the continuation starts with a short exclamation (at most five words, ending with « ! ») whose words are all interjections or words of the opening, it SHALL be removed before it is shown or spoken. When the opening already reacted (it starts with an interjection or ends with « ! »), a leading « Ah, », « Oh, » or « Eh, » in the continuation SHALL be removed and the rest of the sentence kept, capitalised; otherwise it stays (« Ah, j'ai trouvé… » after « D'accord, je lance la recherche. »).

#### Scenario: Echoed reaction
- **WHEN** after the opening « Super ! » the continuation streams « Ah, super ! Ça, c'est très technique. »
- **THEN** the answer reads « Super ! Ça, c'est très technique. »

#### Scenario: New content kept, its « Ah, » removed
- **WHEN** after the opening « Super ! » the continuation streams « Ah, la mécanique ! C'est passionnant. »
- **THEN** the answer reads « Super ! La mécanique ! C'est passionnant. »

### Requirement: Continuation does not restate the opening
Each sentence of the continuation SHALL be checked against the opening before it is shown or spoken: a sentence of at least three words SHALL be removed when at least 75 % of its words are words of the opening (inline tags such as « [sigh] » not counted), wherever it comes in the continuation. Shorter sentences and sentences with new content SHALL be kept.

#### Scenario: Name said twice
- **WHEN** after the opening « Je m'appelle Georges, pour que tu saches. » the continuation streams « Je m'appelle Georges. »
- **THEN** the answer reads « Je m'appelle Georges, pour que tu saches. »

#### Scenario: Restatement after new content
- **WHEN** after the opening « Je suis là pour t'aider avec toutes tes questions. » the continuation streams « Je crois qu'il y a un petit malentendu. Je suis là pour répondre à tes questions. »
- **THEN** the answer ends with « Je crois qu'il y a un petit malentendu. »

#### Scenario: New content kept
- **WHEN** after the opening « Les chats ronronnent pour plusieurs raisons. » the continuation streams « Les chats ronronnent surtout quand ils sont contents. »
- **THEN** that sentence is kept

### Requirement: The speaker's card in the prompts
When the active person's profile card is not empty, every answer prompt and the relances written for them SHALL include it as context about the speaker, after the speaker's name, introduced as what the person said about themselves. It SHALL never be read aloud as such.

#### Scenario: Card used
- **WHEN** Marie's card says she is a nurse in Lévis and she asks « Il fait beau chez moi demain ? »
- **THEN** the prompt holds her card, so the answer can be about Lévis

#### Scenario: Guest
- **WHEN** nobody is recognised
- **THEN** no card is in the prompt

### Requirement: The assistant's date of entry into service
The day a person's voice profile was enrolled SHALL be the day the assistant entered their service, set automatically and never asked. When that person is the active profile, every answer prompt and relance SHALL say since which date, and for how long, the assistant has been at their service. No date SHALL be added for the guest.

#### Scenario: Asked how long
- **WHEN** Marie's voice was enrolled on 30 novembre 2026 and on 15 janvier 2027 she asks « Depuis quand on se connaît ? »
- **THEN** the prompt says the assistant has been at Marie's service since 30 novembre 2026, so the answer can say about a month and a half

#### Scenario: Profile enrolled before this change
- **WHEN** François's voice was enrolled before this change
- **THEN** his enrolment date is used, with nothing to fill in

### Requirement: The assistant's grammatical gender
Every answer prompt and relance SHALL tell the models the assistant's sex, so it speaks of itself with the matching French agreement. The active person's choice SHALL be used when they made one, otherwise `ASSISTANT_SEX` (« homme » by default).

#### Scenario: Feminine assistant
- **WHEN** Marie's assistant Léa is a woman and Marie says « Tu es contente ? »
- **THEN** the prompt says the assistant is a woman, so the answer can say « Oui, je suis ravie ! »

#### Scenario: Default
- **WHEN** nobody chose a sex and `ASSISTANT_SEX` is unset
- **THEN** the prompt says the assistant is a man

### Requirement: The speaker's grammatical gender
When the active person's sex is known, every answer prompt and relance SHALL tell the models, so words about the person agree with it. When it is not said, or nobody is recognised, no instruction SHALL be added.

#### Scenario: Woman speaker
- **WHEN** Marie is recorded as a woman and says « Je pars demain en vacances »
- **THEN** the prompt says the speaker is a woman, so the answer can say « Tu dois être impatiente ! »

#### Scenario: Not said
- **WHEN** Paul's sex is not said
- **THEN** the prompt has no instruction about the speaker's sex

### Requirement: Continuation keeps to French script
The app SHALL remove Chinese, Japanese and Korean characters (CJK ideographs, kana, hangul syllables and CJK
punctuation) from the relay continuation before it is shown or spoken, including a run split across deltas, keeping one
space where a removed word stood between two words. It SHALL report the removed characters in the answer's stats as
`foreignDropped` and in the log.

#### Scenario: Chinese word in a French sentence
- **WHEN** the continuation model streams "Qu'est-ce que tu veux探讨 ?"
- **THEN** the answer reads "Qu'est-ce que tu veux ?" and `foreignDropped` is "探讨"

#### Scenario: Word split across deltas
- **WHEN** the continuation streams "On peut en 讨" then "论 parler ensemble."
- **THEN** the answer reads "On peut en parler ensemble." with a single space
