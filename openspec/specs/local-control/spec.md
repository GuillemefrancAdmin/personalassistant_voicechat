# local-control Specification

## Purpose
Lets an AI agent on the same PC drive the desktop app in real time through an opt-in, local, token-protected control point: read its state, change its options, ask questions as text or audio, stop it, and follow answers as they happen.

## Requirements

### Requirement: Opt-in control point
The app SHALL start the control point only when `CONTROL_MCP_ENABLED` is on (default off). With it off, the app SHALL open no port and SHALL behave as without this capability.

#### Scenario: Off by default
- **WHEN** `.env` does not set `CONTROL_MCP_ENABLED`
- **THEN** no port is opened and the app works as before

#### Scenario: Enabled
- **WHEN** `.env` sets `CONTROL_MCP_ENABLED=1` and a token
- **THEN** the control point answers Model Context Protocol requests on `http://127.0.0.1:<CONTROL_MCP_PORT>/mcp` while the app runs

### Requirement: Local only
The control point SHALL listen on the loopback address only, on `CONTROL_MCP_PORT` (default 8765, a whole number from 1 to 65535). It SHALL NOT be reachable from another machine.

#### Scenario: Another device
- **WHEN** a device on the LAN or tailnet connects to the PC's address on the control port
- **THEN** the connection is refused

#### Scenario: Port in use
- **WHEN** the control port is already taken by another process
- **THEN** the app keeps working, shows that the control point could not start, and logs the reason

### Requirement: Token
Every request SHALL carry `CONTROL_MCP_TOKEN` as a bearer token; a request without it or with another value SHALL be rejected with HTTP 401 and do nothing. Enabled with an empty token, the app SHALL show a startup error naming `CONTROL_MCP_TOKEN` and SHALL NOT start the control point.

#### Scenario: Wrong token
- **WHEN** a request carries a different token
- **THEN** it is rejected with 401 and the app state does not change

#### Scenario: Missing token setting
- **WHEN** `CONTROL_MCP_ENABLED=1` and `CONTROL_MCP_TOKEN` is empty
- **THEN** the app shows an error naming `CONTROL_MCP_TOKEN` and the control point is not started

### Requirement: No secrets
Nothing the control point returns SHALL contain an API key or token from the settings.

#### Scenario: State read
- **WHEN** an agent reads the state or the configuration shown in the settings panel
- **THEN** `LITELLM_API_KEY`, `VOICE_STUDIO_API_KEY` and `CONTROL_MCP_TOKEN` do not appear

### Requirement: Read the state
An agent SHALL be able to read the app's current state: mode, every option it can change, the selected voice and the voices offered, the hands-free state (off, listening, speech detected), whether an answer is being generated or spoken, whether a search confirmation is pending and for which query, the number of conversation turns, and the last error shown.

#### Scenario: While speaking
- **WHEN** the assistant is reading an answer aloud and an agent reads the state
- **THEN** the state says an answer is being spoken

### Requirement: Change the options
An agent SHALL be able to change the options a user can change in the window: mode, reading aloud, relay, web search, conversation, speaker recognition, expressions, Découpage, voice, live preview, hands-free, the animated face, and start or stop hands-free listening. A change SHALL take effect and be remembered exactly as the same click in the window, and the window SHALL show it. An unknown option or value SHALL be rejected with a message naming it, changing nothing.

#### Scenario: Turn relay off
- **WHEN** an agent turns relay off
- **THEN** the checkbox in the window is unchecked, the next answer is made without relay, and relay is still off after a restart

#### Scenario: Unknown voice
- **WHEN** an agent selects a voice that is not offered
- **THEN** the request is rejected with a message naming the voice, and the selected voice does not change

#### Scenario: Busy
- **WHEN** an agent changes the mode while an answer is being generated
- **THEN** the change is rejected, as the mode selector is locked in the window

#### Scenario: Turn the face off
- **WHEN** an agent turns the animated face off
- **THEN** the window shows the waveform instead of the face, the state reports the face as off, and it is still off after a restart

### Requirement: Ask a question as text
An agent SHALL be able to ask a question as text in Répondre mode. The question SHALL be answered as a transcribed spoken question would be: same relay, web search decision and confirmation, conversation turns, reading aloud and history entry, without transcription and without speaker recognition. A question asked while another is in progress SHALL replace it, as a new recording does.

#### Scenario: Plain question
- **WHEN** an agent asks « Combien de pattes a une araignée ? » with reading aloud on
- **THEN** the answer streams on the card, is read aloud, and is added to the history

#### Scenario: Search confirmation by text
- **WHEN** a question proposed a web search and an agent then asks « oui »
- **THEN** the search runs and the original question is answered from the results, as after a spoken « oui »

