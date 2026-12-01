# speaker-recognition Specification

## Purpose
Lets the assistant recognise who is speaking in Répondre mode, from voice profiles the household records once, and call that person by their first name. It personalises answers only: it never decides who may use the assistant.

## Requirements

### Requirement: Voice profile enrolment
The settings SHALL have a "Voix reconnues" section where the user creates a voice profile by giving a first name and recording three short sentences that the app shows, each at least 2 seconds of speech. The profile SHALL be saved only after all three recordings are valid. A recording that is too short SHALL be refused with a message, and the user can record it again.

#### Scenario: Profile created
- **WHEN** the user enters « François » and records the three sentences, each about 3 seconds long
- **THEN** a profile named « François » appears in the "Voix reconnues" list

#### Scenario: Recording too short
- **WHEN** one of the enrolment recordings holds less than 2 seconds of speech
- **THEN** the app says the recording is too short, asks for it again, and saves nothing until it is valid

#### Scenario: Enrolment cancelled
- **WHEN** the user cancels after recording one or two of the sentences
- **THEN** no profile is created and the recordings are discarded

### Requirement: Several profiles
The app SHALL keep any number of profiles. A first name SHALL be 1 to 40 characters after trimming, and two profiles SHALL NOT have the same first name (case and accents ignored).

#### Scenario: Household
- **WHEN** « François » and « Marie » each enrol their voice
- **THEN** both profiles are listed and each can be recognised

#### Scenario: Duplicate name
- **WHEN** the user tries to enrol a second profile named « francois »
- **THEN** the app refuses it and says that the name is already used

### Requirement: Profile management
The user SHALL be able to rename a profile and to delete it. Deleting SHALL ask for confirmation and SHALL remove the profile's voice print from storage, together with that person's remembered settings. If the deleted profile was the active profile, the guest SHALL become active.

#### Scenario: Rename
- **WHEN** the user renames « François » to « Frank »
- **THEN** the next recognised answer for that voice uses « Frank », without recording the voice again

#### Scenario: Delete
- **WHEN** the user deletes « Marie » and confirms
- **THEN** her profile is gone from the list and from the profile file, and her voice is no longer recognised

#### Scenario: Delete the active profile
- **WHEN** Marie is the active profile and the user deletes her voice and confirms
- **THEN** her remembered settings are removed and the guest becomes the active profile

### Requirement: Local storage of voice prints
Voice profiles SHALL be stored in one local file that holds, for each profile, its first name and voice print, and no audio. Recordings, voice prints and scores SHALL NOT be sent to LiteLLM, Voice Studio, the web search or any other service. Only the recognised first name SHALL reach the models. Both apps SHALL read and write the same file format.

#### Scenario: No audio kept
- **WHEN** a profile has been enrolled
- **THEN** the profile file contains its first name and voice print, and none of the enrolment recordings

#### Scenario: Profiles shared between the apps
- **WHEN** the profile file written by the desktop app is copied to the path the web app's server reads
- **THEN** the web app recognises the same voices

### Requirement: Recognition option
In Répondre mode the app SHALL show a "Reconnaître les voix" option, on by default and remembered between runs. When it is off, or when there is no profile, answers SHALL be produced exactly as without this capability. Transcrire mode SHALL NOT run any recognition.

#### Scenario: No profile
- **WHEN** the option is on but no profile exists
- **THEN** the answer is produced as without this capability and no recognition runs

#### Scenario: Option off
- **WHEN** profiles exist and the user turns the option off
- **THEN** no recognition runs and no name reaches the models

### Requirement: Speaker identification
With the option on and at least one profile, each Répondre recording SHALL be compared with every profile. The speaker SHALL be the profile with the highest similarity, if that similarity reaches the configured threshold. Otherwise the speaker is unknown.

#### Scenario: Known voice
- **WHEN** François, who has a profile, asks a question
- **THEN** the speaker is « François »

#### Scenario: Unknown voice
- **WHEN** a visitor without a profile asks a question
- **THEN** the speaker is unknown and the question is answered as without this capability

