## ADDED Requirements

### Requirement: Memories belong to the person speaking
The proxy SHALL store and search a recognised person's memories in their own store inside the key's account, named by the
header `X-Mem0-Speaker`; the account owner (`MEM0_OWNER_SPEAKERS`) and a request without a speaker SHALL use the account's
own memory. A speaker id SHALL never reach another account's memory.

#### Scenario: Another person's fact stays theirs
- **WHEN** Maxime says « Je vis en appartement » and François later asks « Où est-ce que j'habite ? »
- **THEN** the memories given to François do not present the apartment as his

#### Scenario: Recognised speaker's own facts
- **WHEN** Maxime told the assistant she studies at Université Laval and later asks « Où est-ce que j'étudie ? »
- **THEN** the memories given with her question include that note

#### Scenario: Account owner unchanged
- **WHEN** François (the account owner) speaks, or nobody is recognised
- **THEN** memories are stored and searched in the account's memory, as the user's other tools see it

### Requirement: Speaker named with each request
With each answer stream, relance and onboarding answer, the app SHALL send in `X-Mem0-Speaker` the voice profile id of the
speaker recognised in the question, else of the person who asked the pending search or notebook question, else of the
active profile, and nothing for the guest. The answer's stats SHALL report it as `memorySpeaker`.

#### Scenario: Text question
- **WHEN** the active profile is Maxime and a question is typed
- **THEN** the request names Maxime as the speaker

#### Scenario: Reply to a proposed search
- **WHEN** Maxime asked a question, a search was proposed, and a « oui » too short to identify answers it
- **THEN** the request names Maxime as the speaker

### Requirement: The owner's notes as background
For a speaker other than the account owner, the proxy SHALL give the speaker's own notes first, then the account owner's
notes that match the question, under a heading saying they are about another person, the account owner.

#### Scenario: Question about the owner
- **WHEN** Maxime asks « Quel âge a mon père ? » and the account holds « François is 53 years old »
- **THEN** that note is given after Maxime's own, marked as about another person

### Requirement: Health facts always given
The proxy SHALL give the speaker's stored health and diet facts (allergies, intolerances, medical conditions, medication,
diets) with every request, after the identity facts, at most 5, whatever the question.

#### Scenario: Indirect food question
- **WHEN** the speaker said « Je suis allergique aux arachides » and later asks « Je peux manger un sandwich au beurre d'arachide ? »
- **THEN** the memories given include the peanut allergy
