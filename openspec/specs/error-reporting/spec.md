# error-reporting Specification

## Purpose
Makes every problem understandable to the person using the app: errors are shown in plain French with what to do and
buttons to do it, and an unexpected crash is reported instead of silently closing the app.

## Requirements

### Requirement: Error card
An error in the main window SHALL be shown as a card with a short title, a sentence saying what to do, the action
buttons that apply, a close button, and a folded « Détails » section with the technical text. The technical text SHALL
also be written to the log. The card SHALL clear when the next action succeeds or when it is closed.

#### Scenario: Details folded
- **WHEN** an answer fails because LiteLLM cannot be reached
- **THEN** the card reads « Le serveur ne répond pas » with a hint, and « Détails » unfolds the original message

#### Scenario: Close the card
- **WHEN** the user clicks the card's ×
- **THEN** the card disappears and the app stays idle

### Requirement: Known errors explained
The app SHALL recognise at least these causes and show for each a French title, hint and actions: microphone denied or
missing, server unreachable, server timeout, access key refused (HTTP 401/403), model error (other HTTP status), voice
service failure, transcription failure, a conversation file in use. Any other error SHALL get a generic French title
with its text under « Détails ».

#### Scenario: Key refused
- **WHEN** a request to LiteLLM returns 401
- **THEN** the card reads « Clé d'accès refusée » with « Vérifie LITELLM_API_KEY dans Outils › Serveur. » and the actions « Ouvrir Outils › Serveur » and « Vérifications »

#### Scenario: Unknown error
- **WHEN** an error matches no known cause
- **THEN** the card reads « Une erreur est survenue » and its original text is under « Détails »

### Requirement: Error actions
The card's actions SHALL do what they say: « Ouvrir les paramètres du micro » opens the Windows microphone privacy
page, « Réessayer » repeats the failed action (opening the microphone, or the last question), « Vérifications » and
« Ouvrir Outils › Serveur » open Outils on that view, « Ouvrir le journal » opens Outils › Journal.

#### Scenario: Retry the microphone
- **WHEN** the user allowed the microphone in Windows and clicks « Réessayer »
- **THEN** recording starts and the card clears

### Requirement: Crash window
An unexpected error on the window's thread SHALL NOT close the app. The app SHALL write a crash report and open « Un
problème est survenu » with a plain explanation, the report under « Détails », and « Continuer », « Redémarrer »,
« Ouvrir le journal » and « Copier le rapport ».

#### Scenario: Continue after an error
- **WHEN** an unexpected error happens while the user clicks a button
- **THEN** the crash window opens, and « Continuer » closes it with the app still working

#### Scenario: Copy the report
- **WHEN** the user clicks « Copier le rapport »
- **THEN** the report, with keys and tokens removed, is on the clipboard

### Requirement: Crash report after a fatal error
When the app is ended by an error it cannot survive, it SHALL leave a crash report next to the log. On the next start, a
banner SHALL say that the app closed unexpectedly, with « Voir le rapport » (opens Outils › Journal on the report) and
« Ignorer ». Each report SHALL be offered once. Reports SHALL never hold keys or tokens.

#### Scenario: Next start after a crash
- **WHEN** the app crashed and is started again
- **THEN** the banner offers the report once, and it is not offered at the following start
