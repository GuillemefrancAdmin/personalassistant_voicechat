# voice-capture delta

## MODIFIED Requirements

### Requirement: End of speech submits the question
Speech ends after a pause (see Pause detection), or after 30 s of speech. The required pause SHALL depend on the « Réactivité » choice and on how the speech ended: with Rapide, a recording whose last words end at sentence punctuation (`.` `!` `?` `…`) ends after a 500 ms pause, and other recordings after 700 ms; with Équilibré, 650 ms for a punctuated ending and 900 ms otherwise; with Qualité, 900 ms in every case. Sounds above the threshold shorter than 100 ms (breaths, clicks) SHALL NOT break the pause. Recordings with less than 500 ms of actual speech SHALL be dropped. Other recordings SHALL be submitted, unless too quiet (see Faint recordings dropped), and the app SHALL go on listening. Latency SHALL count from the real end of speech, before the pause.

#### Scenario: Question submitted after a pause
- **WHEN** Réactivité is Équilibré, the user speaks for 2 s ending at a comma and then stays silent for 900 ms
- **THEN** the recording is submitted and the app goes back to listening

#### Scenario: Punctuated ending sent sooner in Rapide
- **WHEN** Réactivité is Rapide, the user says « Quelle heure est-il ? » and stops
- **THEN** the recording is submitted about 500 ms after the end of speech

#### Scenario: Ambiguous ending keeps the long pause
- **WHEN** Réactivité is Rapide and the user stops mid-phrase (« alors que… », no punctuation)
- **THEN** the app waits the full 700 ms before submitting, so a breath is not mistaken for the end

#### Scenario: Breath clicks during the pause
- **WHEN** the user stops speaking and the headset mic picks up a 40 ms click every 300 ms
- **THEN** the recording is still submitted about one required pause after the end of speech

#### Scenario: Cough dropped
- **WHEN** a 300 ms noise burst triggers speech detection and is followed by silence
- **THEN** nothing is submitted

### Requirement: Speech start interrupts the assistant
While the assistant is speaking, detected speech SHALL first duck the voice (a fast volume ramp toward silence, not a hard stop) so the user hears themselves without losing their place; when the burst is confirmed (it would no longer be dropped), the app SHALL pause the voice at once. When the recording ends, a command SHALL act on the paused answer. Anything else SHALL stop it and drop the rest of the answer, as a new question replaces it. A burst that is never confirmed SHALL bring the voice back to its previous level (no resume needed), and a confirmed recording that is dropped SHALL resume it.

#### Scenario: Barge-in
- **WHEN** the assistant is reading an answer and the user starts asking a question
- **THEN** the voice is ducked within about 0.1 s of detection, goes quiet as the burst is confirmed, and the answer is dropped when the question is sent

#### Scenario: Knock during an answer
- **WHEN** the assistant is reading an answer and a short loud sound (a knock, a breath) is detected as speech, then dropped as too short
- **THEN** the voice ducks briefly and returns to full level, playing the same place of the answer

#### Scenario: Pause over the voice
- **WHEN** the assistant is reading an answer and the user says « pause »
- **THEN** the voice goes quiet as the word starts and stays paused, and « continue » resumes it from the same point
