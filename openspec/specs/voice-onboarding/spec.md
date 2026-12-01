# voice-onboarding Specification

## Purpose
Gets to know a newly registered person by voice: who they are, how they want their assistant to be, and how to use the voice commands. It runs in steps that can be skipped, put off and resumed.

## Requirements

### Requirement: Onboarding starts after a new profile
When a voice profile has just been created, by spoken enrolment with the three sentences or in the window, the assistant SHALL start the onboarding for that person, who SHALL be the active profile. It SHALL announce it in one sentence that says it can be skipped, then start the first unfinished step.

#### Scenario: After a spoken enrolment
- **WHEN** Marie finishes reading the three enrolment sentences
- **THEN** the assistant says « C'est noté, Marie. », then that it would like to get to know her and that she can say « passer » or « plus tard » at any time, then asks the first question about her

#### Scenario: After an enrolment in the window
- **WHEN** Paul is added in Voix reconnues and his three recordings are saved
- **THEN** Paul becomes the active profile and the onboarding starts by voice

### Requirement: Onboarding put off for a profile made from the conversation
A profile created from the conversation in « Demander le prénom » mode SHALL NOT start the onboarding right away. Its onboarding SHALL count as paused, and SHALL be offered as an unfinished onboarding is, from the next session in which that person is recognised.

#### Scenario: After a profile made from the conversation
- **WHEN** Marie's profile has just been saved after she gave her name
- **THEN** the onboarding does not start in this session, and the next time she is recognised after the app restarts, after the welcome, the assistant asks whether to get to know each other

### Requirement: Ordered steps
The onboarding SHALL run its steps in this order: about you, your assistant, voice commands. Each step SHALL be marked done for the profile when it ends, whether it was completed or skipped. A step already done SHALL NOT be asked again unless the person starts it again by hand.

#### Scenario: Steps in order
- **WHEN** Marie completes « about you »
- **THEN** the assistant moves on to « your assistant », then to « voice commands »

### Requirement: Replies during the onboarding
While the onboarding is open, every recording SHALL be taken as the reply to the current question and SHALL NOT be answered as a question nor stored as an exchange. « passer » SHALL skip the current question or choice, « plus tard » SHALL pause the onboarding, and « annuler » SHALL stop it. Voice commands SHALL NOT run, except during their own training.

#### Scenario: Skip a question
- **WHEN** the assistant asks « Où habites-tu ? » and Marie says « Passer »
- **THEN** nothing is saved for that question and the next question is asked

#### Scenario: Put off
- **WHEN** Marie says « Plus tard » during « your assistant »
- **THEN** the assistant says it will continue another time, the steps already done stay done, and the app goes back to answering questions

#### Scenario: Stop
- **WHEN** Marie says « Annuler »
- **THEN** the onboarding ends, what was already saved is kept, and it is not offered again on its own

### Requirement: Silence pauses the onboarding
When no reply comes within 60 seconds of a question, the onboarding SHALL pause as « plus tard » does, without saying anything.

#### Scenario: Person walked away
- **WHEN** the assistant asks a question and nobody speaks for 60 seconds
- **THEN** the onboarding pauses silently and listening goes back to questions

### Requirement: Unfinished onboarding offered again
An onboarding that was paused, not stopped, SHALL be offered again once per session, after the welcome, the next time that person is recognised. « oui » SHALL resume at the first unfinished step. « non » SHALL wait until the next session. « ne plus demander » SHALL stop offering it.

#### Scenario: Resume next day
- **WHEN** Marie paused during « your assistant » yesterday and her voice is recognised today
- **THEN** after the welcome the assistant asks whether to finish getting to know each other, and « oui » resumes at « your assistant »

#### Scenario: Never again
- **WHEN** Marie answers the offer with « Ne me le demande plus »
- **THEN** it is not offered again, and it can still be started from Voix reconnues

### Requirement: About you step: the person's sex
The about-you step SHALL first ask whether the person is a man or a woman. « homme » or « femme » SHALL be saved as the person's sex on their profile. « passer » SHALL leave it unset. It SHALL NOT be sent to the long-term memory.

