# voice-capture delta

## MODIFIED Requirements

### Requirement: Voice activity detection
While listening, the app SHALL keep the microphone open. Speech starts when the level stays at least 12 dB above the noise floor (and above -50 dBFS) for 200 ms. Dips below the threshold shorter than 100 ms (the gaps between syllables) SHALL NOT restart that count; a quieter stretch of 100 ms or more SHALL. While the assistant is speaking, the margin above the noise floor SHALL be 10 dB higher (22 dB); the -50 dBFS minimum SHALL stay the same, so a normal voice can interrupt in a quiet room. While the assistant is speaking and an echo estimate is known (see Echo estimate), the start threshold SHALL also be at least 10 dB above the echo level expected from what is being played at that moment.

#### Scenario: Speech detected
- **WHEN** the user speaks loudly enough for 200 ms while listening
- **THEN** the app enters the speech state and shows "Je t'écoute…"

#### Scenario: Barge-in over the assistant's voice
- **WHEN** the assistant is speaking and the user talks well above the raised threshold, with short dips between syllables
- **THEN** speech is detected after 200 ms of loud signal, counted across the dips

#### Scenario: Assistant voice does not trigger itself
- **WHEN** the assistant is speaking and the microphone picks up its voice at 15 dB above the noise floor
- **THEN** no speech start is detected, because the threshold is 22 dB above the floor while the assistant speaks

#### Scenario: Loud speakers do not trigger themselves
- **WHEN** the assistant speaks through loud speakers, its echo reaches the microphone 25 dB above the noise floor, and the echo estimate predicts that level
- **THEN** no speech start is detected, while the user speaking 12 dB over the echo still interrupts

### Requirement: End of speech submits the question
Speech ends after a pause (see Pause detection), or after 30 s of speech. The base pause depends on « Réactivité » and the ending: Rapide 500 ms after a punctuated ending, 700 ms otherwise; Équilibré 650/900 ms; Qualité 900 ms. When an early transcript is ready (see Turn ending), it SHALL adjust the pause. Bursts under 100 ms SHALL NOT break the pause. Recordings with under 500 ms of speech SHALL be dropped; others SHALL be submitted unless too quiet. Latency SHALL count from the real end of speech.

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
While the assistant is speaking, detected speech SHALL first duck the voice (a fast volume ramp toward silence, not a hard stop) so the user hears themselves without losing their place; when the burst is confirmed (it would no longer be dropped), the app SHALL pause the voice at once. When the recording ends, a command SHALL act on the paused answer. A recording rejected as echo (see Echo recordings dropped) SHALL resume it. Anything else SHALL stop it and drop the rest of the answer, as a new question replaces it. A burst that is never confirmed SHALL bring the voice back to its previous level (no resume needed), and a confirmed recording that is dropped SHALL resume it.

#### Scenario: Barge-in
- **WHEN** the assistant is reading an answer and the user starts asking a question
- **THEN** the voice is ducked within about 0.1 s of detection, goes quiet as the burst is confirmed, and the answer is dropped when the question is sent

#### Scenario: Knock during an answer
- **WHEN** the assistant is reading an answer and a short loud sound (a knock, a breath) is detected as speech, then dropped as too short
- **THEN** the voice ducks briefly and returns to full level, playing the same place of the answer

#### Scenario: Pause over the voice
- **WHEN** the assistant is reading an answer and the user says « pause »
- **THEN** the voice goes quiet as the word starts and stays paused, and « continue » resumes it from the same point

#### Scenario: Own voice picked up
- **WHEN** the assistant's voice is detected as speech, confirmed, and the recording is rejected as echo
- **THEN** the answer resumes from where it paused and nothing is sent

## ADDED Requirements

### Requirement: Echo estimate
While the assistant speaks and no speech is detected, the app SHALL learn how loud its own playback arrives at the microphone (the echo gain, in dB). The estimate SHALL survive between answers in a session and be relearned when the output or input device changes. Until about 2 s of playback have been heard, no estimate is known.

#### Scenario: Estimate learned
- **WHEN** the assistant has spoken for 3 s through speakers with nobody talking
- **THEN** an echo estimate is known, and `get_state` reports it

#### Scenario: Headset
- **WHEN** the assistant speaks through a headset and the microphone hears none of it
- **THEN** the estimate stays far below the floor and the start threshold is the usual 22 dB above the floor

### Requirement: Echo recordings dropped
A hands-free recording that started while the assistant was speaking SHALL be dropped as echo when its transcript is empty (after Whisper's stock silence phrases are removed) or matches the text the assistant was speaking at the time, compared without case, accents or punctuation. It SHALL NOT be answered from the audio.

#### Scenario: Own words heard back
- **WHEN** the assistant is saying « Le mont Logan est le plus haut sommet du Canada » and the barge-in recording transcribes as « le plus haut sommet du Canada »
- **THEN** the recording is dropped as echo, the answer resumes, and an agent receives `speech_rejected_echo`

#### Scenario: Empty transcript over the voice
- **WHEN** a barge-in recording's transcript is empty
- **THEN** it is dropped as echo and no answer is made from its audio

#### Scenario: Real interruption with shared words
- **WHEN** the assistant is talking about Canada and the user says « Non, je voulais dire le Canada anglais »
- **THEN** the recording is not echo and is answered as a new question

### Requirement: Turn ending
In hands-free mode with Whisper as the transcriber, once a pause reaches 150 ms the recording so far SHALL be transcribed, and the turn SHALL wait for that transcript, at most 500 ms past the required pause. A finished sentence SHALL end the turn at the short pause (at once when that has passed); one ending with a word that announces more (a conjunction, a preposition, an article, « euh ») SHALL extend the pause to 1,500 ms. New speech SHALL discard it.

#### Scenario: Finished question
- **WHEN** Réactivité is Équilibré with a 650 ms short pause, and the user says « Quelle est la capitale du Japon ? » and stops, and the transcript arrives 700 ms into the pause
- **THEN** the turn was held for it and is submitted at once, with the question already transcribed

#### Scenario: Transcript slower than the cap
- **WHEN** the early transcript has not arrived 500 ms past the required pause
- **THEN** the turn ends anyway, no `pause_adjusted` is sent, and the question uses the transcript when it is ready (see speech-transcription, Early transcript reused)

#### Scenario: Thinking mid-sentence
- **WHEN** the user says « Je voudrais savoir si… euh » and stops for 1 s, then goes on « …il pleut demain »
- **THEN** the pause was extended, nothing was submitted after 1 s, and the whole question is submitted as one recording

#### Scenario: Speech resumes before the transcript
- **WHEN** the user goes on speaking 400 ms into the pause
- **THEN** the early transcript is discarded and the pause rules start again at the next pause
