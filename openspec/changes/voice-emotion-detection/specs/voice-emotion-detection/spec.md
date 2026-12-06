## Purpose

Hears the person's emotion in their voice, with a model on the user's own server, so the assistant's tone can follow how
they sound and not only what they say.

## ADDED Requirements

### Requirement: Emotion heard in the voice
With « Détecter l'émotion dans la voix » and « Émotion de la voix » on, the app SHALL detect the emotion in each spoken
question's recording with the `voice-emotion` service, a container in the user's llama-swap stack reached through LiteLLM.
The audio SHALL NOT be sent to any other service, and the service SHALL NOT keep it. A confident result SHALL be given to
the answer as a hint about the person's emotion.

#### Scenario: Sad voice
- **WHEN** the person says « Oui, ça va » in a clearly sad voice
- **THEN** the answer's prompt says the voice seems sad, and the stats show « Voix : triste » with its score

#### Scenario: Neutral or unsure
- **WHEN** the detected emotion is neutral, or its score is below `VOICE_EMOTION_MIN_SCORE`
- **THEN** no hint is given, and the stats show the result without a hint

### Requirement: No added delay
Detection SHALL run in parallel with the transcription. The answer SHALL NOT wait for it longer than it waits for speaker
recognition. A detection that is not done in time SHALL be left out of that answer.

#### Scenario: Slow detection
- **WHEN** detection is still running after the speaker recognition's grace period
- **THEN** the answer goes on without a voice hint, and the stats show « délai dépassé »

### Requirement: Short recordings and text questions
A recording with less speech than `VOICE_EMOTION_MIN_AUDIO_MS` SHALL NOT be analysed. A question given as text SHALL NOT have
a voice hint.

#### Scenario: Short reply
- **WHEN** the person answers « Oui. » in half a second
- **THEN** no emotion is detected, and the stats show « trop court »

### Requirement: The voice hint is not stored
The detected emotion SHALL NOT be stored in long-term memory, and SHALL NOT be used by the nightly memory check. It SHALL be
kept only in the answer's stats.

#### Scenario: Memory
- **WHEN** an answer had a voice hint
- **THEN** no long-term memory mentions the person's emotion because of it

### Requirement: Service availability
When LiteLLM has no `voice-emotion` route, or the app's key may not use it, the option SHALL be shown unavailable with the
reason. When the service does not answer for one question, that question SHALL go on without a hint. In both cases answers
SHALL work as without detection.

#### Scenario: Route missing
- **WHEN** LiteLLM has no `voice-emotion` route
- **THEN** the option shows « service indisponible » and answers carry no voice hint

#### Scenario: Container stopped
- **WHEN** the `voice-emotion` container is stopped and a spoken question is asked
- **THEN** the answer comes as usual, with no voice hint, and the stats show « indisponible »
