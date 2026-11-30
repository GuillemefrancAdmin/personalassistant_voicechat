# Spec Delta

## MODIFIED Requirements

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