#### Scenario: Woman
- **WHEN** the assistant asks « Tu es un homme ou une femme ? » and Marie answers « Une femme »
- **THEN** Marie's profile records her as a woman, and Voix reconnues shows it

#### Scenario: Not said
- **WHEN** Paul answers « Passer »
- **THEN** his sex stays unset and the next question is asked

### Requirement: About you step
After the sex, the step SHALL ask the questions of `ONBOARDING_ABOUT_QUESTIONS` one by one (by default: what the person does, where they live, what they like to do, anything that helps the assistant help them). Each answer SHALL be acknowledged in a few words and saved as the requirements below say.

#### Scenario: Questions asked
- **WHEN** the step starts with the default questions
- **THEN** the assistant asks four short questions, one at a time, each after the previous answer

#### Scenario: Questions changed
- **WHEN** `ONBOARDING_ABOUT_QUESTIONS` holds two questions separated by `|`
- **THEN** only those two are asked

### Requirement: Answers on the profile card
Each answer of the about-you step SHALL be added to the person's profile card (« À propos ») as one line naming the question's topic, written as the person said it.

#### Scenario: Card filled
- **WHEN** Marie answers « Je suis infirmière à Lévis » to the first question
- **THEN** her card in Voix reconnues shows a line with « Je suis infirmière à Lévis »

### Requirement: Answers sent to the memory
Each answer of the about-you step SHALL also be sent to the long-term memory as a note that names the person, with the question as context, so later answers can use it. Nothing SHALL be sent for a skipped question. A memory failure SHALL NOT stop the onboarding.

#### Scenario: Remembered
- **WHEN** Marie said she is a nurse during the onboarding, and later asks « Qu'est-ce que tu sais de moi ? »
- **THEN** the answer can say that she is a nurse

#### Scenario: Memory down
- **WHEN** the memory proxy fails while an answer is sent
- **THEN** the answer stays on the card, the failure is written in the log, and the next question is asked

### Requirement: The profile card
Each recognised voice SHALL have an « À propos » text, empty by default, and a sex (homme, femme or not said, by default not said), both shown and editable in Voix reconnues, which SHALL also show « Au service depuis le {date} », the day the voice was enrolled (not editable). When that person is the active profile, the card SHALL be given to the models with every answer as context about the speaker. An empty card SHALL add nothing.

#### Scenario: Card edited by hand
- **WHEN** François writes « J'ai deux chats » on his card and asks « Que devrais-je acheter à l'animalerie ? »
- **THEN** the answer's prompt holds his card, and the answer can mention the cats

#### Scenario: Another person speaks
- **WHEN** Marie is recognised after François
- **THEN** François's card is no longer in the prompt, and Marie's is

### Requirement: Your assistant step: name
The step SHALL first say the assistant's current name for this person and ask what they want to call it. The name heard SHALL be said back for confirmation. « garde-le » or « passer » SHALL keep the current name. The name SHALL be saved for this person only.

#### Scenario: Renamed
- **WHEN** Marie says « Appelle-toi Léa » and then « Oui » to the confirmation
- **THEN** the assistant answers Marie as Léa from then on, while François still talks with Georges

### Requirement: Your assistant step: sex
After the name, the step SHALL ask whether the assistant is a man or a woman. « homme » or « femme » SHALL be saved as this person's assistant sex, and this person's built-in face SHALL switch to the matching head (Homme or Femme). « passer » SHALL keep the current value.

#### Scenario: Woman assistant
- **WHEN** Marie named her assistant Léa and answers « Une femme »
- **THEN** Léa speaks of herself in the feminine to Marie, and Marie's built-in face becomes Femme

#### Scenario: Kept
- **WHEN** François answers « Passer »
- **THEN** his assistant keeps the computer's sex (`ASSISTANT_SEX`) and his face is unchanged

