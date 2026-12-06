# conversation-emotion Specification

## Purpose

Each conversation has an emotion, chosen by the model when the conversation starts, that shapes how its answers sound.

## Requirements

### Requirement: The model chooses the emotion of each answer
With « Émotion de la voix » on and the answer read aloud in Répondre mode, the model SHALL choose the emotion of each answer
from neutre, calme, joyeux, enthousiaste, compatissant and sérieux, at the start of that answer, from how the person seems to
feel (their words, and their voice when the model hears it) and from what the answer says. The first answer of a conversation
SHALL start the conversation's emotion from the first thing the person says. The emotion SHALL be known before any sound of
the answer is played. No separate model call SHALL be made for it.

#### Scenario: First question of a conversation
- **WHEN** the user starts a conversation with « J'ai eu ma promotion aujourd'hui ! »
- **THEN** the model chooses an emotion such as joyeux, and the first sentence spoken already uses it

#### Scenario: No emotion given
- **WHEN** the model's answer starts without a valid emotion
- **THEN** speech starts after at most 40 characters with the conversation's current emotion (neutre for a new conversation)

### Requirement: The emotion follows the person and the answer
The model SHALL be told the conversation's current emotion with every question, and SHALL change it whenever the person's
mood or the content of its answer calls for another emotion, and keep it when nothing does, so the voice does not change
for no reason. The emotion of the latest answer SHALL be saved with the conversation, and reopening the conversation SHALL
go on from it.

#### Scenario: Person's mood changes
- **WHEN** a conversation that is joyeux turns to the death of a pet
- **THEN** the next answer is spoken as compatissant, and it stays compatissant until the mood or the content calls for another

#### Scenario: Answer content calls for another tone
- **WHEN** a calm conversation asks about a serious legal matter
- **THEN** the answer is spoken as sérieux, and the next light question brings it back to calme or neutre

#### Scenario: Nothing changes
- **WHEN** the next question gives no reason to change the tone
- **THEN** the answer keeps the conversation's emotion

#### Scenario: Reopened conversation
- **WHEN** the user reopens yesterday's calme conversation and asks a question
- **THEN** the answer starts from calme

### Requirement: The emotion is heard
The answer SHALL be spoken with the variant of the current voice recorded with the conversation's emotion when Voice Studio
has one (a voice named « <voix> - <émotion> »). Otherwise it SHALL be spoken with the voice itself. In both cases the
wording, the sound tags and the speaking speed SHALL follow the emotion. Variant voices SHALL NOT appear in the voice picker.

#### Scenario: Variant available
- **WHEN** the voice is « Male-standard », the emotion is joyeux, and Voice Studio has « Male-standard - joyeux »
- **THEN** the whole answer is spoken with « Male-standard - joyeux », a little faster than normal

#### Scenario: No variant
- **WHEN** the emotion is compatissant and the voice has no compatissant variant
- **THEN** the answer is spoken with the voice itself, a little slower, in gentle wording

### Requirement: The emotion marker is never shown or spoken
The marker the model writes for the emotion SHALL NOT appear on screen, in the saved history or in the speech. The answer's
stats SHALL show the emotion it was spoken with.

#### Scenario: Marker removed
- **WHEN** the model's answer begins with its emotion marker
- **THEN** the screen and the voice start at the first word of the answer, and the stats show « Émotion joyeux »

### Requirement: Option off
With « Émotion de la voix » off, with reading aloud off, or in Transcrire mode, no emotion SHALL be asked of the model and
answers SHALL be spoken as before.

#### Scenario: Option off
- **WHEN** the user turns « Émotion de la voix » off
- **THEN** the next answer is spoken with the normal voice at normal speed, and no marker is asked for
