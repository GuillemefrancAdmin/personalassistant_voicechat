# answer-playback Specification

## Purpose
Reads answers aloud with Voice Studio while they stream in. The goal is to start the first sound early and keep playback seamless, without overloading the TTS server.

## Requirements

### Requirement: Read-aloud option
In Répondre mode, a "Lire la réponse à voix haute" option (on by default) SHALL control whether answers are spoken. Turning it off SHALL stop any voice that is playing.

#### Scenario: Turn off during playback
- **WHEN** the user unchecks the option while an answer is being read
- **THEN** the voice stops at once

### Requirement: Voice list
The app SHALL load the voices from `/v1/audio/voices` on the voice-list address, which the LiteLLM endpoint does not
serve. Saved profiles SHALL be listed first under "Profils Voice Studio", and the others under "Alias OpenAI", each
group sorted by name, with the language shown when it is known. A refresh button (↻) SHALL reload the list. If loading
fails, the app SHALL show "Voix indisponibles : <reason>" and keep using the saved voice, or `VOICE_STUDIO_VOICE` when
none is saved.

#### Scenario: Profiles first
- **WHEN** Voice Studio returns the alias "alloy" and the profile "Narrateur" (French)
- **THEN** the list shows "Narrateur (French)" under Profils Voice Studio, above "alloy" under Alias OpenAI

#### Scenario: Voice Studio down
- **WHEN** the voice list request fails
- **THEN** the error text is shown and answers are still spoken with the remembered or default voice

### Requirement: Allowed voices
When `VOICE_STUDIO_VOICES` is set, the app SHALL list only those voices, matched by id or by name ignoring case, in the configured order. With 3 voices or fewer it SHALL show them as radio buttons instead of a list. A saved voice that is not allowed SHALL fall back to `VOICE_STUDIO_VOICE` when allowed, otherwise the first allowed voice. If none of the configured voices exists in Voice Studio, every voice SHALL be listed.

#### Scenario: Two allowed voices
- **WHEN** `VOICE_STUDIO_VOICES=female-standard,Male-standard` and Voice Studio has those two profiles among ten voices
- **THEN** the app shows two radio buttons, "female-standard" then "Male-standard"

#### Scenario: Saved voice no longer allowed
- **WHEN** the saved voice is "alloy" and it is not in `VOICE_STUDIO_VOICES`
- **THEN** answers are spoken with the default allowed voice

#### Scenario: No configured voice found
- **WHEN** none of the names in `VOICE_STUDIO_VOICES` matches a Voice Studio voice
- **THEN** every voice is listed, as when the setting is empty

### Requirement: Synthesis request
Each chunk SHALL be synthesized by POSTing to the LiteLLM endpoint's `/v1/audio/speech` with model, voice, input,
`response_format` `pcm` and `stream_format` `audio`, plus `language`, `num_step` and `seed` when they are configured.
The request SHALL carry the LiteLLM key as its bearer token. The response SHALL be read as 24 kHz 16-bit mono PCM.

#### Scenario: Default payload
- **WHEN** a chunk "Bonjour." is synthesized with the default settings
- **THEN** the request goes to the LiteLLM endpoint with model `voicestudio-tts`, `language` `fr`, `seed` 42,
  `response_format` `pcm`, and no `num_step`

#### Scenario: Proxy key used
- **WHEN** `LITELLM_API_KEY` is set and the answer is read aloud
- **THEN** the synthesis request is authorised with that key

### Requirement: Busy retry
When Voice Studio answers 429, the app SHALL retry the request every 200 ms for up to 20 seconds. After that it SHALL report the error.

#### Scenario: Busy then free
- **WHEN** Voice Studio answers 429 twice and then 200
- **THEN** the chunk is played and no error is shown

### Requirement: Synthesis errors
Speech failures SHALL be shown as "TTS: Voice Studio <status>: <message>" or "TTS: Voice Studio unreachable: <reason>",
whether they come from the proxy or from the synthesis service behind it. The text answer SHALL stay unaffected.

#### Scenario: Voice Studio error
- **WHEN** a synthesis request returns 500 with `{"detail": "model not loaded"}`
- **THEN** the app shows "TTS: Voice Studio 500: model not loaded" and the answer text is still shown

#### Scenario: Proxy error
- **WHEN** a synthesis request returns 400 with `{"error": {"message": "Invalid model name passed in model=x"}}`
- **THEN** the app shows that message as a TTS error and the answer text is still shown

#### Scenario: Synthesis service down behind the proxy
- **WHEN** the proxy cannot reach the synthesis service and answers 500
- **THEN** the app shows a TTS error naming that status and the answer text is still shown

