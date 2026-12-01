# user-profiles Specification

## Purpose
Gives each person whose voice the app recognises their own assistant settings, remembered between runs, and switches to them when that person speaks, while the window and the computer's own choices stay shared.

## Requirements

### Requirement: Per-person settings
These remembered settings SHALL belong to each person:
- voice, Découpage, Réactivité, expressions;
- relay, web search, page reading, automatic search, memory citations;
- conversation mode, acknowledgement, transcription;
- the voice display style and its colour, the face's avatar file and its built-in head;
- the assistant's name, its sex, its character and « tu » or « vous »;
- the person's own sex, the profile card (« À propos ») and the onboarding's progress.

A person's settings saved before display styles existed SHALL keep their look: face on gives Visage, face off gives Onde. A person who has not chosen the assistant's name, sex, character or « tu »/« vous » SHALL get the computer's values (`ASSISTANT_NAME`, `ASSISTANT_SEX`, `ASSISTANT_CHARACTER_PROMPT`, `ASSISTANT_TUTOIEMENT`), and a later change of those values SHALL reach them.

#### Scenario: Each person's voice
- **WHEN** François has chosen a male voice and Marie a female voice, and Marie asks a question right after François
- **THEN** François's answer is read with the male voice and Marie's with the female voice

#### Scenario: Each person's display
- **WHEN** François has chosen Œil and Marie Orbe, and Marie's voice is recognised
- **THEN** the record card switches to the orb

#### Scenario: Old settings kept
- **WHEN** the app starts with settings saved by an older version where the face was off
- **THEN** the display style is Onde

#### Scenario: Each person's assistant
- **WHEN** Marie named her assistant Léa and François never chose a name, and `ASSISTANT_NAME` is Georges
- **THEN** Marie's answers are made by Léa and François's by Georges

#### Scenario: Computer's value followed
- **WHEN** François never chose a name and `ASSISTANT_NAME` is changed to Albert
- **THEN** François's assistant is called Albert after the restart

### Requirement: Shared settings
All other remembered settings SHALL stay shared by the computer: window layout, hands-free, live preview, notification area, voice list address, voice commands, speaker recognition, the registration offer, and the server settings.

#### Scenario: Layout is shared
- **WHEN** François widens the side bar and then Marie becomes the active profile
- **THEN** the side bar keeps the width François gave it

### Requirement: Active profile
At any time the app SHALL have one active profile: a recognised person, or the guest. The window SHALL show the active profile's first name, or « Invité », and the settings it shows SHALL be the active profile's settings.

#### Scenario: Shown in the window
- **WHEN** Marie's profile is active
- **THEN** the window shows « Marie » as the active profile, and Réglages shows Marie's settings

### Requirement: Guest settings
The guest SHALL use the computer's own settings, which are the settings remembered before this capability existed. At start the active profile SHALL be the guest. When no voice profile exists, or speaker recognition is off, the app SHALL behave exactly as before this capability.

#### Scenario: First start after the update
- **WHEN** the app starts for the first time after the update, with preferences remembered from before
- **THEN** the guest is active and every setting is as it was before the update

#### Scenario: No voice profile
- **WHEN** no voice profile exists and the user changes the voice
- **THEN** the change is remembered for the guest, as before this capability

### Requirement: Switch on a recognised voice
When the speaker of a Répondre recording is recognised as a person other than the active profile, that person SHALL become the active profile before their answer is produced. Their answer SHALL then use their settings. An unknown speaker, a recording too short to identify, or a recognition that failed or timed out SHALL leave the active profile unchanged.

#### Scenario: First question after launch
- **WHEN** the app has just started with the guest active, and François, who has a voice profile, asks a question
- **THEN** François becomes the active profile, and the answer uses his voice and his relay and web search choices

#### Scenario: Speaker changes
- **WHEN** François is active and Marie asks a question
- **THEN** Marie becomes the active profile and her answer uses her settings

#### Scenario: Short reply keeps the profile
- **WHEN** Marie is active and someone answers « Oui » to a search confirmation
- **THEN** Marie stays the active profile

#### Scenario: Unknown visitor
- **WHEN** François is active and a visitor without a profile asks a question
- **THEN** François stays the active profile and the answer uses his settings

### Requirement: Settings in use at a switch
A switch SHALL NOT change an answer already being produced or spoken. If a per-person setting cannot change while busy, the new profile's value SHALL apply as soon as it can.

#### Scenario: Switch while the previous answer is spoken
- **WHEN** François's answer is still being read aloud and Marie's next question switches the profile
- **THEN** the rest of François's answer keeps his voice, and Marie's answer uses hers

### Requirement: Changes go to the active profile
Changing a per-person setting, in the window or through the control point, SHALL change it for the active profile only, and it SHALL be remembered for that profile between runs. Changing a shared setting SHALL change it for everyone.

#### Scenario: Marie turns relay off
- **WHEN** Marie is active and turns relay off, then François becomes active
- **THEN** relay is on for François, and when Marie becomes active again relay is off

### Requirement: New profile settings
A newly enrolled voice SHALL start with a copy of the settings in force when it is created. A voice profile that has no settings yet, such as one enrolled before this capability or by the other app, SHALL get a copy of the guest settings the first time it becomes active.

#### Scenario: Enrolled earlier
- **WHEN** François's voice was enrolled before the update and he is recognised for the first time after it
- **THEN** François becomes active with a copy of the guest settings, and later changes he makes stay his own

