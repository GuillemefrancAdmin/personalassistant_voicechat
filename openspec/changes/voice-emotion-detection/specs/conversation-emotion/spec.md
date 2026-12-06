## MODIFIED Requirements

### Requirement: The model chooses the emotion of each answer
With « Émotion de la voix » on and the answer read aloud in Répondre mode, the model SHALL choose the emotion of each answer
from neutre, calme, joyeux, enthousiaste, compatissant and sérieux, at the start of that answer. It SHALL choose from how the
person seems to feel (their words; their voice when the model hears it; and the emotion detected in their voice, given as a
hint, when « Détecter l'émotion dans la voix » found one) and from what the answer says. A voice hint SHALL NOT decide the tone
alone. The first answer of a conversation SHALL start the conversation's emotion from the first thing the person says. The
emotion SHALL be known before any sound of the answer is played. No separate model call SHALL be made for it.

#### Scenario: First question of a conversation
- **WHEN** the user starts a conversation with « J'ai eu ma promotion aujourd'hui ! »
- **THEN** the model chooses an emotion such as joyeux, and the first sentence spoken already uses it

#### Scenario: No emotion given
- **WHEN** the model's answer starts without a valid emotion
- **THEN** speech starts after at most 40 characters with the conversation's current emotion (neutre for a new conversation)

#### Scenario: Voice hint with neutral words
- **WHEN** the person says « Oui, ça va » and the voice hint says sad
- **THEN** the model may choose compatissant, though the words alone are neutral

#### Scenario: Voice hint that does not fit the question
- **WHEN** a tired-sounding voice asks for the weather
- **THEN** the model may keep neutre: the hint informs the choice but does not force it
