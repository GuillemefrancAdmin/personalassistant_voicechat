## MODIFIED Requirements

### Requirement: Status line
Below the record button, the app SHALL show one status line, in French and in sentence case, chosen in this order:
1. "Je t'écoute…" (speech detected)
2. a spinner with "Transcription en cours…" (processing)
3. a recording hint
4. "Mains libres — parle quand tu veux" (listening)
5. "Mains libres — appuie sur Écouter pour commencer l'écoute"
6. "Appuie sur Enregistrer, puis de nouveau pour envoyer"

#### Scenario: Listening idle
- **WHEN** hands-free listening is on and nobody is speaking
- **THEN** the status line reads "Mains libres — parle quand tu veux"

#### Scenario: Processing in French
- **WHEN** a recording is being processed
- **THEN** the status line shows the spinner with "Transcription en cours…"
