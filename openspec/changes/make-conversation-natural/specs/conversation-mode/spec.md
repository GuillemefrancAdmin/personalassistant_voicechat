# conversation-mode delta

## MODIFIED Requirements

### Requirement: Conversation turns
While the option is on, each answer that completes SHALL add one turn to the conversation: the question as transcribed and the answer as shown, without sound tags. An answer replaced by a newer question SHALL add an interrupted turn (see Interrupted turns). An answer stopped with Arrêter, an answer made from the audio because the question could not be transcribed, and anything done in Transcrire mode SHALL NOT add a turn.

#### Scenario: Follow-up question
- **WHEN** the user asks « Combien de pattes a une araignée ? », gets « Huit. », then asks « Et une fourmi ? »
- **THEN** the second answer is generated with the first question and answer before it, and is about the legs of an ant

#### Scenario: Stopped answer not remembered
- **WHEN** the user presses Arrêter while an answer is being generated
- **THEN** that question and its partial answer are not part of the conversation

## ADDED Requirements

### Requirement: Interrupted turns
When a newer question replaces an answer that had started playing, the conversation SHALL keep the old question and only the answer text whose audio had started playing, ending with « … (interrompu) ». An answer heard to its end is not cut off and stays whole. An answer replaced before any of it was heard SHALL add no turn of its own (a turn recorded when the answer completed stays as it was). The interrupted turn SHALL be saved like any other; the history entry keeps the whole answer.

#### Scenario: Cut off mid-answer
- **WHEN** the assistant has said « Le mont Logan fait 5 959 mètres. Il se trouve au Yukon. » of a longer answer and the user says « Non, attends, je parlais du Québec »
- **THEN** the next answer is generated with that question and « Le mont Logan fait 5 959 mètres. Il se trouve au Yukon. … (interrompu) » before it, and answers about Québec

#### Scenario: Replaced before a word was heard
- **WHEN** the user asks a new question before the first chunk of the previous answer played
- **THEN** the previous question adds no turn

#### Scenario: Echo is not an interruption
- **WHEN** a barge-in recording is rejected as echo
- **THEN** the answer goes on, and it is added as a normal turn when it completes