### Requirement: Your assistant step: character
The step SHALL then offer a few characters in one sentence (for example calm, playful, direct, warm), and accept one of them or the person's own description. A description SHALL be turned into a short character instruction. The result SHALL be saved as this person's character.

#### Scenario: Preset
- **WHEN** Marie answers « Plutôt drôle »
- **THEN** her assistant's character becomes the playful one, and the next answers follow it

#### Scenario: Own words
- **WHEN** Marie answers « Quelqu'un de patient qui m'explique simplement »
- **THEN** her character becomes an instruction to be patient and explain simply, shown in Assistant › Identité

### Requirement: Your assistant step: tu or vous
The step SHALL ask whether the person prefers « tu » or « vous », and save the choice for this person.

#### Scenario: Vouvoiement
- **WHEN** Marie answers « Vouvoie-moi »
- **THEN** the answers to Marie use « vous », and the answers to François still use « tu »

### Requirement: Your assistant step: voice
The step SHALL let the person hear the available voices, one at a time, each saying a short sample with its number, and choose one by its number or by agreeing right after it. Voices whose name matches the assistant's sex (female / femme, male / homme) SHALL be offered first; all voices SHALL still be offered. The chosen voice SHALL become this person's voice. With one voice or none, this part SHALL be skipped.

#### Scenario: Choose the second voice
- **WHEN** two voices are offered and Marie says « La deuxième » after hearing both
- **THEN** the second voice becomes Marie's voice and the assistant says its next sentence with it

#### Scenario: Matching voices first
- **WHEN** the assistant is a woman and the voices are « Male-standard » and « female-standard »
- **THEN** « female-standard » is offered as voice 1 and « Male-standard » as voice 2

#### Scenario: Only one voice
- **WHEN** the voice list has a single voice
- **THEN** the step ends after « tu » or « vous » without offering voices

### Requirement: Voice commands step
The step SHALL explain in a few sentences that short commands act at once, then go through stop, pause, continue, redis and the help command (« quelles sont les commandes »). For each one it SHALL say what it does and ask the person to say it twice. Each command recognised on both tries SHALL get a trained threshold, as the window's training gives. The step SHALL end by saying which phrase lists all the commands (« quelles sont les commandes »).

#### Scenario: Command trained
- **WHEN** the assistant asks Marie to say « pause » twice and both are recognised
- **THEN** « pause » gets a trained threshold and the assistant moves on to « continue »

#### Scenario: Not recognised
- **WHEN** both of Marie's tries of « stop » come out as something else
- **THEN** the assistant says what it heard and suggests saying « silence » or « assez » instead, once, then moves on

### Requirement: Commands explained without the model
When the voice commands option is off or the command model is unavailable, the voice commands step SHALL only explain the commands and SHALL NOT ask the person to say them.

#### Scenario: Model missing
- **WHEN** the command model is not installed
- **THEN** the assistant explains stop, pause, continue, redis and « quelles sont les commandes », and the step ends without training

### Requirement: Onboarding banner
While the onboarding is open, the window SHALL show a banner with the step, the current question or the command to say, and the buttons « Passer », « Plus tard » and « Annuler », which SHALL act like the matching spoken replies.

#### Scenario: Click instead of speaking
- **WHEN** the assistant asks « Où habites-tu ? » and Marie clicks « Passer »
- **THEN** the next question is asked, as if she had said « passer »

### Requirement: Start the onboarding by hand
Each profile in Voix reconnues SHALL have « Faire connaissance ». It SHALL make that profile active and start the onboarding at its first unfinished step, or from the beginning when every step is done.

#### Scenario: Finish later
- **WHEN** Marie skipped the commands step and clicks « Faire connaissance » on her profile
- **THEN** Marie becomes active and the assistant starts the voice commands step

### Requirement: Nothing else speaks during the onboarding
While the onboarding is open, relances SHALL NOT be said, and the startup greeting and welcomes SHALL NOT interrupt it.

#### Scenario: No relance
- **WHEN** the silence timer of the relances runs out during the onboarding
- **THEN** no relance is said
