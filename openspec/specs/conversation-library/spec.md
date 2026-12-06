# conversation-library Specification

## Purpose
Organises everything the user says to the assistant into saved conversations: a list on the left to find, reopen, continue or delete them, and the selected conversation's dialog on the right, kept between runs.

## Requirements

### Requirement: Two-pane window
The window SHALL have, left to right, a side bar (conversations, with a menu for Assistant, Réglages, Voix reconnues and Outils; a narrow rail when it is hidden), a centre pane with the talking head large and centred and, under it, the round Enregistrer / Écouter button, Arrêter and the status line, and a history pane with the selected conversation's entries, and a right activity bar whose Historique icon shows that pane. Réglages and Outils SHALL open in windows of their own. Clicking an active icon SHALL hide its pane. Both panes SHALL be resizable.

#### Scenario: Window layout
- **WHEN** the app starts for the first time
- **THEN** the side bar shows the conversation list, the talking head is in the centre with the round button under it, and the selected conversation's entries are in the history pane on the right

#### Scenario: Options folded away
- **WHEN** the user hides the side bar
- **THEN** the side bar is hidden and the conversation pane widens, and the side bar's view, open state and width are remembered at the next start

#### Scenario: Record card stays in view
- **WHEN** the user replays an exchange far down a long conversation
- **THEN** that exchange is scrolled into view in the history pane, and the face stays visible in the centre

#### Scenario: Settings in the side bar
- **WHEN** the user clicks Réglages in the side bar menu
- **THEN** the Réglages window opens with every option, the side bar keeps its view, and the conversation pane holds no options

#### Scenario: History hidden
- **WHEN** the user clicks the active Historique icon in the right activity bar
- **THEN** the history pane is hidden, the head stays centred in the wider centre pane, clicking the icon again brings the pane back, and the choice and the pane's width are remembered at the next start

#### Scenario: Round button under the head
- **WHEN** the side bar is open or hidden
- **THEN** the round Enregistrer / Écouter button is shown once, centred under the talking head, and the side bar and the activity bar hold no copy of it

### Requirement: Conversation list
The left pane SHALL list the saved conversations, the most recently used first. Each item SHALL show the conversation's title, the date and time it was last used, and its number of exchanges. The title SHALL be the first question (or transcript) of the conversation, cut at 60 characters with "…", or « Nouvelle conversation » while it is empty. The current conversation SHALL be highlighted.

#### Scenario: Title from the first question
- **WHEN** the first question of a conversation is « Combien de pattes a une araignée ? »
- **THEN** the conversation appears in the list as « Combien de pattes a une araignée ? », with its date and « 1 échange »

#### Scenario: Most recent first
- **WHEN** the user adds an exchange to an older conversation
- **THEN** that conversation moves to the top of the list

### Requirement: Every exchange belongs to a conversation
Every completed transcription and answer SHALL be added to the current conversation, whether or not the Conversation option is on. When the app starts, the current conversation SHALL be a new empty one, which appears in the list only once it holds an exchange.

#### Scenario: First question after start
- **WHEN** the app starts and the user asks a question
- **THEN** a new conversation appears at the top of the list holding that exchange

#### Scenario: Conversation option off
- **WHEN** the Conversation option is off and the user asks two questions
- **THEN** both exchanges are in the same conversation in the list, and each answer is made from its own question alone

### Requirement: New conversation from the list
A "Nouvelle conversation" button at the top of the left pane SHALL make a new empty conversation the current one. It SHALL NOT stop the voice or an answer in progress; an answer still in progress SHALL be added to the conversation it was asked in.

#### Scenario: Start a new conversation
- **WHEN** the current conversation has two exchanges and the user clicks "Nouvelle conversation"
- **THEN** the right pane is empty, the next question starts a new conversation in the list, and the earlier one stays listed with its two exchanges

### Requirement: Open and continue a conversation
Clicking a conversation in the list SHALL show its entries in the right pane and make it the current conversation: new questions SHALL be added to it, and with the Conversation option on, its saved turns SHALL be sent as context. A click SHALL be refused while a recording or an answer is in progress, as the mode selector is.

