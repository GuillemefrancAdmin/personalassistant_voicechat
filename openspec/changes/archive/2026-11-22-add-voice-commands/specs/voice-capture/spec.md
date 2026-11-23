## MODIFIED Requirements

### Requirement: Speech start interrupts the assistant
When speech is confirmed while the assistant is speaking (it would no longer be dropped), the app SHALL pause the voice at once. When the recording ends, a command SHALL act on the paused answer. Anything else SHALL stop it and drop the rest of the answer, as a new question replaces it. A burst that is never confirmed SHALL leave the answer playing, and a confirmed recording that is dropped SHALL resume it.

#### Scenario: Barge-in
- **WHEN** the assistant is reading an answer and the user starts asking a question
- **THEN** the voice goes quiet about 0.1 s after the speech is confirmed, and the answer is dropped when the question is sent

#### Scenario: Knock during an answer
- **WHEN** the assistant is reading an answer and a short loud sound (a knock, a breath) is detected as speech, then dropped as too short
- **THEN** the answer keeps playing

#### Scenario: Pause over the voice
- **WHEN** the assistant is reading an answer and the user says « pause »
- **THEN** the voice goes quiet as the word starts and stays paused, and « continue » resumes it from the same point
