# Spec Delta

## ADDED Requirements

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
