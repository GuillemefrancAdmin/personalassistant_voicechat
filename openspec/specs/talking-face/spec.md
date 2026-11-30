# talking-face Specification

## Purpose
Shows the assistant as a face in the centre of the record card: its lips follow the voice the user hears, and its expression says whether the assistant is idle, listening, thinking or speaking. Drawn locally, with no model and no GPU.

## Requirements

### Requirement: Face in the record card
When the "Visage animé" option is on, the record card SHALL show a 3D head (see `face-avatar`) in its centre, in place of the level waveform, with the Arrêter button centred below. The view SHALL frame the model from the top of the head to the upper chest, so the shoulders are visible, for the built-in heads and for avatars alike. The head SHALL be rendered by the app on the CPU: it SHALL NOT use the graphics card to render it, a network service, or a model inference.

#### Scenario: Face shown at start
- **WHEN** the app starts with "Visage animé" on
- **THEN** the record card shows the 3D head with Arrêter below

#### Scenario: No graphics card work
- **WHEN** the head is animating while the assistant speaks
- **THEN** the graphics card's memory use does not grow because of the head

#### Scenario: Bust framing
- **WHEN** the built-in head or a VRM avatar is shown facing the user
- **THEN** the view shows it from the top of the head to the upper chest, with both shoulders inside the frame and the face no smaller than before this change

#### Scenario: Model without a neck bone
- **WHEN** a model without a neck bone is shown
- **THEN** it is framed as before this change, from its top down a quarter of its height

### Requirement: Visage animé option
The 3D head SHALL be the « Visage » style of the voice display (Assistant › Affichage de la voix), the default style. Its model choice SHALL be shown only while Visage is chosen. When another style is chosen, no head SHALL be drawn. When Onde is chosen, the record card SHALL show the level waveform exactly as without this capability.

#### Scenario: Option off
- **WHEN** the user chooses « Onde » in Affichage de la voix
- **THEN** the record card shows the waveform instead of the face, and the choice is kept after a restart

#### Scenario: Model only for the face
- **WHEN** the user chooses « Orbe »
- **THEN** the Femme / Homme / Choisir un fichier VRM… buttons are hidden, and they come back with « Visage »

### Requirement: Lips follow the voice
While the assistant's voice plays, the head's mouth SHALL take, at each moment, a shape chosen from the sound being heard at that moment: closed (silence and M/B/P), A, E, I, O, U, or F/V, shown as the 3D model's mouth expressions. The shape SHALL change within 0.1 s of the sound it matches, and SHALL be closed within 0.1 s after the voice stops, is stopped with Arrêter or Escape, or is interrupted by the user's speech. It SHALL work with every Voice Studio voice and any spoken language.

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
The head SHALL show one state at a time, the first that applies: speaking (voice or replayed answer playing), listening (recording, or speech detected while hands-free), thinking (an answer or transcription being generated), otherwise idle. Idle: slow breathing movement and a blink every few seconds; listening: facing the user, the microphone waveform small under it; thinking: head turned and tilted a little. In every state its eyes SHALL look at the user.

#### Scenario: Idle
- **WHEN** nothing is being recorded, generated or played
- **THEN** the head moves slightly as if breathing and blinks every few seconds

#### Scenario: Listening
- **WHEN** hands-free listening is on and the user starts speaking
- **THEN** the head shows its listening look and the small waveform under it follows the microphone

#### Scenario: Thinking then speaking
- **WHEN** a question has been sent and the answer's first sound starts
- **THEN** the head turns and tilts a little while the answer is generated, its eyes still on the user, and it goes to speaking at that first sound

### Requirement: Reduced motion
When Windows animations are turned off, the face SHALL NOT breathe, blink or move its eyes on its own; its lips SHALL still follow the voice and its state SHALL still show.

#### Scenario: Animations off
- **WHEN** Windows animations are off and the app is idle
- **THEN** the face stays still

### Requirement: Light on resources
The head SHALL add no delay to the voice: an answer's first sound SHALL be heard at the same time with the face on as with it off. It SHALL be redrawn at least 24 times per second while animating, using on average no more than one logical processor. When the window is minimised, or the head is not visible, it SHALL stop drawing.

#### Scenario: Same latency
- **WHEN** the same question is asked with "Visage animé" on and off
- **THEN** the "Voix → voix" figure is the same within normal variation

#### Scenario: Smooth and light
- **WHEN** the built-in head speaks for 30 s
- **THEN** it is drawn at 24 frames per second or more, and the app uses on average no more than one logical processor for it

### Requirement: Turn the head with the mouse
The user SHALL be able to turn the head by dragging it with the mouse: left and right turn it all the way round, up and down tilt it by at most 35°. The arrow keys SHALL do the same when the head has keyboard focus. A double-click or Home SHALL bring it back to face the user. Lips, blinks and state looks SHALL keep working while it is turned, and the lights SHALL stay in place. The eyes SHALL keep looking at the user, up to 35° sideways and 25° up or down in the head.

#### Scenario: Drag to the side
- **WHEN** the user drags the head to the right
- **THEN** the face turns to the right, following the mouse, its eyes still on the user, and stays turned when the button is released

#### Scenario: Back to facing
- **WHEN** the user double-clicks the turned head
- **THEN** it turns back to face the user
