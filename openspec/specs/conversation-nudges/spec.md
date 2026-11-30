# conversation-nudges Specification

## Purpose
TBD - created by archiving change add-memory-and-conversation-nudges. Update Purpose after archive.

## Requirements

### Requirement: Relances at launch
When the app has started, if nobody has spoken since launch, the assistant SHALL invite the user to talk `NUDGE_STARTUP_SECONDS` (default 60) after launch, and again at the same interval, at most `NUDGE_STARTUP_COUNT` (default 3) times. It SHALL then wait.

#### Scenario: Nobody speaks
- **WHEN** the app starts and nobody speaks for four minutes
- **THEN** the assistant says a relance at about 60, 120 and 180 seconds after launch, and nothing more

#### Scenario: The user answers the first one
- **WHEN** the user speaks after the first relance
- **THEN** no launch relance follows

### Requirement: Relances after a long silence
After `NUDGE_SILENCE_MINUTES` (default 10) with no speech heard and no answer given, the assistant SHALL say a relance, and again after the same time, at most `NUDGE_SILENCE_COUNT` (default 2) times in a row. It SHALL then wait until someone speaks. Any speech heard, question asked or answer given SHALL start the count again.

#### Scenario: Long quiet afternoon
- **WHEN** the user stops talking for 45 minutes
- **THEN** relances come at about 10 and 20 minutes, then none until the user speaks again

### Requirement: What a relance says
A relance SHALL be one short spoken sentence of at most 20 words, in the assistant's voice and address (tu or vous). The fast model SHALL write it from the user's stored facts (`NUDGE_PROMPT`), as a friendly question about one of them, never the same as the last three relances, never mentioning memory or notes. Producing a relance SHALL store nothing in memory.

#### Scenario: Personal relance
- **WHEN** a memory says the user finished building a 3D printer
- **THEN** a relance can be « Alors, ta nouvelle imprimante 3D, elle tourne bien ? »

### Requirement: General relance when nothing fits
When no stored fact fits, the model fails, or it takes longer than 8 seconds, a phrase from `NUDGE_FALLBACK_TEXT` (several separated by « | », never the same twice in a row) SHALL be said instead.

#### Scenario: Nothing known
- **WHEN** the memory holds no fact about the user
- **THEN** the relance is a general invitation such as « Je suis là si tu as envie de discuter. »

### Requirement: When relances stay quiet
No relance SHALL be said while something is recorded, generated, spoken or replayed, during a spoken registration, an enrolment or a command training, while asleep or paused, when reading aloud is off, or when hands-free listening is off. A relance due at such a time SHALL wait until the moment is free. Relances SHALL also be said while the window is hidden in the notification area.

#### Scenario: Answer in progress
- **WHEN** a relance becomes due while an answer is being read aloud
- **THEN** it is not said during the answer, and the silence count starts again after it

#### Scenario: Window hidden
- **WHEN** the window is hidden in the notification area, hands-free listening is on and the silence lasts 10 minutes
- **THEN** a relance is said

### Requirement: Replying to a relance
A relance SHALL be shown as a notice in the window. The user's next question SHALL be answered with the relance given to the models as the assistant's previous turn, and sent as the memory context.

#### Scenario: Short reply
- **WHEN** the relance was « Alors, ton imprimante 3D, elle tourne bien ? » and the user answers « Oui, très bien. »
- **THEN** the answer is about the printer, and the reply is stored as a fact about the printer

### Requirement: Relances toggle
A remembered « Relances » toggle, on by default, SHALL turn relances on and off. It SHALL be shown in the centre of the window under the voice display, next to the round button. The same option, the timings and the phrases SHALL be in Assistant. Turning it off SHALL cancel any relance not yet said.

#### Scenario: Turned off from the centre
- **WHEN** the user turns « Relances » off under the voice display
- **THEN** no relance is said, the choice is kept after a restart, and the Assistant view shows it off
