# memory-sources Specification

## Purpose
Shows, for each answer, which long-term memories the LiteLLM proxy's Mem0 hook gave the model, and which sentences
rely on them, so the user can tell remembered facts from the model's own answer.

## Requirements

### Requirement: Memories reported by the proxy
When the proxy adds long-term memories to an answer request, its response SHALL carry the header `x-mem0-count` (the number of memories) and the header `x-mem0-memories`: base64 of a UTF-8 JSON list whose items have a `tag` (`M1`, `M2`… in the order given to the model) and a `memory` (the text). This SHALL hold for streamed and non-streamed answers. A response without memories SHALL carry neither header.

#### Scenario: Streamed answer with memories
- **WHEN** an opted-in key streams an answer from a model group that receives memories and three memories match
- **THEN** the response headers say `x-mem0-count: 3` and `x-mem0-memories` decodes to three tagged memories

#### Scenario: No memories
- **WHEN** no memory matches the question, or the model group is one the hook skips
- **THEN** the response has no `x-mem0-*` header

### Requirement: Citation tags on request
When a request carries the header `X-Mem0-Cite: 1`, the proxy SHALL give the memories to the model with their tags (`[M1] …`) and ask it to end each sentence that relies on a memory with that memory's tag, and to add no tag otherwise. Without that header, the memories SHALL be given as before, untagged. The tags SHALL be removed from the answer before new memories are extracted from it.

#### Scenario: Cited answer
- **WHEN** the app asks « Quand commence l'école de ma fille ? » with citations on, and a memory says the school year starts on September 3
- **THEN** the sentence giving the date ends with that memory's tag, for example `[M2]`

#### Scenario: Other clients
- **WHEN** another client of the proxy sends a request without `X-Mem0-Cite`
- **THEN** its answer has no tags, as before this change

### Requirement: Memories shown with the answer
When an answer request returns memories, the history entry of that answer SHALL show a « Mémoire » block listing each memory with its tag. A memory whose tag appears in the answer SHALL be marked « cité ». The answer text SHALL keep its tags on screen. An answer without memories SHALL show no such block. The memories SHALL be saved with the entry and shown again when its conversation is reopened.

#### Scenario: Answer from memory
- **WHEN** an answer used two memories and cites `[M1]`
- **THEN** its entry shows the answer with `[M1]`, then « Mémoire » with M1 marked « cité » and M2 without the mark

#### Scenario: Reopened conversation
- **WHEN** the user reopens a conversation whose answer used memories
- **THEN** the entry shows the same « Mémoire » block

### Requirement: Tags never spoken nor sent back
Memory tags SHALL NOT be read aloud. They SHALL be removed from the answer's text in the conversation turns sent back to the model as context.

#### Scenario: Spoken answer
- **WHEN** an answer containing `[M1]` is read aloud
- **THEN** the voice does not say the tag

#### Scenario: Next question in a conversation
- **WHEN** the next question of a conversation is sent with the previous turn as context
- **THEN** that turn's answer has no memory tag

### Requirement: Citation option
Réglages SHALL offer « Citer la mémoire » (default on), remembered between runs. When it is on, the app's answer requests SHALL ask the proxy for citation tags. When it is off, they SHALL NOT, and the memories SHALL still be listed under the answer, none marked « cité ».

#### Scenario: Turned off
- **WHEN** the user turns « Citer la mémoire » off and asks a question that matches memories
- **THEN** the answer has no tags and the « Mémoire » block still lists the memories, and the option is still off after a restart

### Requirement: Memories found from the question
When an answer request names the user's question in the header `X-Mem0-Query` (base64 of UTF-8), the proxy SHALL search the long-term memories with it and store it as the user's turn, instead of the last user message; a missing or undecodable header SHALL leave the last user message in use. The app SHALL name its question on every answer stream made from the question's text, including the relay continuation.

#### Scenario: Relay continuation
- **WHEN** the app's relay continuation is sent for « Quel temps fera-t-il à Jonquière ce week-end ? »
- **THEN** the memories are searched with that question, not with the instruction to continue, and no memory about continuing an answer is stored

#### Scenario: Other clients
- **WHEN** a client sends no `X-Mem0-Query`
- **THEN** memories are searched and stored from the last user message, as before

### Requirement: Only relevant memories
The proxy SHALL give the model only memories scoring at least `MEM0_THRESHOLD` (default 0.66) and no more than 0.08 below the best-scoring one, at most `MEM0_TOP_K`. When none qualifies, no memory SHALL be given and no memory header returned.

#### Scenario: Unrelated memories dropped
- **WHEN** the question is « Combien de pattes a une araignée ? » and the closest memories are about Ottawa's history, scoring about 0.62
- **THEN** no Ottawa memory is given to the model

### Requirement: Memories given as dated past notes
Each memory SHALL be given to the model with the date it was stored, under a header saying they are notes from past conversations, to use only when directly relevant, never as current information (weather, times, prices, availability), and never against the question or search results.

#### Scenario: Old temperature
- **WHEN** a memory from 20 November says the temperature in Jonquière was 10.7 °C and the user asks the current temperature on 22 November
- **THEN** the answer does not give 10.7 °C as the current temperature

