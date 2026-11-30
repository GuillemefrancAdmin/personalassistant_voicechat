# Spec Delta

## ADDED Requirements

### Requirement: Continuation does not restate the opening
Each sentence of the continuation SHALL be checked against the opening before it is shown or spoken: a sentence of at least three words SHALL be removed when at least 75 % of its words are words of the opening (inline tags such as « [sigh] » not counted), wherever it comes in the continuation. Shorter sentences and sentences with new content SHALL be kept.

#### Scenario: Name said twice
- **WHEN** after the opening « Je m'appelle Georges, pour que tu saches. » the continuation streams « Je m'appelle Georges. »
- **THEN** the answer reads « Je m'appelle Georges, pour que tu saches. »

#### Scenario: Restatement after new content
- **WHEN** after the opening « Je suis là pour t'aider avec toutes tes questions. » the continuation streams « Je crois qu'il y a un petit malentendu. Je suis là pour répondre à tes questions. »
- **THEN** the answer ends with « Je crois qu'il y a un petit malentendu. »

#### Scenario: New content kept
- **WHEN** after the opening « Les chats ronronnent pour plusieurs raisons. » the continuation streams « Les chats ronronnent surtout quand ils sont contents. »
- **THEN** that sentence is kept