### Requirement: Sound-tag normalization before synthesis
Before synthesis, known sound tags SHALL be lowercased and trimmed of inner spaces (`[ Surprise-oh ]` becomes `[surprise-oh]`). Any other bracketed text of 1 to 30 characters SHALL be removed. A chunk that is empty after this SHALL NOT be synthesized.

#### Scenario: Unknown tag dropped
- **WHEN** the chunk is "[Sigh] Bon. [music] Allons-y."
- **THEN** the text synthesized is "[sigh] Bon.  Allons-y."

### Requirement: Chunking strategies
A "Découpage" choice SHALL control how the answer is split into synthesis requests:
- "Phrase par phrase" (default): the first chunk ends at the first `, ; : . ! ? …` that closes at least 5 words, or after 12 words if there is no punctuation. Then one chunk per sentence.
- "1re phrase + reste": the first sentence, then the whole rest once the answer is complete.
- "Tout d'un coup": the whole answer once it is complete.

#### Scenario: Early first clause
- **WHEN** chunking is "Phrase par phrase" and the answer begins "Les araignées ont huit pattes, et elles"
- **THEN** "Les araignées ont huit pattes," is requested before the rest of the sentence arrives

#### Scenario: Whole answer
- **WHEN** chunking is "Tout d'un coup"
- **THEN** nothing is synthesized until the answer is complete, and then it goes in one request

### Requirement: Long text split
A text longer than 4,000 characters SHALL be split at the last sentence end that fits within 4,000 characters, or at exactly 4,000 characters if there is no sentence end.

#### Scenario: 6,000-character story
- **WHEN** chunking is "Tout d'un coup" and the answer is 6,000 characters long
- **THEN** it is sent as two or more requests, each at most 4,000 characters and cut at a sentence end

### Requirement: Request concurrency and merging
At most 2 synthesis requests SHALL be in flight at once. Sentences of the same answer waiting for a slot SHALL be merged into one request of up to 400 characters. Chunks SHALL play in the order they were written, whatever order their audio arrives in.

#### Scenario: Sentences pile up
- **WHEN** two requests are in flight and three short sentences of the same answer arrive
- **THEN** when a slot frees, the three sentences are sent as one request

### Requirement: Gapless, level playback
Each chunk SHALL have its leading and trailing silence trimmed (keeping 30 ms before and 150 ms after), a 10 ms fade-in and a 50 ms fade-out. Its speech loudness SHALL be brought to -16 dB RMS, with a gain within ±6 dB and no clipping. It SHALL be scheduled right after the previous chunk, after a pause of 0.2 s if the previous chunk ended with `, ; :` and 0.4 s otherwise.

#### Scenario: Two sentences
- **WHEN** two sentence chunks are ready back to back
- **THEN** the second starts 0.4 s after the trimmed end of the first, with no click at either edge

### Requirement: TTS warm-up
When Répondre mode with reading aloud is selected, or the voice changes, the app SHALL send a background synthesis of "Bonjour." with the selected voice and discard the result. Warm-up errors SHALL be ignored.

#### Scenario: Voice changed
- **WHEN** the user picks another voice
- **THEN** a warm-up request for that voice is sent and nothing is played

### Requirement: Cancel synthesis on stop
Stopping the voice SHALL cancel every in-flight synthesis request (closing the connection to Voice Studio), clear pending chunks and stop scheduled audio. Chunks of the stopped answer that arrive afterwards SHALL NOT be played.

#### Scenario: Stop mid-answer
- **WHEN** the voice is stopped while two chunks are being synthesized and the answer is still streaming
- **THEN** both requests are cancelled and no further chunk of that answer is played, though its text keeps streaming on screen if it was not cancelled

### Requirement: First audio plays as soon as it arrives
With a chunking strategy that sends the first chunk early ("Phrase par phrase" or "1re phrase + reste"), the app SHALL schedule and start playing the first chunk's audio as soon as it arrives, while later chunks of the same answer are still being synthesized. The app SHALL NOT wait for a second request to complete before starting playback.

#### Scenario: Playback starts on one chunk
- **WHEN** the first sentence's audio has arrived and the second synthesis request is still in flight
- **THEN** the first sentence is already audible, and the second plays after it when its audio arrives

#### Scenario: Relay gap covered by queued audio
- **WHEN** the relay continuation stalls for 2 s while the opener's chunks are still playing
- **THEN** the voice keeps playing the queued opener chunks through the stall without restarting the output