### Requirement: Memories about the user, from the user
New memories SHALL be extracted from the user's message only, not from the assistant's answer.

#### Scenario: Assistant's answer not stored
- **WHEN** the assistant answers a question with a long explanation about Ottawa's history
- **THEN** no memory is stored from that explanation

### Requirement: Replies understood with what the assistant said
With each answer stream made from the user's question, the app SHALL send the assistant's last sentence before it (its last answer's final sentence, or a relance) in the header `X-Mem0-Context` (base64 of UTF-8, at most 300 characters). The proxy SHALL give it to the fact extraction as context only, to understand the user's reply, and SHALL NOT store anything the assistant said as a fact.

#### Scenario: Short reply to a question
- **WHEN** the assistant asked « Tu as des enfants ? » and the user answers « Oui, deux filles. »
- **THEN** a memory says the user has two daughters

#### Scenario: Assistant's words not stored
- **WHEN** the assistant asked « Tu aimes le jardinage ? » and the user answers « Pas vraiment. »
- **THEN** no memory says the user likes gardening

### Requirement: Facts that stand alone
The extraction rules SHALL ask for facts that name their subject and make sense without the conversation (« The user's daughter is called Léa », not « She is called Léa »).

#### Scenario: Name given in a reply
- **WHEN** the assistant asked « Comment s'appelle ta fille ? » and the user answers « Léa. »
- **THEN** the stored memory says the user's daughter is called Léa

### Requirement: Profile for questions about the user
The app SHALL recognise a question about the user themselves or about what the assistant remembers, and send the header `X-Mem0-Profile: 1` with it. The proxy SHALL then add the user's stored facts, newest first, at most `MEM0_PROFILE_MAX` (default 30) and 2,500 characters, after the identity facts and before the question's own memories, without repeating one. Notes that only log a question SHALL be left out.

#### Scenario: Hobby asked in other words
- **WHEN** the user told the assistant « J'aime les projets de mécanique, surtout la CNC. » and later asks « Quel genre de projet est-ce que j'aime ? »
- **THEN** the memories given with that question include the note about mechanical and CNC projects

#### Scenario: Recognised questions
- **WHEN** the user asks « Qu'est-ce que tu sais de moi ? », « Comment s'appelle ma fille ? » or « Tu te souviens de mon projet ? »
- **THEN** each is sent with `X-Mem0-Profile: 1`

#### Scenario: Ordinary question
- **WHEN** the user asks « Pourquoi le ciel est bleu ? »
- **THEN** no profile is requested

### Requirement: Answering about the user from memory
For a question about the user, the answer prompts SHALL ask the model to answer from the memories given, and, when none holds the answer, to say it does not know it yet and invite the user to tell it, never to invent it.

#### Scenario: Unknown fact
- **WHEN** no memory gives the user's birthday and the user asks « C'est quand mon anniversaire ? »
- **THEN** the assistant says it does not know it yet and asks the user to tell it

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
speaker recognised in the question, else of the person who asked the pending search or notebook question, else `guest`
when the voice was analysed and matched nobody, else the active profile's id. With recognition on and a voice enrolled, the
guest profile SHALL be named `guest`; otherwise it SHALL name nobody. The answer's stats SHALL report it as `memorySpeaker`.

#### Scenario: Text question
- **WHEN** the active profile is Maxime and a question is typed
- **THEN** the request names Maxime as the speaker

#### Scenario: Reply to a proposed search
- **WHEN** Maxime asked a question, a search was proposed, and a « oui » too short to identify answers it
- **THEN** the request names Maxime as the speaker

#### Scenario: Unrecognised voice
- **WHEN** Maxime is the active profile and a voice that matches nobody asks a question
- **THEN** the request names `guest`, and every unrecognised person's memories share that one store

#### Scenario: Guest profile
- **WHEN** speaker recognition is on, a voice is enrolled, the active profile is « Invité » and a question is typed
- **THEN** the request names `guest`

#### Scenario: Recognition off
- **WHEN** speaker recognition is off and the active profile is « Invité »
- **THEN** no speaker is named and the account's memory is used, as before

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

### Requirement: Memory maintenance requests
The proxy SHALL answer three maintenance requests itself, without calling a model and without storing anything from them,
for an opted-in key, in the store chosen like any memory request (the key's account, narrowed by `X-Mem0-Speaker`):
list that store's notes with their id, text and date; add a fact exactly as given, with no extraction; delete a note by
id. A delete or a list SHALL never touch a note of another store, and an id from another store SHALL be refused.

#### Scenario: Add as given
- **WHEN** the app asks to add « Maxime's dog is called Pistache » for Maxime
- **THEN** that exact note is in Maxime's store and in no other

#### Scenario: Other store refused
- **WHEN** the app asks to delete, for Maxime, the id of a note in François's store
- **THEN** the proxy refuses it and the note stays

#### Scenario: Nothing extracted
- **WHEN** the app sends a maintenance request
- **THEN** no fact is extracted from it and no model is called
