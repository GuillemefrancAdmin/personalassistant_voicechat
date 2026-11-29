# Spec Delta

## MODIFIED Requirements

### Requirement: Spoken greeting at launch
When the app has started and its voice is ready, the assistant SHALL say one short introduction sentence in the guest's voice, once per launch. It SHALL greet by the time of day (« Bonjour » before 18 h, « Bonsoir » after), say the assistant's name (`ASSISTANT_NAME`, « Georges » by default) and that it is waiting for questions, use the phrases the user set (`STARTUP_GREETING_TEXT`, the built-in ones when empty), and vary between launches, never repeating the previous phrase. It SHALL NOT be said after a restart made to apply server settings (« Redémarrer » in Serveur, or `restart` without `greet`), nor when speech is unavailable.

#### Scenario: Evening launch
- **WHEN** the user starts the app at 20 h and the voice is ready
- **THEN** the assistant says a sentence such as « Bonsoir, je suis Georges. J'attends tes questions. », and nothing is added to the history

#### Scenario: First reply identifies the speaker
- **WHEN** François answers the greeting with a question
- **THEN** François becomes the active profile and his answer greets him by name

#### Scenario: Restart from Serveur
- **WHEN** the user clicks « Redémarrer » in Serveur
- **THEN** the new copy of the app starts without saying the greeting

#### Scenario: Restart from the side bar
- **WHEN** the user clicks « Redémarrer l'application » in Outils
- **THEN** the new copy of the app says the greeting

#### Scenario: The user's own phrase
- **WHEN** the user sets the greeting phrases to « {bonjour}, ici {nom}, je t'écoute. » in Serveur and the app starts at 9 h
- **THEN** the assistant says « Bonjour, ici Georges, je t'écoute. »

#### Scenario: Voice server down
- **WHEN** Voice Studio cannot be reached at launch
- **THEN** no greeting is said, the app starts normally, and the log notes that the greeting was skipped
