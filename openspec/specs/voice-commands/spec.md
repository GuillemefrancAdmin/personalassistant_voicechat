# voice-commands Specification

## Purpose
Lets the user control the assistant with short spoken French commands that are recognized on the PC, without Gemma, and act at once, tuned to the user's own voice.

## Requirements

### Requirement: Commands recognized locally
With « Commandes vocales » on, every recording (hands-free or push-to-record) SHALL first be checked against the command phrases by a recognizer on the PC that only knows those phrases. It SHALL take less than 150 ms for a recording of 3 s or less. A recording longer than 3 s of speech SHALL NOT be checked.

#### Scenario: Pause said
- **WHEN** the user says « pause » while an answer is being read
- **THEN** the answer pauses within about 0.2 s of the end of the word, and nothing is sent to Gemma

#### Scenario: A question
- **WHEN** the user asks « Quels films passent au cinéma ce soir ? »
- **THEN** it is sent to Gemma and answered as before

### Requirement: Short commands
A hands-free burst too short to be sent as a question (under 500 ms of speech, the knock filter) SHALL still be checked for a command, and SHALL run only when it is exactly one confident command; otherwise it is dropped as before.

#### Scenario: Quick stop
- **WHEN** the user says a quick « stop » (about 250 ms) during an answer
- **THEN** the answer stops, though the recording was too short to be a question

#### Scenario: Knock
- **WHEN** a knock is heard and dropped as too short
- **THEN** no command runs

### Requirement: Only a whole, confident command runs
A recording SHALL run a command only when what was recognized is exactly one command phrase or synonym: no other words, no unknown word, and every word at or above that command's confidence threshold (0.85 by default, or the trained one). Otherwise the recording SHALL go to Gemma unchanged. A faint sound that gives nothing SHALL do nothing.

#### Scenario: Command inside a sentence
- **WHEN** the user says « mets la musique en pause s'il te plaît »
- **THEN** no command runs, and the sentence goes to Gemma

#### Scenario: Unsure
- **WHEN** « arrête » is recognized below its threshold
- **THEN** no command runs, and the recording goes to Gemma

### Requirement: Fallback on the transcript
When the recording was not taken as a command (no model, or not confident), a transcript from Gemma that is exactly a command phrase (ignoring case, accents and end punctuation) SHALL run that command instead of being answered.

#### Scenario: Model missing
- **WHEN** the command model is not installed and Gemma transcribes « Stop. »
- **THEN** the stop command runs and no answer is made

#### Scenario: A phrase the model cannot hear
- **WHEN** the user says « arrête » and Gemma transcribes « Arrête ! »
- **THEN** the stop command runs from the transcript

### Requirement: Commands for the answer
The app SHALL offer these commands, as their window actions (bracketed phrases: transcript only):

| Command | Phrases |
| --- | --- |
| pause | « pause », « attends » |
| continue | « continue », « reprends » |
| stop (voice and answer; listening stays on) | « stop », « silence », « assez », « tais-toi » (« arrête », « arrêtez », « ça suffit ») |
| repeat (replay the last answer) | « redis », « encore une fois », « rejoue » (« répète ») |

#### Scenario: Repeat
- **WHEN** the user says « redis » after an answer
- **THEN** the last answer is replayed, as with its play button

### Requirement: Nothing to act on
A command with nothing to act on (continue with nothing paused, repeat with no answer, a web view command with no page) SHALL say so in the notice and do nothing else.

#### Scenario: Continue with nothing paused
- **WHEN** the user says « continue » and no answer is paused
- **THEN** the notice says « Rien en pause » and nothing else happens

### Requirement: Commands for the conversation, voice and avatar
The app SHALL offer these commands, each doing exactly what the matching window action does:

| Command | Phrases |
| --- | --- |
| new conversation | « nouvelle conversation » |
| next / previous voice (Voix list) | « change de voix », « voix suivante » / « ancienne voix » (« voix précédente ») |
| change avatar (other built-in head) | « change de visage » |
| male / female head | « visage homme », « visage femme » |

