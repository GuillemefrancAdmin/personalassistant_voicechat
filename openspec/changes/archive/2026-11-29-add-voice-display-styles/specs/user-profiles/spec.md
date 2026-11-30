# Spec Delta

## MODIFIED Requirements

### Requirement: Per-person settings
These remembered settings SHALL belong to each person:
- voice, Découpage, Réactivité, expressions;
- relay, web search, page reading, automatic search, memory citations;
- conversation mode, acknowledgement, transcription;
- the voice display style and its colour, the face's avatar file and its built-in head.

A person's settings saved before display styles existed SHALL keep their look: face on gives Visage, face off gives Onde.

#### Scenario: Each person's voice
- **WHEN** François has chosen a male voice and Marie a female voice, and Marie asks a question right after François
- **THEN** François's answer is read with the male voice and Marie's with the female voice

#### Scenario: Each person's display
- **WHEN** François has chosen Œil and Marie Orbe, and Marie's voice is recognised
- **THEN** the record card switches to the orb

#### Scenario: Old settings kept
- **WHEN** the app starts with settings saved by an older version where the face was off
- **THEN** the display style is Onde