#### Scenario: Transcrire mode
- **WHEN** an agent asks a text question while the app is in Transcrire mode
- **THEN** the request is rejected with a message saying text questions need Répondre mode

### Requirement: Wait for the answer
A text or audio question SHALL return right away with an identifier, or, when the agent asks to wait, once the answer has completed (or failed, or been replaced or stopped), with the question, the answer as shown, the search lines and the stats.

#### Scenario: Wait
- **WHEN** an agent asks a question and asks to wait
- **THEN** the call returns after the answer completes, with the answer text and its stats

### Requirement: Send audio as a recording
An agent SHALL be able to send a WAV recording (mono or stereo PCM, 16 kHz or more) that SHALL be processed as a push-to-record recording in the current mode, so it is transcribed (Transcrire) or answered (Répondre) exactly as if recorded with the microphone. An unreadable file SHALL be rejected with a message, changing nothing.

#### Scenario: Recording in Répondre mode
- **WHEN** an agent sends a WAV of « Quelle est la capitale du Canada ? » as a recording
- **THEN** the question is transcribed, answered and added to the history like a recording

### Requirement: Send audio as the microphone
While hands-free listening is on, an agent SHALL be able to send a WAV to be played into the voice detection in real time in place of the microphone, for its duration. Speech start, the pause, a dropped burst and barge-in while the assistant speaks SHALL behave exactly as with the same sound from the microphone. The real microphone SHALL be ignored for that duration.

#### Scenario: Barge-in test
- **WHEN** the assistant is reading an answer and an agent sends a 2 s spoken question as the microphone
- **THEN** the voice stops once the speech is confirmed, and the question is sent after the pause

#### Scenario: Knock test
- **WHEN** the assistant is reading an answer and an agent sends a 0.2 s knock as the microphone
- **THEN** the answer keeps playing and the burst is dropped

#### Scenario: Not listening
- **WHEN** an agent sends audio as the microphone while hands-free listening is off
- **THEN** the request is rejected with a message saying listening must be on

### Requirement: Stop
An agent SHALL be able to stop everything, with the same effect as Arrêter or Escape.

#### Scenario: Stop during an answer
- **WHEN** an answer is being read and an agent asks to stop
- **THEN** the voice goes quiet, the answer being generated is dropped, and hands-free listening stops

### Requirement: Read the history
An agent SHALL be able to read the entries of the current conversation, newest first: their number, the question (or transcript), the answer as shown, the search lines, the turn number, the speaker's name, the stats, and whether question and answer audio were saved. The result SHALL also give the conversation's id and title.

#### Scenario: After a question
- **WHEN** an agent reads the history after one answered question
- **THEN** the first entry holds that question, its answer and its stats, with the current conversation's id and title

#### Scenario: After a new conversation
- **WHEN** an agent starts a new conversation and reads the history
- **THEN** it receives no entries and the new conversation's id

### Requirement: Live events
The app SHALL keep the most recent events (at least 1,000) with increasing sequence numbers: question ready, answer text, search proposed, search started, speaker identified, answer completed with stats, answer failed, voice started and stopped, hands-free state changed, speech started, confirmed, ended and dropped, and errors shown. An agent SHALL be able to read the events after a given sequence number and to wait up to a given time for new ones.

#### Scenario: Follow an answer
- **WHEN** an agent reads the events after the last number it saw, with a wait, while an answer streams
- **THEN** it receives the answer text in order as it arrives, then the completion with its stats

#### Scenario: Too old
- **WHEN** an agent asks for events after a number that is no longer kept
- **THEN** it receives the oldest kept events and is told that some were missed

### Requirement: Visible control
When the control point runs, the settings panel SHALL show its address, each control request SHALL be written to the app log, and questions asked through the control point SHALL be marked as such in the history.

#### Scenario: Question from an agent
- **WHEN** an agent asks a text question
- **THEN** its history entry shows it came from the control point

### Requirement: List conversations
An agent SHALL be able to list the saved conversations, most recently used first, each with its id, title, last-used time, number of exchanges, and whether it is the current one. Selecting, deleting or replaying conversations SHALL NOT be offered to an agent.

#### Scenario: Two conversations
- **WHEN** the user has two saved conversations and an agent lists them
- **THEN** it receives both, the most recently used first, with the current one marked

### Requirement: Start a new conversation
An agent SHALL be able to start a new conversation, with the same effect as the "Nouvelle conversation" button: later questions go to a new conversation with no turns, and the earlier one stays saved.

#### Scenario: New conversation by an agent
- **WHEN** an agent starts a new conversation and then asks a question
- **THEN** the conversation list shows a new conversation holding that question, and the earlier one is still listed
