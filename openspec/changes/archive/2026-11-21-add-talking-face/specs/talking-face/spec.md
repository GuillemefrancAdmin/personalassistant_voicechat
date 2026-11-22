# Spec Delta

## Purpose

Shows the assistant as a face in the centre of the record card: its lips follow the voice the user hears, and its expression says whether the assistant is idle, listening, thinking or speaking. Drawn locally, with no model and no GPU.

## ADDED Requirements

### Requirement: Face in the record card
When the "Visage animé" option is on, the record card SHALL show a stylised face in its centre, in place of the level waveform, with the round button on its right and the Arrêter button centred below. The face SHALL be drawn by the app on this computer: it SHALL NOT use a network service, a model or the GPU beyond ordinary window drawing.

#### Scenario: Face shown at start
- **WHEN** the app starts with "Visage animé" on
- **THEN** the record card shows the face, the round button on its right and Arrêter below

### Requirement: Visage animé option
The "Réglages" panel SHALL offer a "Visage animé" option, on by default and remembered between runs. When it is off, the record card SHALL show the level waveform exactly as without this capability, and no voice analysis for the face SHALL run.

#### Scenario: Option off
- **WHEN** the user turns "Visage animé" off
- **THEN** the record card shows the waveform instead of the face, and the choice is kept after a restart

### Requirement: Lips follow the voice
While the assistant's voice plays, the face's mouth SHALL take, at each moment, a shape chosen from the sound being heard at that moment: closed (silence and M/B/P), A, E, I, O, U, or F/V. The shape SHALL change within 0.1 s of the sound it matches, and SHALL be closed within 0.1 s after the voice stops, is stopped with Arrêter or Escape, or is interrupted by the user's speech. It SHALL work with every Voice Studio voice and any spoken language.

#### Scenario: Speaking
- **WHEN** an answer is read aloud
- **THEN** the mouth opens and changes shape with the syllables and closes during pauses between sentences

#### Scenario: Stopped
- **WHEN** the user presses Arrêter while the assistant speaks
- **THEN** the mouth closes within 0.1 s

### Requirement: Lips during a replay
During a replay, the face's lips SHALL follow the assistant's answer audio as they do for a live answer. While the user's own recorded question is replayed, the face SHALL show its listening look and its lips SHALL NOT move.

#### Scenario: Replay an exchange
- **WHEN** the user replays an exchange that holds the question recording and the answer
- **THEN** the face listens while the question plays, then its lips follow the answer

### Requirement: Face states
The face SHALL show one state at a time, the first that applies: speaking (the voice or a replayed answer playing), listening (a recording in progress, or speech detected while hands-free listening), thinking (an answer or transcription being generated), otherwise idle. Idle, it SHALL breathe slowly and blink every few seconds; listening, it SHALL look attentive with the microphone waveform small under it; thinking, its eyes SHALL look aside.

#### Scenario: Idle
- **WHEN** nothing is being recorded, generated or played
- **THEN** the face breathes slowly and blinks every few seconds

#### Scenario: Listening
- **WHEN** hands-free listening is on and the user starts speaking
- **THEN** the face shows its listening look and the small waveform under it follows the microphone

#### Scenario: Thinking then speaking
- **WHEN** a question has been sent and the answer's first sound starts
- **THEN** the face looks aside while the answer is generated, and goes to speaking at that first sound

### Requirement: Reduced motion
When Windows animations are turned off, the face SHALL NOT breathe, blink or move its eyes on its own; its lips SHALL still follow the voice and its state SHALL still show.

#### Scenario: Animations off
- **WHEN** Windows animations are off and the app is idle
- **THEN** the face stays still

### Requirement: Light on resources
The face SHALL add no delay to the voice: an answer's first sound SHALL be heard at the same time with the face on as with it off. When the window is minimised, the face SHALL stop drawing.

#### Scenario: Same latency
- **WHEN** the same question is asked with "Visage animé" on and off
- **THEN** the "Voix → voix" figure is the same within normal variation
