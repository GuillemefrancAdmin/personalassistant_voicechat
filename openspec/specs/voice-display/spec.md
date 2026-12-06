# voice-display Specification

## Purpose
TBD - created by archiving change add-voice-display-styles. Update Purpose after archive.

## Requirements

### Requirement: Voice display styles
The record card SHALL show the assistant in one of five styles chosen in « Affichage de la voix »: Visage (the 3D head), Œil (a glowing lens), Orbe (a sphere of light), Anneau (a ring of spectrum bars) or Onde (the level waveform). The choice SHALL take effect at once and be remembered. The default SHALL be Visage.

#### Scenario: Choose the eye
- **WHEN** the user chooses « Œil » in Assistant › Affichage de la voix
- **THEN** the record card shows the glowing lens instead of the face, and it is still shown after a restart

#### Scenario: Back to the waveform
- **WHEN** the user chooses « Onde »
- **THEN** the record card shows the level waveform exactly as with the face turned off before

### Requirement: Styles follow the conversation
Œil, Orbe and Anneau SHALL show the face's four states, the first that applies: speaking (voice or replayed answer playing), listening (recording, or speech detected while hands-free), thinking (an answer or transcription being generated), otherwise idle.

#### Scenario: Speaking wins
- **WHEN** the user speaks while an answer is still being read aloud with the Orbe style
- **THEN** the orb shows speaking until the voice stops, then listening

### Requirement: What each state shows
Speaking SHALL follow the loudness of the voice heard, in time with it. Listening SHALL follow the microphone, in a colour distinct from the assistant's. Idle SHALL breathe slowly. Thinking SHALL move without following any sound.

#### Scenario: Idle breathing
- **WHEN** nothing is recorded, generated or played with the Œil style
- **THEN** the lens light rises and falls slowly

#### Scenario: Eye speaks
- **WHEN** the Œil style is shown and an answer is read aloud
- **THEN** the lens brightens and swells with each word and dims in the pauses, in time with the voice heard

#### Scenario: Ring listens
- **WHEN** the Anneau style is shown and the user speaks in hands-free mode
- **THEN** the bars follow the microphone in the listening colour, and go back to idle when the question is sent

#### Scenario: Orb thinks
- **WHEN** the Orbe style is shown and an answer is being generated
- **THEN** its colours swirl until the answer's first sound, then it follows the voice

### Requirement: Display colour
« Affichage de la voix » SHALL offer a colour for Œil, Orbe and Anneau: Auto (each style's own colour: warm amber for Œil, blue-violet for Orbe, orange-magenta for Anneau), Rouge, Ambre, Bleu, Violet or Vert. The colour SHALL apply at once and be remembered. It SHALL NOT be offered for Visage or Onde.

#### Scenario: Blue eye
- **WHEN** the user chooses Œil and the colour Bleu
- **THEN** the lens glows blue

#### Scenario: Auto eye is amber
- **WHEN** the user chooses Œil with the colour Auto
- **THEN** the lens glows warm amber in a light grey housing, and Rouge still gives a red lens

### Requirement: Display reduced motion
When Windows animations are turned off, Œil, Orbe and Anneau SHALL NOT breathe, swirl or turn on their own. They SHALL still follow the voice and the microphone, and show their state by colour.

#### Scenario: Animations off
- **WHEN** Windows animations are off and the app is idle with the Orbe style
- **THEN** the orb stays still

### Requirement: Display light on resources
The styles SHALL add no delay to the voice. They SHALL be redrawn at least 24 times per second while animating, using on average less processor time than the 3D head. They SHALL stop drawing while the window is minimised or the display is not visible.

#### Scenario: Same latency
- **WHEN** the same question is asked with the Œil style and with Onde
- **THEN** the « Voix → voix » figure is the same within normal variation
