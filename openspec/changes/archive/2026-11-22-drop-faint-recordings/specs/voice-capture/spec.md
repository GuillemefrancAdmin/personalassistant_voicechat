## MODIFIED Requirements

### Requirement: End of speech submits the question
Speech ends after a 900 ms pause (see Pause detection), or after 30 s of speech. Sounds above the threshold shorter than 100 ms (breaths, clicks) SHALL NOT break the pause. Recordings with less than 500 ms of actual speech SHALL be dropped. Recordings that spend less than 200 ms at a voice's level (frames at or above `VAD_MIN_VOICE_DB`, default -36 dBFS, preroll included) SHALL be dropped as too quiet, because Gemma makes up a sentence for a faint sound instead of returning nothing. Other recordings SHALL be submitted, and the app SHALL go on listening. Latency SHALL count from the real end of speech, before the 900 ms pause.

#### Scenario: Question submitted after a pause
- **WHEN** the user speaks for 2 s and then stays silent for 900 ms
- **THEN** the recording is submitted and the app goes back to listening

#### Scenario: Breath clicks during the pause
- **WHEN** the user stops speaking and the headset mic picks up a 40 ms click every 300 ms
- **THEN** the recording is still submitted about 900 ms after the end of speech

#### Scenario: Cough dropped
- **WHEN** a 300 ms noise burst triggers speech detection and is followed by silence
- **THEN** nothing is submitted

#### Scenario: Faint sound dropped
- **WHEN** a gated headset picks up 1.5 s of sound at about -42 dBFS, with at most a 107 ms click at -30 dBFS, and nobody speaks
- **THEN** nothing is submitted and `app.log` says `vad: too quiet, dropped`

#### Scenario: Short word sent
- **WHEN** the user says « Oui » (about 400 ms above -36 dBFS)
- **THEN** the recording is submitted

#### Scenario: Faint microphone
- **WHEN** `VAD_MIN_VOICE_DB=-45` and the user's voice stays near -42 dBFS
- **THEN** the recording is submitted

### Requirement: Speech start interrupts the assistant
When speech is detected, the app SHALL stop the voice currently playing and drop the rest of the answer being read. While the assistant is speaking, it SHALL do so only once the speech is confirmed, that is once it has 500 ms of voiced time including the 400 ms before detection (the length below which a recording is dropped) and 200 ms at a voice's level, so a knock, a breath or a faint sound does not cut the answer; a burst that is dropped SHALL leave the answer playing.

#### Scenario: Barge-in
- **WHEN** the assistant is reading an answer and the user starts speaking
- **THEN** the voice stops about 0.1 s after speech is detected

#### Scenario: Knock during an answer
- **WHEN** the assistant is reading an answer and a short loud sound (a knock, a breath) is detected as speech, then dropped as too short
- **THEN** the answer keeps playing

#### Scenario: Faint sound during an answer
- **WHEN** the assistant is reading an answer and a faint sound at about -42 dBFS lasts 1.5 s
- **THEN** the speech is never confirmed and the answer keeps playing