### Requirement: Choose the profile by hand
The user SHALL be able to choose the active profile in the window, from the recognised voices and « Invité », without speaking. It SHALL take effect as a switch on a recognised voice does.

#### Scenario: Pick Marie
- **WHEN** the user picks « Marie » in the active profile menu
- **THEN** Marie becomes the active profile and Réglages shows her settings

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

### Requirement: Greeting option
Réglages SHALL have a « Saluer au démarrage » option, on by default, shared by the computer and remembered between runs. When it is off, nothing is said at launch.

#### Scenario: Turned off
- **WHEN** the user turns « Saluer au démarrage » off and restarts the app
- **THEN** the app starts silently

### Requirement: Greeting does not block listening
With Mains libres on, listening SHALL start at launch as before. The assistant's own greeting SHALL NOT be taken as a question, and speaking over it SHALL stop it, as speaking over an answer does.

#### Scenario: User talks over the greeting
- **WHEN** the user starts asking a question while the greeting is being said
- **THEN** the greeting stops and the question is answered

### Requirement: Profile settings storage
Each profile's settings SHALL be stored locally, next to the computer's preferences, keyed by the voice profile's id, never by first name, so a rename keeps them. They SHALL NOT be sent to any service, except that the profile card, the person's sex and the assistant's identity SHALL be given to the models as part of that person's prompts, and the onboarding's answers to the long-term memory. An unreadable settings file SHALL fall back to the guest settings without stopping the app.

#### Scenario: Rename keeps the settings
- **WHEN** « François » is renamed « Frank »
- **THEN** Frank keeps François's settings, his card and his onboarding progress

#### Scenario: Remembered between runs
- **WHEN** Marie set the reactivity to « Rapide », the app restarts, and Marie asks a question
- **THEN** her answer is produced with « Rapide »

#### Scenario: Card stays local otherwise
- **WHEN** Marie's card is filled and François is the active profile
- **THEN** no request made for François holds Marie's card

### Requirement: Spoken welcome on recognition
When the speaker of a Répondre question is recognised and has not been welcomed since the app started or since another person was welcomed, the assistant SHALL say a welcome with that person's first name before the answer, in that person's voice. The window SHALL show the same welcome as a notice; when reading aloud is off, only the notice SHALL be shown.

#### Scenario: Recognised after launch
- **WHEN** François, whose voice is enrolled, asks his first question after the app starts
- **THEN** the assistant says a welcome such as « Content de te revoir, François ! » before the answer, and the window shows it

#### Scenario: Same person again
- **WHEN** François asks a second question right after the first
- **THEN** no welcome is said

#### Scenario: Another person
- **WHEN** Marie asks a question after François was welcomed
- **THEN** Marie is welcomed by name, and François is welcomed again the next time he speaks after her

#### Scenario: Own phrase
- **WHEN** the user sets the welcome phrases to « Salut {prenom}, c'est {nom}. » and François is recognised
- **THEN** the assistant says « Salut François, c'est Georges. »

#### Scenario: Person's own assistant name
- **WHEN** the welcome phrase holds {nom} and Marie, who named her assistant Léa, is recognised
- **THEN** the welcome says Léa, not Georges

### Requirement: Welcome phrases setting
The welcome SHALL come from the `WELCOME_TEXT` setting: phrases separated by « | », where {prenom} is the person's first name, {bonjour} « Bonjour » or « Bonsoir », and {nom} the assistant's name. When the setting is empty, the built-in phrases SHALL be used. The same phrase SHALL NOT be said twice in a row.

#### Scenario: Built-in phrases
- **WHEN** the setting is empty and François is welcomed twice, with Marie in between
- **THEN** each welcome holds « François », and the two differ

### Requirement: Name said once
When the welcome is said, Gemma's prompts for that answer (its direct answer, the answer from the audio and the relay opener) SHALL NOT receive the speaker's name, and the relay continuation SHALL receive it as context only. No prompt SHALL ask the model to greet the speaker by name.

#### Scenario: No double greeting
- **WHEN** François is welcomed before his answer
- **THEN** the opener's prompt does not hold his name, and the continuation's gives it as context only

### Requirement: Active profile in the bottom menu
The bottom menu of the side bar SHALL start with the active profile, above « Assistant »: its first name, or « Invité », updated at every switch. Clicking it SHALL unfold « Invité » and the recognised voices just above it, and picking one SHALL make it the active profile, as the top chip's menu does, and fold the menu.

#### Scenario: Shown above Assistant
- **WHEN** François is recognised
- **THEN** the bottom menu shows « François » above « Assistant »

#### Scenario: Pick from the bottom menu
- **WHEN** the user clicks the profile in the bottom menu and picks « Invité »
- **THEN** the guest becomes the active profile, the bottom menu shows « Invité », and the choices fold

### Requirement: Assistant name sent to the proxy
Every chat request to the LiteLLM proxy SHALL carry the header `X-Assistant-Name` with the active person's assistant name, percent-encoded UTF-8, read when the request is sent. A blank name SHALL send no header.

#### Scenario: Accented name
- **WHEN** the active person named the assistant « Hélène » and asks a question
- **THEN** the request carries `X-Assistant-Name: H%C3%A9l%C3%A8ne`

#### Scenario: Renamed assistant
- **WHEN** the assistant is renamed « Georges » between two questions
- **THEN** the second request carries `X-Assistant-Name: Georges`
