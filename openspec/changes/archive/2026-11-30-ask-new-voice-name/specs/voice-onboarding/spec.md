# Spec Delta

## MODIFIED Requirements

### Requirement: Onboarding starts after a new profile
When a voice profile has just been created, by spoken enrolment with the three sentences or in the window, the assistant SHALL start the onboarding for that person, who SHALL be the active profile. It SHALL announce it in one sentence that says it can be skipped, then start the first unfinished step. A profile created from the conversation in « Demander le prénom » mode SHALL NOT start the onboarding right away. Its onboarding SHALL count as paused, and SHALL be offered as an unfinished onboarding is, from the next session in which that person is recognised.

#### Scenario: After a spoken enrolment
- **WHEN** Marie finishes reading the three enrolment sentences
- **THEN** the assistant says « C'est noté, Marie. », then that it would like to get to know her and that she can say « passer » or « plus tard » at any time, then asks the first question about her

#### Scenario: After an enrolment in the window
- **WHEN** Paul is added in Voix reconnues and his three recordings are saved
- **THEN** Paul becomes the active profile and the onboarding starts by voice

#### Scenario: After a profile made from the conversation
- **WHEN** Marie's profile has just been saved after she gave her name
- **THEN** the onboarding does not start in this session, and the next time she is recognised after the app restarts, after the welcome, the assistant asks whether to get to know each other