#### Scenario: Next voice
- **WHEN** the user says « voix suivante »
- **THEN** the next voice in the Voix list is selected and remembered, as if chosen in the list

### Requirement: Commands for listening, the web view and help
The app SHALL offer these commands:

| Command | Phrases |
| --- | --- |
| sleep / wake | « mets-toi en veille » / « reviens » (« réveille-toi ») |
| enlarge / shrink / close the web view (⛶, ×) | « agrandis la page », « petite page » or « remets la page » (« réduis la page »), « ferme la page » |
| help | « quelles sont les commandes » |

#### Scenario: Close the page
- **WHEN** the web view shows a page and the user says « ferme la page »
- **THEN** the web view closes as with its × button

### Requirement: Pause and resume the spoken answer
Pausing SHALL freeze the voice and the talking face where they are, while the rest of the answer keeps being prepared. Resuming SHALL continue from the exact point. A paused answer SHALL stay paused until continue, stop, or a new question. A ⏸ / ▶ button next to Arrêter SHALL do the same while an answer is read.

#### Scenario: Pause then continue
- **WHEN** the user says « pause » in the middle of a sentence, then « continue » 10 s later
- **THEN** the sentence goes on from the same word

#### Scenario: New question while paused
- **WHEN** an answer is paused and the user asks a new question
- **THEN** the paused answer is dropped and the new one is made

### Requirement: Sleep and wake
« mets-toi en veille » SHALL keep hands-free listening on but ignore every recording except « reviens », which SHALL end sleep (nothing is sent to Gemma while asleep, so transcript-only phrases cannot wake it). The window SHALL show « En veille — dis « reviens » » with a Réveiller button. Sleep SHALL end when hands-free listening is turned off.

#### Scenario: A conversation nearby
- **WHEN** the assistant is asleep and people talk near the microphone
- **THEN** nothing is sent to Gemma and nothing is answered

#### Scenario: Wake
- **WHEN** the assistant is asleep and the user says « reviens »
- **THEN** sleep ends and the next question is answered

### Requirement: Feedback
A command that runs SHALL show a short notice (for example « Commande : pause ») for about 2 s and play a soft click. It SHALL NOT be spoken, and SHALL NOT be added to the conversation or its history. « quelles sont les commandes » SHALL show the command list until it is closed.

#### Scenario: Stop
- **WHEN** the user says « stop » during an answer in hands-free mode
- **THEN** the voice and the answer stop, « Commande : arrêt » shows briefly, listening goes on, and the history has no new exchange

### Requirement: Training on the user's voice
« Entraîner les commandes » SHALL step through the commands, asking the user to say each one twice. A command not recognized SHALL show what was heard and offer its synonyms to try instead. Training SHALL pause hands-free listening, and can be stopped at any time, keeping what was trained.

#### Scenario: Not recognized
- **WHEN** both samples of « stop » come out as something else
- **THEN** the step shows what was heard and suggests « silence », « assez » or « tais-toi »

### Requirement: Trained thresholds
A command recognized on both training samples SHALL get its own threshold: the lower of its two confidences minus 0.1, kept between 0.6 and 0.9. Thresholds SHALL be saved in `voice-commands.json`, without any audio, and used at once.

#### Scenario: Recognized twice
- **WHEN** the user trains « pause » and both samples are recognized at 0.93 and 0.97
- **THEN** « pause » gets a threshold of 0.83, and the training moves on to the next command

### Requirement: Option and model availability
Réglages SHALL offer « Commandes vocales », on by default and remembered. When the command model (`COMMAND_MODEL`, by default `models\commands\vosk-model-small-fr-0.22`) is missing or cannot load, the option SHALL stay usable, with only the transcript fallback, and its tooltip SHALL say that the model is missing and how to get it. With the option off, every recording SHALL go to Gemma as before.

#### Scenario: Option off
- **WHEN** « Commandes vocales » is off and the user says « pause »
- **THEN** « pause » is sent to Gemma like any other recording
