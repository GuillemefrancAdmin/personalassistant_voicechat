# voice-capture Specification

## Purpose
Captures the user's speech from the microphone, in push-to-record or hands-free mode, and turns it into a recording the transcription and answer features can send to the audio model.

## Requirements

### Requirement: Push-to-record
When hands-free mode is off, the round button SHALL read "Enregistrer". Pressing it SHALL start recording from the default microphone, and pressing it again SHALL stop the recording and submit it. While recording, the app SHALL show the elapsed time as mm:ss. While a submitted recording is still being processed, the button SHALL be disabled.

#### Scenario: Record and submit
- **WHEN** the user presses "Enregistrer", speaks, then presses the button again
- **THEN** recording stops and the recording is submitted in the current mode (Transcrire or Répondre)

#### Scenario: Elapsed time shown
- **WHEN** a recording has been running for 65 seconds
- **THEN** the timer reads "01:05"

#### Scenario: Busy while processing
- **WHEN** a submitted recording is still being processed and hands-free mode is off
- **THEN** the record button is disabled

### Requirement: Microphone unavailable
If the microphone cannot be opened, the app SHALL stay idle and show the error card « Le micro n'est pas accessible »
with a hint saying how to allow desktop apps to use the microphone in Windows, and the actions « Ouvrir les paramètres
du micro » and « Réessayer ». When no capture device exists at all, the card SHALL say « Aucun micro trouvé » and ask to
plug one in.

#### Scenario: No microphone
- **WHEN** the user presses "Enregistrer" and no capture device can be opened
- **THEN** the error card is shown in French with its actions, and no recording starts

#### Scenario: Access blocked by Windows
- **WHEN** Windows privacy settings deny microphone access to desktop apps and the user presses Écouter
- **THEN** the card reads « Le micro n'est pas accessible », and « Ouvrir les paramètres du micro » opens the Windows microphone privacy page

### Requirement: Recording format sent to the model
Every recording sent to Gemma SHALL be converted to 16 kHz, mono, 16-bit PCM WAV. The resampling SHALL be band-limited, so the audio is free of aliasing.

#### Scenario: Microphone at 48 kHz stereo
- **WHEN** the capture device delivers 48 kHz stereo audio
- **THEN** the audio sent to the model is a 16 kHz mono 16-bit WAV of the same duration

### Requirement: Hands-free mode selection
A "Mains libres (détection de la voix)" option SHALL choose hands-free mode. It SHALL be on by default and remembered. Turning it on relabels the round button "Écouter". When the app starts with hands-free mode on, listening SHALL start at once; a missing microphone SHALL show its error and leave listening off. Pressing "Écouter" SHALL start listening, and pressing it again (now labelled "Arrêter") SHALL stop listening. Turning the option on during a push-to-record recording SHALL stop and submit that recording.

#### Scenario: First start on a new PC
- **WHEN** the app starts for the first time, with no saved preferences
- **THEN** hands-free mode is on and the app is listening, without pressing "Écouter"

#### Scenario: App starts with hands-free remembered
- **WHEN** the app starts with hands-free mode on from a previous run
- **THEN** listening starts at once

#### Scenario: Hands-free turned off is remembered
- **WHEN** the user turns hands-free off and restarts the app
- **THEN** the round button reads "Enregistrer" and the microphone stays closed

#### Scenario: Toggle listening
- **WHEN** the user presses "Écouter" and later presses the button again
- **THEN** listening starts and then stops, and the hands-free option stays on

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

### Requirement: Noise floor tracking
While listening, the app SHALL track the background noise level on every frame, whatever the state: the floor moves quickly toward quieter frames (about 0.3 s), rises at most 4 dB/s when the sound stays louder, does not rise during speech, and ignores levels below -90 dBFS. The first 500 ms of listening SHALL only learn the noise.

#### Scenario: Loud room does not pass for speech
- **WHEN** listening starts in a room whose steady noise is at -42 dBFS and nobody speaks
- **THEN** no speech start is detected, because the floor climbs to the noise level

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

### Requirement: Audio before speech start
The recording SHALL begin with the 400 ms of audio from just before speech was detected, so the first syllable is not cut.

