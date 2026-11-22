# Spec Delta

## Purpose

Lets the user hold a spoken conversation with the assistant in Répondre mode: when the Conversation option is on, each answer takes the previous questions and answers into account, as in ChatGPT, Gemini or Claude, so follow-up questions work.

## ADDED Requirements

### Requirement: Conversation option
In Répondre mode the app SHALL show a "Conversation" option, off by default and remembered between runs. When it is off, every answer SHALL be produced exactly as without this capability, from the new question alone. The option SHALL NOT be shown or used in Transcrire mode.

#### Scenario: Option off by default
- **WHEN** the app is used for the first time in Répondre mode
- **THEN** "Conversation" is unchecked and each question is answered on its own

#### Scenario: Option remembered
- **WHEN** the user checks "Conversation" and restarts the app
- **THEN** the option is still checked and the conversation starts empty

### Requirement: Conversation turns
While the option is on, each answer that completes SHALL add one turn to the conversation: the question as transcribed and the answer as shown, without sound tags. An answer stopped with Arrêter or replaced by a newer question, an answer made from the audio because the question could not be transcribed, and anything done in Transcrire mode SHALL NOT add a turn.

#### Scenario: Follow-up question
- **WHEN** the user asks « Combien de pattes a une araignée ? », gets « Huit. », then asks « Et une fourmi ? »
- **THEN** the second answer is generated with the first question and answer before it, and is about the legs of an ant

#### Scenario: Stopped answer not remembered
- **WHEN** the user presses Arrêter while an answer is being generated
- **THEN** that question and its partial answer are not part of the conversation

### Requirement: Context in every answer request
While the option is on, every request that produces the answer SHALL carry the conversation's turns, oldest first, as alternating user and assistant messages placed after the system instructions and before the new question: Gemma's direct answer, the answer made from the audio when the question could not be transcribed, the relay opener, the relay continuation, and the answer after a confirmed web search.

#### Scenario: Relay with context
- **WHEN** relay is on and the conversation has two turns
- **THEN** both Gemma's opener request and the relay model's continuation request contain those two turns before the new question

### Requirement: Context in the web search decision
While the option is on and web search is offered, Gemma's search decision SHALL also receive the conversation's turns, so a follow-up that depends on an earlier question is searched with the right subject.

#### Scenario: Follow-up needing a search
- **WHEN** the previous turn was about today's weather in Montréal and the user asks « Et demain ? »
- **THEN** Gemma proposes a search about tomorrow's weather in Montréal

### Requirement: Search confirmation turns
While the option is on, a confirmation question SHALL add a turn (the question and the opener asking whether to search), and the reply SHALL add its own turn: « oui » with the accepted text and the answer from the results, « non » with the declined text. The answer after a confirmed search SHALL be generated with the conversation's turns.

#### Scenario: Confirmed search in a conversation
- **WHEN** the user asks for the weather, Gemma asks « Voulez-vous que je cherche ? » and the user answers « Oui »
- **THEN** the conversation holds both turns, and the next question can refer to the weather answer

### Requirement: Bounded history
The app SHALL send only the most recent whole turns whose total length fits in `CONVERSATION_MAX_CHARS` characters (default 8000), dropping the oldest turns first. `CONVERSATION_MAX_CHARS` SHALL be an integer of 0 or more, reported at startup otherwise; 0 SHALL send no turns. The turns kept in memory SHALL NOT be limited by this setting.

#### Scenario: Long conversation
- **WHEN** the conversation's turns add up to 20,000 characters and `CONVERSATION_MAX_CHARS` is 8000
- **THEN** the request carries only the latest turns that fit in 8000 characters, in order

#### Scenario: Bad value
- **WHEN** `.env` sets `CONVERSATION_MAX_CHARS=beaucoup`
- **THEN** the app shows an error naming `CONVERSATION_MAX_CHARS` at startup

### Requirement: New conversation
While the option is on, a "Nouvelle conversation" button SHALL clear the conversation, so the next question starts without context. It SHALL NOT stop the voice or the answer being generated; an answer still in progress SHALL NOT be added to the new conversation. Turning the option off SHALL also clear the conversation.

#### Scenario: Start over
- **WHEN** the conversation has three turns and the user presses "Nouvelle conversation"
- **THEN** the next question is answered without any of those turns

### Requirement: Session only
The conversation SHALL be kept in memory only. Closing the desktop app, or closing or reloading the web page, SHALL end it.

#### Scenario: Restart
- **WHEN** the user closes the app in the middle of a conversation and opens it again
- **THEN** the conversation is empty

### Requirement: Conversation turns in the history list
Each history entry added while the option is on SHALL show its turn number in the conversation (for example "Échange #7 · tour 3"). Starting a new conversation, or turning the option off after at least one turn, SHALL add a "Nouvelle conversation" separator to the history list.

#### Scenario: Separator
- **WHEN** the user has had two turns and presses "Nouvelle conversation"
- **THEN** the history list shows a "Nouvelle conversation" separator above the two earlier entries