#### Scenario: Continue after a restart
- **WHEN** the user asked « Je m'appelle Félix. » yesterday with Conversation on, reopens that conversation today and asks « Comment je m'appelle ? »
- **THEN** the answer uses the earlier turn and the new exchange is added to that conversation

#### Scenario: Busy
- **WHEN** an answer is being generated and the user clicks another conversation
- **THEN** the selection does not change

### Requirement: Delete a conversation
Each conversation in the list SHALL offer "Supprimer", which asks for confirmation and then removes the conversation, its entries and its audio from disk. Deleting the current conversation SHALL make a new empty conversation the current one. Deleting SHALL be refused while that conversation has a recording, an answer or a replay in progress.

#### Scenario: Delete
- **WHEN** the user chooses "Supprimer" on a conversation and confirms
- **THEN** it disappears from the list and its files are removed from disk

#### Scenario: Cancel
- **WHEN** the user chooses "Supprimer" and cancels the confirmation
- **THEN** nothing is deleted

### Requirement: Delete every conversation
Under the list, "Tout supprimer" SHALL ask for confirmation and then remove every conversation, its entries and its audio from disk, and make a new empty conversation the current one. Long-term memories SHALL be kept. It SHALL be refused while a recording, an answer or a replay is in progress, and SHALL NOT be shown when the list is empty.

#### Scenario: Delete all
- **WHEN** the user chooses "Tout supprimer" and confirms
- **THEN** the list is empty, every conversation folder is removed from disk, and a new empty conversation is current

#### Scenario: Answer in progress
- **WHEN** an answer is being generated and the user chooses "Tout supprimer"
- **THEN** nothing is deleted and an error says to wait

### Requirement: Saved between runs
Each conversation SHALL be saved in the user's local application data as soon as an exchange is added or changed, and the list SHALL be restored at the next start. A conversation whose file cannot be read SHALL be left out of the list and logged, without stopping the app. A failure to save SHALL be shown as an error and logged, and the app SHALL keep working.

#### Scenario: Restart
- **WHEN** the user closes the app after two conversations and opens it again
- **THEN** both conversations are listed with their entries, stats and audio

#### Scenario: Unreadable conversation
- **WHEN** one saved conversation file contains invalid data
- **THEN** the other conversations are listed and the unreadable one is logged

#### Scenario: Disk full
- **WHEN** saving an exchange fails
- **THEN** the error is shown, the exchange stays on screen, and the app keeps answering

### Requirement: Audio kept with each exchange
Each saved exchange SHALL keep the user's recording as sent to the model (16 kHz mono) when there is one, and the answer's voice as synthesised when the answer was read aloud. When the voice was stopped or interrupted, the answer audio SHALL hold what had been synthesised up to then. An exchange from a text question has no question audio; an answer not read aloud has no answer audio.

#### Scenario: Spoken question read aloud
- **WHEN** the user asks a question by voice and the answer is read aloud to the end
- **THEN** the saved exchange holds the question recording and the full answer audio

#### Scenario: Text question
- **WHEN** an agent asks a question as text and reading aloud is off
- **THEN** the saved exchange holds no audio

### Requirement: Archive old conversations
With « Archiver les conversations après 24 h » on (the default, remembered between runs), the conversation list SHALL show a
conversation whose newest exchange is more than 24 hours old in a folded « Archives » group at the bottom of the list,
instead of under its date heading. The conversation in use and the « Tâches » conversation SHALL never be archived. An
archived conversation SHALL still open and delete like any other; an exchange added to it SHALL bring it back to the dated
groups. With the option off, every conversation SHALL be listed under its date.

#### Scenario: Conversation older than a day
- **WHEN** the option is on and a conversation's newest exchange is 30 hours old
- **THEN** it is listed in the « Archives » group, folded, at the bottom of the list

#### Scenario: Becoming old while the app runs
- **WHEN** the app runs while a conversation's newest exchange passes 24 hours
- **THEN** within a minute it moves to the « Archives » group

#### Scenario: Option off
- **WHEN** the user turns the option off
- **THEN** every conversation is listed under its date and the « Archives » group disappears
