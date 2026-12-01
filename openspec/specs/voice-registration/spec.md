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
- the voice may still be asked in this session;
- no enrolment is in progress.

The first question SHALL always be answered first.

#### Scenario: Visitor asks a question
- **WHEN** the mode is « Proposer un profil (trois phrases) » and a visitor without a profile asks « Quelle heure est-il ? » for the first time since the app started
- **THEN** the assistant answers the question, then says « Je ne reconnais pas ta voix. Veux-tu créer un profil ? »

#### Scenario: Visitor asked their name
- **WHEN** the mode is « Demander le prénom » and a visitor without a profile asks « Quelle heure est-il ? » during François's conversation
- **THEN** the assistant answers the question, then says « Je ne reconnais pas ta voix. Comment t'appelles-tu ? »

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
While the offer is open, the window SHALL show a banner with « Créer un profil », « Plus tard » and « Ne plus demander ». The buttons SHALL act like the matching spoken replies. In « Demander le prénom » mode the banner SHALL show « Dis-moi ton prénom. » with « Plus tard » and « Ne plus demander ». During the spoken enrolment, the window SHALL show the step, the first name and, while one is read, the sentence to read, and an « Annuler » button.

#### Scenario: Click instead of speaking
- **WHEN** the offer is open and the user clicks « Créer un profil »
- **THEN** the spoken enrolment starts as if they had said « oui »

#### Scenario: Name question put off by click
- **WHEN** the assistant has asked a new voice for its name and the user clicks « Plus tard »
- **THEN** the flow closes as if the person had said « non », and that voice is not asked again in this session

### Requirement: Offer option
Réglages SHALL have a « Proposer un profil aux nouvelles voix » option. It SHALL be on by default, shared by the computer, and remembered between runs.

#### Scenario: Turned off in Réglages
- **WHEN** the user turns the option off and an unknown voice asks a question
- **THEN** the question is answered and no offer is made

### Requirement: Choice of how a new voice is greeted
Réglages SHALL have an « Accueil d'une nouvelle voix » choice with « Demander le prénom » and « Proposer un profil (trois phrases) ». It SHALL default to « Demander le prénom », be shared by the computer, and be remembered between runs. It SHALL apply only while « Proposer un profil aux nouvelles voix » is on.

#### Scenario: Default
- **WHEN** the app starts for the first time with this change
- **THEN** « Accueil d'une nouvelle voix » is « Demander le prénom »

#### Scenario: Back to the sentences
- **WHEN** the user picks « Proposer un profil (trois phrases) » and an unknown voice asks a question
- **THEN** the assistant makes the yes/no offer, and the enrolment reads the three sentences as before

### Requirement: Name asked directly
In « Demander le prénom » mode the assistant SHALL ask « Je ne reconnais pas ta voix. Comment t'appelles-tu ? » and take the next recording as the reply. A name SHALL be confirmed as in « First name by voice ». « non », « plus tard » or « ne plus demander » SHALL close the flow as the replies to the offer do. A reply with no name in it SHALL close the flow and be answered as an ordinary question.

#### Scenario: Name given
- **WHEN** the visitor answers « Moi c'est Marie » and then « Oui » to « Je t'appelle Marie, c'est bien ça ? »
- **THEN** a profile named « Marie » is saved without any sentence to read

#### Scenario: A question instead of a name
- **WHEN** the visitor answers the name question with « Et la météo demain ? »
- **THEN** the flow closes, that voice is not asked again in this session, and the question is answered

#### Scenario: Not now
- **WHEN** the visitor answers « Non merci »
- **THEN** the assistant says « D'accord, pas de souci. » and that voice is not asked again in this session

### Requirement: Voice print from the conversation
In « Demander le prénom » mode the voice print SHALL be made from the recordings of that person in the flow: the question that started it, the name reply and the confirmation. A recording that does not match the first one's voice SHALL be left out. If less than 3 seconds of speech is kept, the assistant SHALL ask « Dis-moi une phrase sur toi, pour que je retienne ta voix. » once, and SHALL save only with at least 3 seconds.

#### Scenario: Enough speech already
- **WHEN** Marie's question held 3 seconds of speech and she confirms her name
- **THEN** the profile is saved right after « oui », with no extra sentence

#### Scenario: One more sentence
- **WHEN** the question and the replies hold 2 seconds of speech in all
- **THEN** the assistant asks for one sentence about her, and saves the profile after it

#### Scenario: Still too little
- **WHEN** the extra sentence still leaves less than 3 seconds of speech
- **THEN** nothing is saved, the assistant says « Je n'ai pas assez entendu ta voix. On réessaiera une autre fois. », and that voice is not asked again in this session

#### Scenario: Someone else answers
- **WHEN** François answers « Elle s'appelle Marie » in place of the visitor
- **THEN** François's recording is not used for the new voice print

### Requirement: Profile created from the conversation
When the profile is saved, it SHALL become the active profile, the assistant SHALL say « Enchanté, <prénom>. », and the app SHALL go back to answering questions. Its next answer SHALL be in that person's settings, copied from those in force as for any new profile.

#### Scenario: Conversation goes on
- **WHEN** Marie's profile has just been saved from the conversation
- **THEN** the assistant says « Enchanté, Marie. », « Marie » appears in Voix reconnues and is the active profile, and her next question is answered normally

### Requirement: One ask per new voice
In « Proposer un profil (trois phrases) » mode the offer SHALL be made once per session. In « Demander le prénom » mode, the offer is the name question itself, and each unknown voice SHALL be asked at most once per session. A voice whose flow ended without a profile (declined, question, cancelled, timeout, not enough speech) SHALL be remembered until the app closes, and a later recording close to it SHALL NOT be asked again. A different unknown voice SHALL still be asked.

#### Scenario: Second guest
- **WHEN** Marie declined, and later Paul, another unknown voice, asks a question in the same session
- **THEN** Paul is asked his name

#### Scenario: Same guest again
- **WHEN** Marie declined, and asks another question ten minutes later
- **THEN** the question is answered and she is not asked again

#### Scenario: After a restart
- **WHEN** Marie declined yesterday and asks a question after the app restarted
- **THEN** she is asked her name again

### Requirement: Voices already asked kept in memory only
For the voices already asked, only their voice prints SHALL be kept, in memory, and no audio. They SHALL NOT be written to disk, and SHALL be forgotten when the app closes.

#### Scenario: Nothing written
- **WHEN** Marie declined the name question and the app is closed
- **THEN** no file holds her voice print or her recordings