### Requirement: Short recordings and failures
A recording with less speech than the configured minimum (default 1 second) SHALL NOT be identified, and the speaker is unknown. If the recognition model is missing, fails to load or fails on a recording, the answer SHALL go on without a name, and the error SHALL be shown in that answer's stats, not as a failure of the answer.

#### Scenario: Short confirmation
- **WHEN** the user answers « Oui » to a web search confirmation
- **THEN** no identification runs on that recording and the search goes on normally

#### Scenario: Model missing
- **WHEN** the speaker model file configured does not exist
- **THEN** answers are produced without a name and their stats show that the recognition is unavailable

### Requirement: No added delay
Identification SHALL run alongside the transcription of the question, and the answer SHALL NOT wait for it longer than the transcription takes plus 50 ms. If identification is not finished by then, the answer SHALL go on with an unknown speaker.

#### Scenario: Identification slower than transcription
- **WHEN** the transcription finishes and identification is still running 50 ms later
- **THEN** the answer starts with an unknown speaker and the stats show that recognition timed out

### Requirement: Name in the answer prompts
When the speaker is known, the system instructions of every request that produces the answer SHALL tell the model the speaker's first name: Gemma's direct answer, the answer from the audio, the relay opener, the relay continuation and the answer after a confirmed web search. The search decision and the reply classification SHALL NOT receive it.

#### Scenario: Who am I
- **WHEN** François asks « Comment je m'appelle ? »
- **THEN** the answer says that his name is François

#### Scenario: Relay
- **WHEN** relay is on and the speaker is « Marie »
- **THEN** both the opener request and the continuation request carry the name « Marie » in their system instructions

### Requirement: When the name is said
The prompt SHALL ask the model to address the speaker by name only when the speaker is greeted: on the first answer of the session or of the conversation, and when the known speaker differs from the speaker of the previous answer. On other answers it SHALL give the name as context only and ask the model not to use it unless the question calls for it. In relay mode, only the opener SHALL be asked to greet.

#### Scenario: First question
- **WHEN** François asks his first question after the app starts
- **THEN** the prompt asks the model to address him by name, and the answer uses « François »

#### Scenario: Follow-up from the same speaker
- **WHEN** François asks a second question right after the first
- **THEN** the prompt gives his name as context only and asks the model not to use it unless the question calls for it

#### Scenario: Speaker changes
- **WHEN** Marie asks a question right after François's answer
- **THEN** the prompt asks the model to address Marie by name

### Requirement: Name in the history
An answer whose speaker is known SHALL show the first name next to its question in the history. Its stats SHALL show the recognised name or « inconnu », the best similarity score and the recognition time. Copy SHALL still copy only the question and the answer.

#### Scenario: Card shows the speaker
- **WHEN** Marie's question has been answered
- **THEN** the history card shows « Marie » next to the question and the stats show her score and the recognition time

### Requirement: Identification chooses the active profile
A recognised speaker SHALL become the active profile, as described by the user-profiles capability. How the name is said, and when the greeting happens, SHALL NOT change.

#### Scenario: Recognised and greeted
- **WHEN** François asks his first question after the app starts
- **THEN** François becomes the active profile, and the answer greets him by name as before

### Requirement: Print refined from later questions
A profile created from the conversation SHALL have its voice print improved from that person's later recognised questions. Only a recording recognised with a similarity at least 0.2 above the threshold, holding at least 2 seconds of speech, SHALL be used, until the print counts 10 recordings. Profiles created by reading the three sentences SHALL NOT change. No audio SHALL be kept, only the updated print.

#### Scenario: Print improves
- **WHEN** Marie's profile was made from the conversation with 2 recordings, and she is recognised on a 4-second question with a similarity well above the threshold
- **THEN** her print is updated with that recording and now counts 3 recordings

#### Scenario: Close call not used
- **WHEN** Marie is recognised with a similarity just above the threshold
- **THEN** her print does not change

#### Scenario: Sentence profile kept
- **WHEN** François, whose profile was made from the three sentences, is recognised
- **THEN** his print does not change
