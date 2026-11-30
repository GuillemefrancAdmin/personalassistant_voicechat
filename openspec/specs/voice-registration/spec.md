# voice-registration Specification

## Purpose
Lets a person the app does not recognise create a voice profile by talking to the assistant: the app offers it once per session, and the whole enrolment can be done by voice, without the mouse.

## Requirements

### Requirement: When the offer is made
The offer SHALL be made after the answer to an unknown speaker's question has been spoken, and only when all of these hold:
- the voice was compared with the profiles and not recognised;
- the question was heard: its transcript has words;
- speaker recognition is on and its model is available;
- the « Proposer un profil aux nouvelles voix » option is on;
- no offer was made yet in this session;
- no enrolment is in progress.

The first question SHALL always be answered first.

#### Scenario: Visitor asks a question
- **WHEN** a visitor without a profile asks « Quelle heure est-il ? » for the first time since the app started
- **THEN** the assistant answers the question, then says « Je ne reconnais pas ta voix. Veux-tu créer un profil ? »

#### Scenario: Short recording
- **WHEN** an unknown voice says only « Oui » to a search confirmation
- **THEN** no offer is made

#### Scenario: Recognition off
- **WHEN** speaker recognition is off and someone asks a question
- **THEN** no offer is made

#### Scenario: A sound with no words
- **WHEN** a sigh or a noise long enough to be sent has an empty transcript
- **THEN** no offer is made

### Requirement: Offer when there is no profile yet
When no voice profile exists yet, the first Répondre question of a session SHALL count as an unknown voice for the offer, so the first person can register.

#### Scenario: First use
- **WHEN** no profile exists and someone asks their first question after installing the app
- **THEN** the answer is spoken, then the assistant offers to create a profile

### Requirement: Replies to the offer
The next recording after the offer SHALL be taken as the reply:
- « oui » starts the spoken enrolment;
- « non » closes the offer until the next start;
- « ne plus demander » turns the offer option off, remembered between runs.

Anything else SHALL close the offer and be handled as an ordinary question. No reply within 30 seconds SHALL close the offer silently.

#### Scenario: Yes
- **WHEN** the visitor answers « Oui » to the offer
- **THEN** the assistant asks « Comment t'appelles-tu ? »

#### Scenario: No
- **WHEN** the visitor answers « Non merci »
- **THEN** the assistant acknowledges briefly, and no offer is made again until the app restarts

#### Scenario: Never again
- **WHEN** the visitor answers « Ne me le demande plus »
- **THEN** the option is turned off, and no offer is made after a restart either

#### Scenario: A question instead
- **WHEN** the visitor answers the offer with « Et la météo demain ? »
- **THEN** the offer closes and the question is answered

### Requirement: First name by voice
After « oui », the assistant SHALL ask for the first name, take it from the transcript of the reply, and say it back for confirmation (« Je t'appelle Marie, c'est bien ça ? »).
- A « non » SHALL ask for the name again, at most three times.
- A name the voice profiles would refuse SHALL be explained aloud and asked for again.
- « annuler » at any step SHALL end the enrolment and save nothing.

#### Scenario: Name confirmed
- **WHEN** the visitor says « Je m'appelle Marie » and then « Oui » to « Je t'appelle Marie, c'est bien ça ? »
- **THEN** the assistant moves on to the sentences with the name « Marie »

#### Scenario: Name already used
- **WHEN** the visitor gives « François », which another profile already has
- **THEN** the assistant says that name is already used and asks for another one

#### Scenario: Cancel
- **WHEN** the visitor says « Annuler » while the name is being asked
- **THEN** the enrolment ends, nothing is saved, and the app goes back to answering questions

### Requirement: Sentences by voice
The assistant SHALL ask the person to read the three enrolment sentences one by one. It SHALL say each sentence and show it in the window, and each recording SHALL be checked as the window's enrolment does.
- A recording that is too short SHALL be asked for again aloud.
- After the third valid recording, the profile SHALL be saved, become the active profile, and be greeted by name.
- The onboarding SHALL then start for the new profile (see voice-onboarding).

#### Scenario: Profile created by voice
- **WHEN** Marie reads the three sentences, each with about 3 seconds of speech
- **THEN** the assistant says « C'est noté, Marie. », « Marie » appears in Voix reconnues, Marie is the active profile, and the onboarding starts

#### Scenario: Sentence too short
- **WHEN** one recording holds less than 2 seconds of speech
- **THEN** the assistant asks for that sentence again, and nothing is saved until it is valid

### Requirement: Offer banner in the window
While the offer is open, the window SHALL show a banner with « Créer un profil », « Plus tard » and « Ne plus demander ». The buttons SHALL act like the matching spoken replies. During the spoken enrolment, the window SHALL show the step, the first name and the sentence to read, and an « Annuler » button.

#### Scenario: Click instead of speaking
- **WHEN** the offer is open and the user clicks « Créer un profil »
- **THEN** the spoken enrolment starts as if they had said « oui »

### Requirement: Offer option
Réglages SHALL have a « Proposer un profil aux nouvelles voix » option. It SHALL be on by default, shared by the computer, and remembered between runs.

#### Scenario: Turned off in Réglages
- **WHEN** the user turns the option off and an unknown voice asks a question
- **THEN** the question is answered and no offer is made