#### Scenario: Barge-in recording
- **WHEN** the user starts speaking while the assistant is reading an answer
- **THEN** the new recording includes the 400 ms preceding detection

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

### Requirement: Pause detection
During speech, a frame SHALL count as pause when its level is below the higher of two thresholds: 6 dB above the noise floor (and at least -50 dBFS), or 20 dB below the loudest level of the speech in progress.

#### Scenario: Pause detected despite a misjudged floor
- **WHEN** the user speaks at -25 dBFS and then pauses with background noise at -47 dBFS, above the floor-based threshold
- **THEN** the pause still counts, because it is more than 20 dB below the speech, and the question is submitted

### Requirement: Round button placement and colours
The round button SHALL sit at the bottom of the side bar, under every view; while the side bar is hidden, a smaller copy SHALL sit at the bottom of the activity bar. In hands-free mode, while listening, the round button SHALL be blue and still while waiting for speech, and green and pulsing while speech is detected; the "Je t'écoute…" status SHALL be green and the waiting status blue. Red SHALL be used only for a push-to-record recording.

#### Scenario: Waiting is not red
- **WHEN** hands-free listening is on and nobody is speaking
- **THEN** the round button is blue, not red

#### Scenario: Voice detected
- **WHEN** the user starts speaking while listening
- **THEN** the round button turns green until the end of speech

#### Scenario: Next to the face
- **WHEN** "Visage animé" is on and the side bar is shown
- **THEN** the round button is at the bottom of the side bar, and the record card holds the face alone

#### Scenario: Side bar hidden
- **WHEN** the user hides the side bar
- **THEN** a small round button at the bottom of the activity bar records or listens like the big one

### Requirement: Level waveform
The app SHALL show a 32-bar level visualization that follows the microphone while recording or listening. With "Visage animé" off, it SHALL fill the record card's centre and show an idle gentle wave otherwise. With the face on, it SHALL be shown small under the face only while recording or while speech is detected, and hidden otherwise.

#### Scenario: Waveform follows the mic
- **WHEN** the user is recording and speaks
- **THEN** the bars move with the input level

#### Scenario: Under the face
- **WHEN** "Visage animé" is on and the user records a question
- **THEN** a small waveform under the face follows the microphone, and it disappears when the recording ends

### Requirement: Faint recordings dropped
A recording SHALL be submitted only if it spends at least 250 ms at a voice's level: frames at or above `VAD_MIN_VOICE_DB` (default -42 dBFS, from -90 to 0), preroll included. Fainter recordings SHALL be dropped as too quiet, because Gemma makes up a sentence for them, and SHALL never confirm a barge-in. The last one dropped SHALL be saved as `last-dropped.wav` for diagnosis.

#### Scenario: Faint sound dropped
- **WHEN** a gated headset picks up 1.5 s of sound at about -46 dBFS, with at most a 192 ms click at -30 dBFS, and nobody speaks
- **THEN** nothing is submitted, `app.log` says `vad: too quiet, dropped` and the sound is saved as `last-dropped.wav`

#### Scenario: Short word sent
- **WHEN** the user says « Oui » (about 400 ms at -42 dBFS or louder)
- **THEN** the recording is submitted

#### Scenario: Quieter evening
- **WHEN** the user's voice peaks at only -32 to -38 dBFS for 2 s
- **THEN** the recording is submitted

#### Scenario: Faint microphone
- **WHEN** `VAD_MIN_VOICE_DB=-49` and the user's voice stays near -46 dBFS
- **THEN** the recording is submitted

#### Scenario: Faint sound during an answer
- **WHEN** the assistant is reading an answer and a faint sound at about -46 dBFS lasts 1.5 s
- **THEN** the speech is never confirmed and the answer keeps playing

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

### Requirement: Capture from the chosen microphone
Recording, hands-free listening, command training and enrolment SHALL capture from the microphone chosen in
Réglages › Écoute or « Mise en route ». « Par défaut (Windows) » SHALL follow the Windows default capture device.

#### Scenario: Chosen device used
- **WHEN** the user chose a USB microphone that is not the Windows default and starts hands-free listening
- **THEN** speech is detected from the USB microphone
