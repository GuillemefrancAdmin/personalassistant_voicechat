# Spec Delta

## MODIFIED Requirements

### Requirement: When the offer is made
The offer SHALL be made after the answer to an unknown speaker's question has been spoken, and only when all of these hold:
- the voice was compared with the profiles and not recognised;
- the question was heard: its transcript has words;
- speaker recognition is on and its model is available;
- the « Proposer un profil aux nouvelles voix » option is on;
- in « Proposer un profil (trois phrases) » mode, no offer was made yet in this session; in « Demander le prénom » mode, this voice was not asked yet in this session (see « One ask per new voice »);
- no enrolment or onboarding is in progress.

The first question SHALL always be answered first. In « Demander le prénom » mode, the offer is the name question itself.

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

### Requirement: Offer banner in the window
While the offer is open, the window SHALL show a banner with « Créer un profil », « Plus tard » and « Ne plus demander ». The buttons SHALL act like the matching spoken replies. In « Demander le prénom » mode the banner SHALL show « Dis-moi ton prénom. » with « Plus tard » and « Ne plus demander ». During the spoken enrolment, the window SHALL show the step, the first name and, while one is read, the sentence to read, and an « Annuler » button.

#### Scenario: Click instead of speaking
- **WHEN** the offer is open and the user clicks « Créer un profil »
- **THEN** the spoken enrolment starts as if they had said « oui »

#### Scenario: Name question put off by click
- **WHEN** the assistant has asked a new voice for its name and the user clicks « Plus tard »
- **THEN** the flow closes as if the person had said « non », and that voice is not asked again in this session

## ADDED Requirements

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
In « Demander le prénom » mode each unknown voice SHALL be asked at most once per session. A voice whose flow ended without a profile (declined, question, cancelled, timeout, not enough speech) SHALL be remembered until the app closes, and a later recording close to it SHALL NOT be asked again. A different unknown voice SHALL still be asked. Only the voice print, and no audio, SHALL be kept in memory, and it SHALL NOT be written to disk.

#### Scenario: Second guest
- **WHEN** Marie declined, and later Paul, another unknown voice, asks a question in the same session
- **THEN** Paul is asked his name

#### Scenario: Same guest again
- **WHEN** Marie declined, and asks another question ten minutes later
- **THEN** the question is answered and she is not asked again

#### Scenario: After a restart
- **WHEN** Marie declined yesterday and asks a question after the app restarted
- **THEN** she is asked her name again
