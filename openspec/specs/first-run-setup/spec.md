# first-run-setup Specification

## Purpose
Guides a person through getting the app working on a new computer: microphone, server, voice and the optional Google
sign-in, each with a clear status, before the first question.

## Requirements

### Requirement: When « Mise en route » shows
« Mise en route » SHALL open over the main window on the first start of the app on a computer, before the greeting.
Once finished or closed, it SHALL NOT open again by itself. Outils SHALL offer « Mise en route » to open it again at
any time. While it is open, the greeting and relances SHALL wait.

#### Scenario: First start
- **WHEN** the app starts for the first time on a computer
- **THEN** « Mise en route » opens on its first step and nothing is said until it is closed

#### Scenario: Later starts
- **WHEN** the user finished « Mise en route » and restarts the app
- **THEN** it does not open, and the greeting is said as usual

#### Scenario: Reopen from Outils
- **WHEN** the user clicks « Mise en route » in Outils
- **THEN** it opens on its first step

### Requirement: Setup steps
« Mise en route » SHALL show, in order: Micro, Serveur, Voix, Google (only when notebooks are offered by the proxy) and
Terminé, with the current step marked. Every step SHALL have « Précédent » (except the first), « Suivant » and
« Passer ». « Terminer » on the last step, or closing it, SHALL end it and remember that it was done.

#### Scenario: Skip a step
- **WHEN** the user clicks « Passer » on Serveur
- **THEN** Voix is shown, and the server checks keep running in the background

#### Scenario: No notebooks
- **WHEN** the proxy offers no notebooks
- **THEN** the steps are Micro, Serveur, Voix and Terminé

### Requirement: Microphone step
The Micro step SHALL list the capture devices with « Par défaut (Windows) » first, show a live level meter for the one
chosen, and say plainly whether it works. When access is denied, it SHALL explain how to allow it and offer
« Ouvrir les paramètres du micro » and « Réessayer ».

#### Scenario: Level shown
- **WHEN** the user speaks with the Micro step open
- **THEN** the level meter moves and the step reads « Le micro fonctionne. »

#### Scenario: Access denied
- **WHEN** Windows refuses the microphone to desktop apps
- **THEN** the step reads that access is blocked, and « Ouvrir les paramètres du micro » opens the Windows microphone privacy page

### Requirement: Microphone choice
The chosen microphone SHALL be used for every recording, hands-free listening and enrolment. It SHALL be remembered,
shared by the computer, and also offered in Réglages › Écoute. When the chosen device is missing, the app SHALL use the
Windows default and say so once.

#### Scenario: Headset chosen
- **WHEN** the user chooses the headset microphone and asks a question
- **THEN** the question is recorded from the headset, and it is still chosen after a restart

#### Scenario: Device unplugged
- **WHEN** the chosen microphone is unplugged and the app starts
- **THEN** recordings use the Windows default and an information line says the chosen micro is missing

### Requirement: Server step
The Serveur step SHALL run the existing checks and show one plain line per service (Modèle de réponse, Transcription,
Voix, Recherche web) with ✓ or ✗ and, for a failure, what to do. It SHALL offer « Relancer » and « Ouvrir Outils ›
Serveur ».

#### Scenario: Wrong key
- **WHEN** LiteLLM answers 401 during the checks
- **THEN** the step shows ✗ for the services through LiteLLM with « La clé d'accès au serveur est refusée : vérifie LITELLM_API_KEY dans Outils › Serveur. »

### Requirement: Voice step
The Voix step SHALL let the user choose the assistant's voice among those offered and « Écouter un exemple », which
says a short sample sentence in that voice. The choice SHALL be the same setting as in Assistant › Voix.

#### Scenario: Hear a sample
- **WHEN** the user picks a voice and clicks « Écouter un exemple »
- **THEN** the sample sentence is spoken in that voice and the voice stays chosen

### Requirement: Google step
The Google step SHALL show whether NotebookLM is signed in and offer « Se connecter à Google » on the same path as the
existing sign-in. It SHALL be optional.

#### Scenario: Already signed in
- **WHEN** the proxy reports the NotebookLM login as valid
- **THEN** the step shows « Connecté » and « Suivant »
