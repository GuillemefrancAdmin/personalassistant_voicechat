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
An agent SHALL be able to read the app's current state: mode, every option it can change, the voices offered, the hands-free state, whether an answer is being generated or spoken, a pending search and its query, conversation turns, the last error, the face model, the side bar view and whether it and the history pane are shown, the head turn, replay and enrolment in progress, and the number of recognised voices.

#### Scenario: While speaking
- **WHEN** the assistant is reading an answer aloud and an agent reads the state
- **THEN** the state says an answer is being spoken

#### Scenario: Layout and face
- **WHEN** the user has chosen the male head and hidden the history pane, and an agent reads the state
- **THEN** the state reports the face model `male` and the history pane as hidden

### Requirement: Change the options
An agent SHALL be able to change every option a user can change in the window: mode, reading aloud, relay, web search, conversation, speaker recognition, expressions, Découpage, voice, live preview, hands-free, the face and its model, the side bar view, the side bar, the history pane, and hands-free listening. A change SHALL take effect, be remembered and be shown exactly as the same click in the window. An unknown option or value SHALL be rejected with a message naming it, changing nothing.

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

#### Scenario: Choose the male head
- **WHEN** an agent sets the face model to `male`
- **THEN** the window shows the built-in male head, Réglages shows « Tête intégrée (homme) », and it is still chosen after a restart

#### Scenario: Avatar file that cannot be used
- **WHEN** an agent sets the face model to a path that is not a usable `.vrm` or `.glb` file
- **THEN** the request is refused with the same reason the window shows, and the face model does not change

#### Scenario: Show the settings view
- **WHEN** an agent sets the side bar view to `settings`
- **THEN** the Réglages window opens (or comes to the front) on its last page, the side bar keeps its view, and `get_state` reports `settingsWindowOpen: true`

#### Scenario: Hide the history pane
- **WHEN** an agent hides the history pane
- **THEN** the right pane closes, its icon in the right bar is no longer marked, and it is still hidden after a restart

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
The app SHALL keep at least the 1,000 most recent events, numbered in order: question, answer text, searches, speaker identified, answer completed (with stats) or failed, voice started and stopped, hands-free and speech detection changes, replay started and stopped, conversation opened and deleted, recognised voices changed, and errors shown. An agent SHALL be able to read the events after a given number and wait up to a given time for new ones.

#### Scenario: Follow an answer
- **WHEN** an agent reads the events after the last number it saw, with a wait, while an answer streams
- **THEN** it receives the answer text in order as it arrives, then the completion with its stats

#### Scenario: Too old
- **WHEN** an agent asks for events after a number that is no longer kept
- **THEN** it receives the oldest kept events and is told that some were missed

#### Scenario: User opens a conversation
- **WHEN** the user clicks another conversation in the list
- **THEN** a conversation opened event with its id follows

### Requirement: Visible control
When the control point runs, the settings panel SHALL show its address, each control request SHALL be written to the app log, and questions asked through the control point SHALL be marked as such in the history.

#### Scenario: Question from an agent
- **WHEN** an agent asks a text question
- **THEN** its history entry shows it came from the control point

### Requirement: List conversations
An agent SHALL be able to list the saved conversations, most recently used first, each with its id, title, last-used time, number of exchanges, and whether it is the current one. The ids SHALL be the ones accepted for opening and deleting a conversation.

#### Scenario: Two conversations
- **WHEN** the user has two saved conversations and an agent lists them
- **THEN** it receives both, the most recently used first, with the current one marked

### Requirement: Start a new conversation
An agent SHALL be able to start a new conversation, with the same effect as the "Nouvelle conversation" button: later questions go to a new conversation with no turns, and the earlier one stays saved.

#### Scenario: New conversation by an agent
- **WHEN** an agent starts a new conversation and then asks a question
- **THEN** the conversation list shows a new conversation holding that question, and the earlier one is still listed

### Requirement: Control coverage
Every action a user can take in the window SHALL also be available through the control point, as a tool or an option of
`set_options`, with the same effect and the same refusals. The only exceptions SHALL be listed with their reason: copying to
the clipboard, dragging a divider or resizing the window, and keyboard focus. A new window action SHALL be added to the
control point in the same change that adds it to the window.

#### Scenario: New window action without a tool
- **WHEN** a developer adds a button to the window and gives it no control tool, option or listed exception
- **THEN** the automated test suite fails and names that action

#### Scenario: New remembered setting without an option
- **WHEN** a developer adds a setting that is remembered between runs and gives it no `set_options` option or listed exception
- **THEN** the automated test suite fails and names that setting

#### Scenario: Every action covered
- **WHEN** the test suite runs on a build where every window action has a tool, an option or a listed exception
- **THEN** the coverage test passes

#### Scenario: Log copy button
- **WHEN** the coverage test meets the log view's « Copier » button
- **THEN** it accepts it as a clipboard exception and does not ask for a tool

### Requirement: Open a saved conversation
An agent SHALL be able to open a saved conversation by its id, with the same effect as clicking it in the list: it becomes the current one, with its entries and turns, and later questions go to it. As in the window, the request SHALL be refused while a recording or an answer is in progress. An unknown id SHALL be refused with a message naming it.

#### Scenario: Open an earlier conversation
- **WHEN** an agent opens a conversation listed by `list_conversations` that is not the current one
- **THEN** the window shows its entries, the state reports its id, and `get_history` returns its entries

#### Scenario: Busy
- **WHEN** an agent opens a conversation while an answer is being generated
- **THEN** the request is refused and the current conversation does not change

#### Scenario: Unknown id
- **WHEN** an agent opens an id that is not a saved conversation
- **THEN** the request is refused with a message naming the id

### Requirement: Delete a saved conversation
An agent SHALL be able to delete a saved conversation by its id, with its entries and audio, only when it confirms explicitly. The window's confirmation dialog SHALL NOT be shown. As in the window, deleting a conversation with a recording, an answer or a replay in progress SHALL be refused. Deleting the current one SHALL make another current, as in the window.

#### Scenario: Confirmed delete
- **WHEN** an agent deletes a conversation that is not the current one, with confirmation
- **THEN** it disappears from the list and from `list_conversations`, and its files are removed from disk

#### Scenario: Without confirmation
- **WHEN** an agent asks to delete a conversation without confirming
- **THEN** the request is refused with a message saying confirmation is required, and nothing is deleted

#### Scenario: In use
- **WHEN** an agent deletes the conversation whose answer is being generated
- **THEN** the request is refused and the conversation stays

### Requirement: Delete every saved conversation
An agent SHALL be able to delete every saved conversation with `delete_all_conversations`, on the same path as « Tout supprimer », only when it confirms explicitly. The response SHALL give how many were deleted and the state, and a `conversations_deleted` event SHALL report the count. It SHALL be refused while a recording, an answer or a replay is in progress.

#### Scenario: Confirmed delete all
- **WHEN** an agent calls `delete_all_conversations` with confirmation
- **THEN** `list_conversations` is empty, the files are removed from disk, and the response gives the count

#### Scenario: Delete all without confirmation
- **WHEN** an agent calls `delete_all_conversations` without confirming
- **THEN** the request is refused with a message saying confirmation is required, and nothing is deleted

### Requirement: Replay saved audio
An agent SHALL be able to replay the saved audio of one entry of the current conversation, given by its number, or of all its entries oldest first, as « Tout lire » does. It SHALL also be able to stop the replay. As in the window, a replay SHALL be refused while an answer is being made or read aloud or a recording is in progress, and refused for an entry with no saved audio.

#### Scenario: Replay one entry
- **WHEN** an agent replays entry 2, which has saved question and answer audio
- **THEN** the question recording then the answer voice play, the entry is highlighted in the window, and `replay_started` then `replay_stopped` events follow

#### Scenario: Replay all
- **WHEN** an agent replays all
- **THEN** every entry with audio plays oldest first, and the state reports a replay of all in progress until it ends

#### Scenario: No audio
- **WHEN** an agent replays an entry with no saved audio
- **THEN** the request is refused with a message saying the entry has no audio

#### Scenario: Stop the replay
- **WHEN** a replay is playing and an agent asks to stop the replay
- **THEN** the playback stops and the state reports no replay

### Requirement: Manage recognised voices
An agent SHALL be able to list the recognised voices, each with its id and first name; to rename one; and to delete one only with explicit confirmation, without the window's dialog. A rename SHALL be refused, as in the window, when the name is empty, invalid or already used. An unknown id SHALL be refused with a message naming it. The window's Voix reconnues list SHALL show each change.

#### Scenario: Rename
- **WHEN** an agent renames the voice « Marie » to « Marie-Ève »
- **THEN** the list in the window and `list_speakers` show « Marie-Ève », and later answers greet « Marie-Ève »

#### Scenario: Name taken
- **WHEN** an agent renames a voice to a first name another voice already has
- **THEN** the request is refused with the same message as in the window, and nothing changes

#### Scenario: Delete without confirmation
- **WHEN** an agent deletes a voice without confirming
- **THEN** the request is refused and the voice stays

### Requirement: Enrol a recognised voice
An agent SHALL be able to add a recognised voice from a first name and three WAV recordings, each read from a file path or given in base64. Each recording SHALL be checked as in the window, needing at least 2 s of speech. A recording that is too short, an unreadable file, a name already used, or speaker recognition being unavailable SHALL be refused with a message, and no voice SHALL be added.

#### Scenario: Enrol
- **WHEN** an agent enrols « Paul » with three recordings of 4 s of speech each
- **THEN** « Paul » appears in the Voix reconnues list and in `list_speakers`, and a later question in that voice is labelled « Question de Paul »

#### Scenario: Too short
- **WHEN** one of the three recordings has 1 s of speech
- **THEN** the request is refused with a message naming that recording, and no voice is added

### Requirement: Push-to-record with the microphone
An agent SHALL be able to start a recording with the real microphone and then stop it, either sending it or discarding it, as Enregistrer, a second press and Escape do. The recording SHALL be handled exactly as one made with the button in the current mode. Starting SHALL be refused while hands-free is on or a recording is already in progress. Stopping SHALL be refused when nothing is recording.

#### Scenario: Record and send
- **WHEN** an agent starts a recording, a person speaks a question, and the agent stops it with send
- **THEN** the question is transcribed and answered as after two presses of Enregistrer

#### Scenario: Record and discard
- **WHEN** an agent starts a recording and stops it with discard
- **THEN** nothing is sent and nothing is added to the history

#### Scenario: Hands-free on
- **WHEN** an agent starts a recording while hands-free is on
- **THEN** the request is refused with a message saying to turn hands-free off or to use listening

### Requirement: Turn the head
An agent SHALL be able to turn the 3D head to a given yaw and pitch in degrees, or to reset it to face the viewer, with the same easing and limits as turning it with the mouse. Pitch SHALL be limited to ±35°. The state SHALL report the turn the head is moving toward. A turn made with the mouse SHALL be reported the same way.

#### Scenario: Turn to the side
- **WHEN** an agent turns the head to yaw 45 and pitch 0
- **THEN** the head eases to a three-quarter view, the eyes keep looking at the viewer, and the state reports yaw 45

#### Scenario: Pitch beyond the limit
- **WHEN** an agent turns the head to pitch 60
- **THEN** the head tilts to 35° and the state reports pitch 35

#### Scenario: Reset
- **WHEN** an agent resets the head
- **THEN** the head eases back to face the viewer and the state reports yaw 0 and pitch 0

### Requirement: Reload the voices
An agent SHALL be able to reload the voice list from Voice Studio, with the same effect as at startup. The result SHALL be the new state with the voices offered, or the reason the voices are unavailable.

#### Scenario: Voice Studio back
- **WHEN** Voice Studio was down at startup, is now up, and an agent reloads the voices
- **THEN** the state lists the voices Voice Studio offers and no voice error

### Requirement: Long-term memory of an answer
An agent SHALL be able to read and change « Citer la mémoire » through the option `cite_memory` of `set_options`, reported in `get_state`, with the same effect and memory as the checkbox. When an answer's memories arrive, a `memories` event SHALL give the answer's id and each memory's tag and text. The completion event and the result of a question the agent waited for SHALL list each memory with its tag, text and whether the answer cites it.

#### Scenario: Turn citations off
- **WHEN** an agent sets `cite_memory` to false
- **THEN** the checkbox in Réglages is unchecked, `get_state` reports it off, and it is still off after a restart

#### Scenario: Waited answer with memories
- **WHEN** an agent asks a question with wait, and the answer used two memories and cites `M1`
- **THEN** the result lists M1 as cited and M2 as not cited, with their texts

#### Scenario: Follow the memories
- **WHEN** an agent reads the events while an answer that uses memories streams
- **THEN** it receives a `memories` event with the answer's id and the tagged memories before the completion

### Requirement: Web browsing of an answer
An agent SHALL be able to read and change « Lire les pages web » through the option `browse_pages` of `set_options`, with the same effect and memory as the checkbox, and `get_state` SHALL report it and whether the browser is available. A `page_opened` event SHALL give the answer's id and each page's title and address as it is read, and `page_failed` its address and reason. The result of a question the agent waited for SHALL list the pages read.

#### Scenario: Turn browsing off
- **WHEN** an agent sets `browse_pages` to false
- **THEN** the checkbox is unchecked, `get_state` reports it off, and it is still off after a restart

#### Scenario: Follow the pages
- **WHEN** an agent asks a question with wait whose confirmed search reads two pages
- **THEN** it receives two `page_opened` events before the completion, and the result lists both pages

### Requirement: Reason a recording was dropped
The `speech_dropped` event SHALL say why the recording was dropped: `too_short`, or `too_quiet` when it never reached a voice's level.

#### Scenario: Faint sound dropped
- **WHEN** hands-free listening picks up a faint sound that never reaches a voice's level
- **THEN** a `speech_dropped` event with reason `too_quiet` follows, and nothing is sent to the model

### Requirement: Automatic search option
An agent SHALL be able to read and change « Recherche automatique » through the `set_options` option `auto_search`, with the same effect and memory as the checkbox, and `get_state` SHALL report it. The completion of an answer SHALL report whether its search ran automatically.

#### Scenario: Turn automatic search off
- **WHEN** an agent sets `auto_search` to false
- **THEN** the checkbox is unchecked, `get_state` reports it off, the next decided search is proposed instead of run, and it is still off after a restart

#### Scenario: Automatic search followed
- **WHEN** an agent asks « Quels films au cinéma Opéra de Jonquière ce soir ? » with wait while `auto_search` is on
- **THEN** it receives `search_started` without `search_proposed`, and the result lists the pages read and stats marking the search as automatic

### Requirement: Web view option and state
An agent SHALL be able to read and change « Afficher la page web » through the `set_options` option `show_web_view`, with the same effect and memory as the checkbox. `get_state` SHALL report the option and the panel: whether it is shown, and the title and address of its page. The events `web_view_shown` (with title and address, when the panel appears or changes page) and `web_view_hidden` SHALL follow the panel.

#### Scenario: Turn the panel off
- **WHEN** an agent sets `show_web_view` to false
- **THEN** the checkbox is unchecked, later browsing shows no panel, and it is still off after a restart

### Requirement: See and close the web view
The tool `get_web_view` SHALL return the picture the panel currently shows (JPEG) with its title and address, or say that no page is shown. The tool `hide_web_view` SHALL close the panel exactly as its × button.

#### Scenario: See what the assistant reads
- **WHEN** an agent calls `get_web_view` while the panel shows the cinema's page
- **THEN** it receives the page's current picture, « Cinéma Opéra — Jonquière » and its address

#### Scenario: Close the panel
- **WHEN** an agent calls `hide_web_view` while the panel is shown
- **THEN** the panel disappears in the window, a `web_view_hidden` event follows, and `get_state` reports it hidden

#### Scenario: Nothing shown
- **WHEN** an agent calls `get_web_view` while no panel is shown
- **THEN** it is told that no page is shown, with no picture

### Requirement: Enlarge the web view
The tool `expand_web_view` SHALL enlarge the web view to the window (`expanded=true`) or put it back (`expanded=false`), exactly as its ⛶ button, and SHALL be refused when no page is shown. `get_state` SHALL report whether the web view is enlarged.

#### Scenario: Enlarge for a look
- **WHEN** an agent calls `expand_web_view` with `expanded=true` while a page is shown
- **THEN** the page fills the window and `get_state` reports the web view as expanded

#### Scenario: No page
- **WHEN** an agent calls `expand_web_view` while no page is shown
- **THEN** the request is refused with « No page is shown in the web view. »

### Requirement: Voice commands option and state
An agent SHALL be able to read and change « Commandes vocales » through the `set_options` option `voice_commands`, with the same effect and memory as the checkbox. `get_state` SHALL report the option, whether the command model is available (and why not), whether an answer is paused, and whether the assistant is asleep. A `voice_command` event SHALL give each command that runs (its name, the phrase heard, its confidence, and whether it came from the model or the transcript).

#### Scenario: Turn commands off
- **WHEN** an agent sets `voice_commands` to false
- **THEN** the checkbox is unchecked, a spoken « pause » is sent to Gemma, and it is still off after a restart

#### Scenario: Follow a spoken command
- **WHEN** the user says « stop » during an answer
- **THEN** a `voice_command` event with name `stop` follows, and no `question` event

### Requirement: Run and list commands
The tool `run_command` SHALL run any voice command by its name (as `list_commands` gives them) exactly as if it had been said. It SHALL report what the notice would say when there is nothing to act on, and reject an unknown name with the list of names. The tool `list_commands` SHALL return each command with its phrases and its trained threshold.

#### Scenario: Pause from an agent
- **WHEN** an agent calls `run_command` with `pause` while an answer is read
- **THEN** the voice pauses, `get_state` reports `paused`, and `run_command` with `continue` resumes it

#### Scenario: Unknown command
- **WHEN** an agent calls `run_command` with `dance`
- **THEN** the request is rejected with the list of command names

### Requirement: Train a command
The tool `train_command` SHALL train one command from two WAV recordings (paths or base64), as the window's training does. It SHALL return whether each sample was recognized, what was heard, and the threshold kept.

#### Scenario: Train pause
- **WHEN** an agent sends two recordings of « pause » to `train_command`
- **THEN** it receives both confidences and the new threshold, and `list_commands` shows it

### Requirement: Transcription option and state
`set_options` SHALL take `transcription`: "whisper" or "gemma" (case and spaces ignored), changing the window's « Transcription Whisper » option on the same code path. Any other value SHALL be refused with nothing changed. `get_state` SHALL report `transcription` and `whisperAvailable` (whether Whisper has an address: the LiteLLM proxy, or `WHISPER_URL` when set).

#### Scenario: Switch to Whisper
- **WHEN** an agent calls `set_options` with `transcription: "whisper"`
- **THEN** the option is checked in the window, remembered, and `get_state` reports `transcription: "whisper"`

#### Scenario: Whisper through the proxy
- **WHEN** `WHISPER_URL` is empty and `LITELLM_BASE_URL` is set
- **THEN** `get_state` reports `whisperAvailable: true`

#### Scenario: Unknown engine
- **WHEN** an agent calls `set_options` with `transcription: "vosk"`
- **THEN** the call fails and no option changes

### Requirement: Run the checks and read the log
An agent SHALL be able to run the « Vérifications » checks and read their results, with the same wording and summary as the
window, and SHALL be able to read the app log. The log content SHALL NOT contain a key value. Running checks while another
run is in progress SHALL return the run in progress rather than starting a second one.

#### Scenario: Agent runs the checks
- **WHEN** an agent asks for the checks on a machine where the speaker model file is missing
- **THEN** the reply lists that check as failed with the path looked for, the other results, and the summary counts

#### Scenario: Agent reads the log tail
- **WHEN** an agent asks for the log without saying how many lines
- **THEN** it receives the most recent lines, newest first, and can ask for a given number of them

#### Scenario: Agent reads failed lines only
- **WHEN** an agent asks for the log with failures only
- **THEN** it receives only the lines the window would draw in red, newest first

#### Scenario: Run started by an agent shows in the window
- **WHEN** an agent runs the checks
- **THEN** the « Vérifications » view shows that run as if the user had clicked the button

#### Scenario: Run already going
- **WHEN** an agent asks for the checks while the user's run is still going
- **THEN** no second run starts and the reply says a run is in progress

### Requirement: Check results in the state
The state SHALL report that a check run is in progress, when the last run finished, how many of its checks failed, and which
ones, so an agent can follow a diagnosis without reading the log. A failed check SHALL also be an event.

#### Scenario: Follow a failing check
- **WHEN** a check run fails on Whisper
- **THEN** an agent reading the events after the last number it saw receives that failure with its reason

### Requirement: Reactivity setting reachable by an agent
The « Réactivité » choice SHALL be a remembered setting readable in `get_state` and changeable with `set_options` (values `rapide`, `equilibre`, `qualite`). An unknown or empty value SHALL be refused, naming the option. The window's control SHALL change on the same code path as the agent's.

#### Scenario: Agent sets Rapide
- **WHEN** an agent calls `set_options` with `reactivity: "rapide"`
- **THEN** the window's « Réactivité » shows Rapide, `get_state` reports `"reactivity": "rapide"`, and the next answer uses the fast pause and speculative continuation

#### Scenario: Agent sees whether the relay speculates
- **WHEN** an agent calls `get_state`
- **THEN** it reports `relayStartMs` (the relay model's recent median time to first token, null before its first answer) and `speculating` (whether the next relay answer opens its continuation early)

#### Scenario: Bad value refused
- **WHEN** an agent calls `set_options` with `reactivity: "turbo"`
- **THEN** the call fails naming `reactivity`, and the setting is unchanged

### Requirement: Voice list address option
An agent SHALL be able to read and change the address the voice list is read from, as an option of `set_options`,
with the same effect as editing that setting in `.env`: it takes effect for the next voice-list load and is remembered.
An empty or malformed address SHALL be rejected with a message naming it, changing nothing.

#### Scenario: Point the voice list somewhere else
- **WHEN** an agent sets the voice-list address to `http://100.105.126.85:3900` and reloads the voices
- **THEN** the voices come from that address, and it is still that address after a restart

#### Scenario: Empty address
- **WHEN** an agent sets the voice-list address to an empty value
- **THEN** the request is rejected with a message naming the option, and the address does not change

### Requirement: Speech failure through the proxy
The « Voix » checks an agent sees SHALL exercise the same path the app speaks with. When speech goes through the
LiteLLM proxy, a failed check SHALL name the proxy's answer, and `get_state` SHALL still report it in
`checksFailed` and `checksFailedNames`.

#### Scenario: Proxy up, synthesis service down
- **WHEN** an agent runs the checks while the proxy answers but cannot reach the synthesis service
- **THEN** the voice check fails with the proxy's message, `checksFailed` counts it, and its name is in
  `checksFailedNames`

### Requirement: Acknowledgement setting reachable by an agent
« Accusé de réception » SHALL be readable in `get_state` as `acknowledge` (true/false) and changeable with `set_options acknowledge`, on the same code path as the window's toggle, and remembered the same way.

#### Scenario: Agent turns it off
- **WHEN** an agent calls `set_options` with `acknowledge: false`
- **THEN** the window's toggle is off, `get_state` reports `"acknowledge": false`, and the next hands-free question plays no acknowledgement

#### Scenario: Bad value refused
- **WHEN** an agent calls `set_options` with `acknowledge: "souvent"`
- **THEN** the call fails (not a boolean) and the setting is unchanged

### Requirement: Turn-taking reported to an agent
`get_state` SHALL report `echoGainDb` (the learned echo estimate, absent when unknown). The event stream SHALL send `speech_rejected_echo` (with the heard text) when a recording is dropped as echo, `pause_adjusted` (with `reason` `finished` or `continues` and the pause in ms) when an early transcript changes the pause, and `acknowledged` (with the phrase) when an acknowledgement plays.

#### Scenario: Agent follows an echo rejection
- **WHEN** the assistant hears its own voice and drops the recording
- **THEN** an agent following events receives `speech_rejected_echo` with the transcript, and no `question` event

#### Scenario: Agent follows a shortened pause
- **WHEN** an early transcript ends in a finished sentence
- **THEN** an agent receives `pause_adjusted` with `reason: "finished"` before `speech_ended`

### Requirement: Show, hide and quit the window
An agent SHALL be able to show and activate the window (`show_window`), hide it to the notification area (`hide_window`, even when the setting is off), and quit the app (`quit`), on the same code paths as the notification-area menu. `quit` SHALL be refused unless it is called with `confirm: true`.

#### Scenario: Agent brings the window back
- **WHEN** the window is hidden and an agent calls `show_window`
- **THEN** the window comes back in front and `get_state` reports `"windowVisible": true`

#### Scenario: Quit without confirmation refused
- **WHEN** an agent calls `quit` without `confirm: true`
- **THEN** the call fails naming `confirm`, and the app keeps running

#### Scenario: Quit confirmed
- **WHEN** an agent calls `quit` with `confirm: true`
- **THEN** the call answers first, then the app ends as with « Quitter »

### Requirement: Notification-area option and window state
`get_state` SHALL report `windowVisible` and `minimizeToTray`. `set_options minimize_to_tray` SHALL change « Réduire dans la zone de notification » on the same code path as the window, remembered the same way.

#### Scenario: Agent turns the setting off
- **WHEN** an agent calls `set_options` with `minimize_to_tray: false`
- **THEN** `get_state` reports `"minimizeToTray": false`, the Réglages option is off, and closing the window quits the app

### Requirement: Read and change the server settings
An agent SHALL be able to list the server settings (key, group, label, value in force, whether the user overrode it) and to
change or reset them with the window's rules: an invalid value SHALL refuse the whole change, naming each problem. Secret
values SHALL never be returned, only whether they are set. The state SHALL report that a restart is needed after a save, and
a save SHALL be an event.

#### Scenario: Agent changes a model
- **WHEN** an agent sets `CONTINUE_MODEL` to `other`
- **THEN** the reply says it is saved and a restart is needed, and `get_state` reports the restart as needed

#### Scenario: Agent sends an invalid value
- **WHEN** an agent sets `RELAY_MAX_WORDS` to `many`
- **THEN** the call is refused with `RELAY_MAX_WORDS must be an integer` and nothing is saved

### Requirement: Restart the app
An agent SHALL be able to restart the app with `confirm: true`. Without `greet` it restarts as « Redémarrer » in Serveur does, with no greeting; with `greet: true` it restarts as « Redémarrer l'application » does, and the greeting is said. The control point goes away and comes back with the new copy.

#### Scenario: Restart without confirm
- **WHEN** an agent calls restart without `confirm: true`
- **THEN** it is refused and the app keeps running

#### Scenario: Restart with the greeting
- **WHEN** an agent calls restart with `confirm: true` and `greet: true`
- **THEN** the new copy of the app says the greeting, and its `greeted` event carries the phrase

### Requirement: Active profile reachable by an agent
`get_state` SHALL report the active profile (its id and first name, or the guest) and whether a registration offer or spoken enrolment is open, with its step. An agent SHALL be able to choose the active profile with `set_active_profile`, giving a voice id from `list_speakers`, or nothing for the guest. An unknown id SHALL be refused with a message naming it. A `profile_changed` event SHALL report every switch and its cause: voice, window, control or deletion.

#### Scenario: Agent picks a profile
- **WHEN** an agent calls `set_active_profile` with Marie's id
- **THEN** the window shows « Marie » as the active profile, `get_state` reports her, and a `profile_changed` event with cause `control` is sent

#### Scenario: Unknown id
- **WHEN** an agent calls `set_active_profile` with an id no voice has
- **THEN** the request is refused with a message naming the id, and the active profile does not change

#### Scenario: Switch by voice followed
- **WHEN** François is recognised on a question asked through `ask_audio` while the guest is active
- **THEN** a `profile_changed` event with cause `voice` is sent before the question's `completed` event

### Requirement: Per-person options through the control point
Options changed with `set_options` that are per-person settings SHALL change the active profile's settings only, as the same change in the window does. `get_state` SHALL report the active profile's values.

#### Scenario: Relay for the active profile
- **WHEN** Marie is active and an agent turns relay off, then sets the active profile to François
- **THEN** `get_state` reports relay on for François, and off again after Marie is set back

### Requirement: Startup greeting reachable by an agent
`set_options` SHALL accept `startup_greeting` (on/off), remembered as the Réglages option is, and `get_state` SHALL report it. A `greeted` event SHALL report the phrase said at launch, or that it was skipped and why: option off, restart, or speech unavailable.

#### Scenario: Agent turns the greeting off
- **WHEN** an agent sets `startup_greeting` off and calls `restart` with confirmation
- **THEN** the Réglages option is unchecked and the new copy starts without saying anything

#### Scenario: Agent reads the greeting
- **WHEN** the app starts with the option on and an agent reads `get_events`
- **THEN** a `greeted` event carries the sentence that was said

### Requirement: Registration offer reachable by an agent
`set_options` SHALL accept `offer_profiles` (on/off), remembered as the Réglages option is. An agent SHALL answer an open offer or enrolment step the way a user does, with `ask_audio`, `ask_text` or `record`. Events SHALL follow the flow:
- `registration_offered`, with the mode;
- `registration_step`, with the step and, for the sentences, the sentence to read;
- `registration_ended`, with its outcome (created, with the voice id and name, or why not).

#### Scenario: Agent turns the offer off
- **WHEN** an agent sets `offer_profiles` off
- **THEN** the Réglages option is unchecked, no offer is made to an unknown voice, and it is still off after a restart

#### Scenario: Agent follows a registration
- **WHEN** `new_voice_mode` is `sentences`, an unknown voice asked through `ask_audio` gets the offer, and the agent answers « oui », a first name, « oui », and three recordings through `ask_audio`
- **THEN** the agent receives `registration_offered`, a `registration_step` for each step, and `registration_ended` with outcome created, and `list_speakers` shows the new voice

### Requirement: New voice mode reachable by an agent
`set_options` SHALL accept `new_voice_mode` (`ask_name` or `sentences`, case and spaces ignored), remembered as the Réglages choice is, and `get_state` SHALL report `newVoiceMode` and `newVoiceModeOptions`. Any other value SHALL be refused with nothing changed.

#### Scenario: Agent picks the mode
- **WHEN** an agent calls `set_options` with `new_voice_mode: "sentences"`
- **THEN** the Réglages choice shows « Proposer un profil (trois phrases) », `get_state` reports `newVoiceMode: "sentences"`, and it is kept after a restart

#### Scenario: Unknown mode
- **WHEN** an agent calls `set_options` with `new_voice_mode: "always"`
- **THEN** the call fails naming `new_voice_mode` and its accepted values, and nothing changes

#### Scenario: Agent follows a name asked directly
- **WHEN** `new_voice_mode` is `ask_name`, an unknown voice asks a 3-second question through `ask_audio`, and the agent answers « Je m'appelle Marie » then « Oui » through `ask_audio` in the same voice
- **THEN** the agent receives `registration_offered` with mode `ask_name`, `registration_step` `name` then `confirm_name`, and `registration_ended` with outcome created and the name « Marie », and `list_speakers` shows her

#### Scenario: Agent sees why no profile was made
- **WHEN** a flow ends without a profile
- **THEN** `registration_ended` gives the outcome declined, never, cancelled, timeout, question or not_enough_speech, and a name asked again shows as `registration_step` `name`, with `extra_sentence` when one more sentence is asked

### Requirement: Welcome reported to an agent
A `welcomed` event SHALL report each spoken welcome, with the person's id, first name and the phrase.

#### Scenario: Agent follows a welcome
- **WHEN** an enrolled voice is recognised on a question asked through `ask_audio`
- **THEN** a `welcomed` event with that name and phrase comes before the question's `completed` event

### Requirement: Agent's refused server settings stay out of the window
When an agent's `set_server_settings` is refused, its problems SHALL be returned to the agent only, and the Serveur view SHALL NOT show them. Problems of a save made in the window SHALL still be shown there.

#### Scenario: Agent sends an unknown setting
- **WHEN** an agent calls `set_server_settings` with a key that is not a setting of the app
- **THEN** the call fails naming it, and the Serveur view shows no error

### Requirement: Assistant view for an agent
`set_options side_view` SHALL accept "assistant" (case and spaces ignored), which opens the Assistant view. The character and tu / vous settings SHALL be reachable through `get_server_settings` and `set_server_settings`, like the other server settings.

#### Scenario: Agent opens the view
- **WHEN** an agent calls `set_options` with `side_view: "assistant"`
- **THEN** the side bar shows the Assistant view, and `get_state` reports `sideView: "assistant"`

#### Scenario: Agent sets the character
- **WHEN** an agent calls `set_server_settings` with `ASSISTANT_CHARACTER_PROMPT`
- **THEN** the value is saved and applies after a restart

### Requirement: Voice display options
`set_options` SHALL take `voice_display` ("face", "eye", "orb", "ring" or "waveform") and `voice_display_color` ("auto", "red", "amber", "blue", "violet" or "green"), case and spaces ignored, changing the window's choice for the active person on the same code path. Any other value SHALL be refused with nothing changed. `get_state` SHALL report `voiceDisplay`, `voiceDisplayOptions`, `voiceDisplayColor` and `voiceDisplayColorOptions`.

#### Scenario: Agent chooses the orb
- **WHEN** an agent calls `set_options` with `voice_display: "orb"` and `voice_display_color: "violet"`
- **THEN** the window shows a violet orb, `get_state` reports `voiceDisplay: "orb"`, `voiceDisplayColor: "violet"` and `face: false`, and both are kept after a restart

#### Scenario: Unknown style
- **WHEN** an agent calls `set_options` with `voice_display: "hologram"`
- **THEN** the call fails naming `voice_display` and its accepted values, and nothing changes

### Requirement: Face option kept
The `face` option SHALL keep working: true chooses "face", false chooses "waveform". `face` in the state SHALL be true exactly when the style is "face".

#### Scenario: Old face option
- **WHEN** an agent calls `set_options` with `face: true` while the style is "ring"
- **THEN** the style becomes "face"

### Requirement: Relances option for an agent
`set_options` SHALL take `nudges` (true or false), changing the « Relances » toggle on the same code path. `get_state` SHALL report `nudges` and the seconds until the next relance (absent when none is planned).

#### Scenario: Agent turns relances off
- **WHEN** an agent calls `set_options` with `nudges: false`
- **THEN** the centre toggle shows off, `get_state` reports `nudges: false` and no next relance, and it is kept after a restart

### Requirement: Relance on demand and reported
A `nudge` tool SHALL say one relance now, on the same path as a timed one, or refuse naming the reason when one cannot be said (for example an answer in progress, or reading aloud off). Each relance SHALL be reported by a `nudged` event with the phrase, why it was said (`startup`, `silence` or `agent`) and whether it came from memory.

#### Scenario: Agent tries a relance
- **WHEN** an agent calls `nudge` while the app is idle with hands-free listening on
- **THEN** a relance is spoken, and a `nudged` event reports its phrase with `reason: "agent"`

#### Scenario: Refused while answering
- **WHEN** an agent calls `nudge` while an answer is being read aloud
- **THEN** the call fails naming the answer in progress, and nothing is said

### Requirement: Start the onboarding through the control point
The tool `start_onboarding` SHALL start the onboarding for a voice id from `list_speakers`, making it the active profile, as « Faire connaissance » does. It SHALL accept an optional step (`about`, `assistant`, `commands`) to start from. An unknown id or step SHALL be refused with a message naming it. An agent SHALL reply to the onboarding the way a user does, with `ask_text`, `ask_audio` or `record`, including « passer », « plus tard » and « annuler ».

#### Scenario: Agent runs the onboarding
- **WHEN** an agent calls `start_onboarding` for Marie and answers each question with `ask_text`
- **THEN** Marie is the active profile, each answer goes to the onboarding instead of being answered, and `get_state` shows the step moving on

#### Scenario: Unknown step
- **WHEN** an agent calls `start_onboarding` with step `hobbies`
- **THEN** the call is refused with a message naming `hobbies` and the valid steps

### Requirement: Onboarding in the state and events
`get_state` SHALL report whether an onboarding is open, for which profile, its step and its current question or command. Events SHALL follow it: `onboarding_step` (step and question), `onboarding_answer` (step, question, whether it was saved or skipped), and `onboarding_ended` (outcome: completed, paused, cancelled or timeout, and the steps done).

#### Scenario: Agent follows an onboarding
- **WHEN** Marie completes the onboarding by voice while an agent reads `get_events`
- **THEN** the agent receives an `onboarding_step` for each question, an `onboarding_answer` for each reply, and `onboarding_ended` with outcome completed

### Requirement: Assistant identity options for the active person
`set_options` SHALL accept `assistant_name`, `assistant_sex` (`homme` or `femme`), `assistant_character` and `tutoiement`, changing the active person's values as Assistant › Identité does (the computer's values for the guest), and `get_state` SHALL report the active person's values.

#### Scenario: Agent sets the assistant's sex
- **WHEN** Marie is active and an agent sets `assistant_sex` to `femme`
- **THEN** `get_state` reports `femme` for Marie, Assistant › Identité shows Femme, and François's value is unchanged

#### Scenario: Agent renames Marie's assistant
- **WHEN** Marie is active and an agent sets `assistant_name` to « Léa », then sets the active profile to François
- **THEN** `get_state` reports Georges for François, and Léa again after Marie is set back

### Requirement: Read and set a profile's details
`list_speakers` SHALL report each voice's card, sex, onboarding progress and `in_service_since` (the day it was enrolled). The tool `set_speaker_details` SHALL change a voice's card (`about`) and/or sex (`sex`: `homme`, `femme` or empty for not said), as editing them in Voix reconnues does; a field left out SHALL stay unchanged, and an empty `about` SHALL clear the card. An unknown id or sex SHALL be refused with a message naming it.

#### Scenario: Agent fills a card
- **WHEN** an agent calls `set_speaker_details` for François with `about` « J'ai deux chats. »
- **THEN** Voix reconnues shows that card, `list_speakers` reports it, and François's next answer's prompt holds it

#### Scenario: Agent sets the sex
- **WHEN** an agent calls `set_speaker_details` for Marie with `sex` `femme`
- **THEN** `list_speakers` reports Marie as a woman, her card is unchanged, and her next answer's prompt says the speaker is a woman

#### Scenario: Unknown sex
- **WHEN** an agent calls `set_speaker_details` with `sex` `autre`
- **THEN** the call is refused with a message naming `autre` and the valid values

### Requirement: Tools update check reachable by an agent
An agent SHALL be able to perform the Outils update check with the existing `check_updates` tool on the same update-checking path. The result SHALL report the outcome or reason for failure, and the update state and events SHALL remain available to the agent.

#### Scenario: Agent checks for an update
- **WHEN** an agent calls `check_updates` and a newer release is verified
- **THEN** the tool reports the ready version, the update state and event reflect it, and the window offers installation for approval

#### Scenario: Agent checks without a token
- **WHEN** an agent calls `check_updates` without a configured update token
- **THEN** the tool reports that checks are not configured and does not claim that the app is up to date

### Requirement: Tools window reachable by an agent
`set_options` SHALL accept `tools_window` (true to open or activate Outils, false to close it) on the same path as the window. `get_state` SHALL report `toolsWindowOpen` and `toolsView` (the last selected tool, even when closed); actual opening and closing SHALL produce `tools_window_opened` and `tools_window_closed` events. Repeating an already satisfied request SHALL be safe and SHALL NOT emit a false state-change event.

#### Scenario: Open and close Tools
- **WHEN** an agent sets `tools_window` to true and then false
- **THEN** Outils opens and closes, `get_state` reflects each state, and the corresponding events are available

### Requirement: Tools navigation reachable by an agent
The existing `set_options side_view` values `server`, `diagnostics` and `journal` SHALL open Outils and select the corresponding tool. Other `side_view` values SHALL continue to navigate the main sidebar.

#### Scenario: Agent opens the log
- **WHEN** an agent sets `side_view` to `journal`
- **THEN** Outils shows Journal, `get_state` reports `toolsView` as `journal` and the unchanged main sidebar view, and a `tools_view_changed` event follows

#### Scenario: Main sidebar remains independently navigable
- **WHEN** an agent opens Journal with `side_view` and then selects `assistant` with `side_view`
- **THEN** Journal remains selected in Outils, the main sidebar shows Assistant, and `get_state` reports both views separately

#### Scenario: Existing actions still work
- **WHEN** an agent uses `check_updates`, `run_checks`, `get_log`, `set_server_settings` or `restart`
- **THEN** each action keeps its existing result, confirmation and error behavior

### Requirement: Independent navigation state and events
`get_state` SHALL report the selected tool in `toolsView`, the main sidebar view in `mainSideView`, and preserve `sideView` as the last selected logical view. A change of tool selection SHALL emit `tools_view_changed` with the selected tool and no server setting values.

#### Scenario: Selection state
- **WHEN** an agent selects `server` with `side_view`
- **THEN** `sideView` and `toolsView` both report `server`, `mainSideView` remains unchanged and `tools_view_changed` identifies the selected tool

### Requirement: Updates option and state
An agent SHALL be able to read and change « Vérifier les mises à jour » through the `set_options` option `auto_update`, with the same effect and memory as the checkbox. `get_state` SHALL report the option, the running version, the last check (time and outcome) and the update ready to install (its version), or none.

#### Scenario: Turn checks off
- **WHEN** an agent sets `auto_update` to false
- **THEN** the checkbox is unchecked, no check runs on its own, and it is still off after a restart

#### Scenario: Update in the state
- **WHEN** the 0.1.46 installer has been downloaded and verified
- **THEN** `get_state` reports `update_ready` = "0.1.46" and an `update_available` event was sent with that version

### Requirement: Check and install updates
`check_updates` SHALL run a check at once, as « Vérifier maintenant », and return its outcome. `install_update` SHALL need `confirm: true` and do what « Mettre à jour » does: wait for a quiet moment, start the installer and quit, after an `update_installing` event and an answer. Without an update ready, it SHALL be refused with that reason.

#### Scenario: Install through the agent
- **WHEN** an agent calls `install_update` with `confirm: true` while 0.1.46 is ready
- **THEN** it receives an answer and an `update_installing` event, the app closes, and 0.1.46 starts by itself

#### Scenario: Nothing to install
- **WHEN** an agent calls `install_update` with no update ready
- **THEN** the call is refused with « aucune mise à jour prête »

### Requirement: Notebooks option and state
An agent SHALL be able to read and change « Carnets NotebookLM » through the `set_options` option `notebooks`, with the same effect and memory as the checkbox. `get_state` SHALL report the option, whether notebook answers are available (with the reason when not), and the notebook titles currently known.

#### Scenario: Turn notebooks off
- **WHEN** an agent sets `notebooks` to false
- **THEN** the checkbox is unchecked, `get_state` reports it off, the next question about a notebook gets no notebook decision, and it is still off after a restart

#### Scenario: Read the notebooks
- **WHEN** an agent calls `get_state` while the proxy offers two notebooks
- **THEN** the state reports `notebooks` on, available, and both titles

### Requirement: Follow a notebook answer
Events SHALL let an agent follow a notebook answer, each with the answer's id. `notebook_started` gives the notebook and question. `notebook_wait` fires on each wait line. `notebook_asked_which` and `notebook_not_found` give the titles. `notebook_failed` gives the reason: `timeout`, `stopped` or `error`. `notebook_created` gives a created notebook's id, title and address. The result of a question the agent waited for SHALL give the notebook, the sources cited and the notebooks created.

#### Scenario: Follow the wait
- **WHEN** an agent asks « Qu'est-ce que dit mon carnet sur la gestion de projet à propos des risques ? » with wait, and the notebook takes 30 s
- **THEN** it receives `notebook_started` and one `notebook_wait` before the completion, and the result names the notebook and its sources

#### Scenario: Stopped by the agent
- **WHEN** an agent calls `stop` during a notebook wait
- **THEN** it receives `notebook_failed` with reason `stopped`, and the next `ask_text` is answered normally

#### Scenario: Notebook created
- **WHEN** an agent asks « Crée un carnet pour mon plan de rénovation » with wait, and the proxy reports the new notebook
- **THEN** it receives `notebook_created` with the id, title and address before the completion, and the result lists the notebook

### Requirement: Open a notebook
An agent SHALL be able to open a notebook with the `open_notebook` tool, by its id or title. The tool SHALL take the same path as clicking the notebook's line: Chrome, else the default browser, NotebookLM addresses only. An unknown id or title SHALL return an error naming the known notebooks.

#### Scenario: Open by title
- **WHEN** an agent calls `open_notebook` with the title « Plan de rénovation »
- **THEN** Chrome opens that notebook's page, as a click on its line would

#### Scenario: Unknown notebook
- **WHEN** an agent calls `open_notebook` with « Cuisine », which is no notebook
- **THEN** the tool returns an error listing the notebook titles, and nothing opens

### Requirement: Google sign-in for notebooks reachable by an agent
An agent SHALL be able to start the notebook Google sign-in with `google_sign_in`, which needs `confirm: true` and follows the same path as « Se connecter à Google ». It SHALL return the outcome: `restored`, `tool_missing`, `cancelled`, `timeout`, `invalid`, `not_shared` or `failed`, with a French message.

#### Scenario: Agent restores the login
- **WHEN** `get_state` reports `notebooks_auth: "expired"` and an agent calls `google_sign_in` with `confirm: true`, and the user signs in
- **THEN** the result is `restored`, `notebooks_auth` becomes `ok`, and `notebooks_sign_in_ended` reports `restored`

#### Scenario: Confirmation required
- **WHEN** an agent calls `google_sign_in` without `confirm: true`
- **THEN** the call is refused and no browser opens

#### Scenario: Sign-in already running
- **WHEN** an agent calls `google_sign_in` while a sign-in is in progress
- **THEN** it joins that sign-in and returns its outcome, without opening a second browser

### Requirement: Notebook sign-in state and events
`get_state` SHALL report `notebooks_auth` (`ok`, `expired` or `signing_in`). The app SHALL emit `notebooks_auth_expired` when the login becomes expired, and `notebooks_sign_in_started` and `notebooks_sign_in_ended` (with the outcome) around a sign-in. No event or result SHALL contain cookie values.

#### Scenario: Expiry observed
- **WHEN** the notebook list starts failing with an expired login
- **THEN** `notebooks_auth_expired` is emitted once and `get_state` reports `notebooks_auth: "expired"`

### Requirement: Cancel the notebook Google sign-in from an agent
`google_sign_in` with `cancel: true` SHALL stop a running sign-in, as « Annuler » does, without needing `confirm`. It SHALL return `cancelled` when one was running and `none_running` otherwise.

#### Scenario: Agent cancels
- **WHEN** a sign-in is running and an agent calls `google_sign_in` with `cancel: true`
- **THEN** the sign-in stops, the call returns `cancelled`, and `notebooks_sign_in_ended` reports `cancelled`

#### Scenario: Nothing to cancel
- **WHEN** no sign-in is running and an agent calls `google_sign_in` with `cancel: true`
- **THEN** the call returns `none_running` and nothing opens

### Requirement: Theme option
`set_options` SHALL accept `theme` (`system`, `dark` or `light`, case and spaces ignored), changing the theme as
Réglages › Apparence does, at once and remembered. Any other value SHALL be refused naming the accepted values.
`get_state` SHALL report `theme`, `themeOptions` and `themeApplied` (`dark` or `light`, what is shown now).

#### Scenario: Agent chooses light
- **WHEN** an agent sets `theme` to `light`
- **THEN** the windows turn light, `get_state` reports `theme: "light"` and `themeApplied: "light"`, and it is kept after a restart

#### Scenario: Unknown theme
- **WHEN** an agent sets `theme` to `sepia`
- **THEN** the call fails naming `theme` and `system, dark, light`, and nothing changes

### Requirement: Microphone option
`set_options` SHALL accept `microphone`: `default` or the id of a capture device, changing the choice as Réglages ›
Écoute does. An unknown id SHALL be refused naming the known devices. `get_state` SHALL report `microphone`,
`microphones` (each with id and name) and `microphoneMissing` (the chosen device is not present).

#### Scenario: Agent picks the headset
- **WHEN** an agent sets `microphone` to the headset's id from `get_state`
- **THEN** the next recording uses the headset, Réglages shows it chosen, and it is kept after a restart

#### Scenario: Unknown device
- **WHEN** an agent sets `microphone` to `usb-42` and no device has that id
- **THEN** the call fails listing the known devices, and the choice does not change

### Requirement: Réglages window reachable by an agent
`set_options` SHALL accept `settings_window` (true opens or activates Réglages, false closes it) and `settings_page`
(`listening`, `answer`, `web`, `appearance` or `updates`), which opens the window on that page. `get_state` SHALL report
`settingsWindowOpen` and `settingsPage`. Events `settings_window_opened`, `settings_window_closed` and
`settings_page_changed` SHALL follow actual changes; a request already satisfied SHALL emit none.

#### Scenario: Agent opens the Web page
- **WHEN** an agent sets `settings_page` to `web`
- **THEN** Réglages opens on Web, `get_state` reports `settingsWindowOpen: true` and `settingsPage: "web"`, and `settings_window_opened` and `settings_page_changed` follow

#### Scenario: Close twice
- **WHEN** an agent sets `settings_window` to false twice
- **THEN** the window closes once and only one `settings_window_closed` event is emitted

### Requirement: Mise en route through the control point
The tool `setup` SHALL take an `action`: `open`, `next`, `back`, `skip`, `finish`, `close`, `play_sample` (the Voix
step's sample) or `retry_microphone`, doing what the window's button does, and return the new setup state. An action
that does not apply SHALL be refused with the reason. `get_state` SHALL report `setup` (open, step, steps, done, and
each step's status); events `setup_step` and `setup_ended` SHALL follow it.

#### Scenario: Agent walks the setup
- **WHEN** an agent calls `setup` with `open`, then `next` three times, then `finish`
- **THEN** each call returns the step shown, `setup_step` events follow, `setup_ended` reports completed, and `get_state` reports `setup.done: true`

#### Scenario: Back on the first step
- **WHEN** an agent calls `setup` with `back` on the Micro step
- **THEN** the call is refused saying it is the first step

### Requirement: Error card in the state
`get_state` SHALL report the error card: `error` (the French title and hint shown), `errorKind` (a stable id such as
`microphone_denied`, `server_unreachable`, `key_refused`), `errorDetail` (the technical text, with no keys) and
`errorActions` (the ids of its buttons). The tool `retry` SHALL do what « Réessayer » does; it SHALL be refused when the
card has no « Réessayer ».

#### Scenario: Agent reads a refused key
- **WHEN** an answer fails with HTTP 401 and an agent reads the state
- **THEN** `errorKind` is `key_refused`, `errorActions` holds `open_server` and `checks`, and `errorDetail` holds the original message without the key

#### Scenario: Retry with nothing to retry
- **WHEN** an agent calls `retry` while no error card is shown
- **THEN** the call is refused saying there is nothing to retry

### Requirement: Crashes reported to an agent
When the crash window opens or a fatal crash report is found at start, an event `crash_reported` SHALL give its time
and one-line summary. `get_state` SHALL report `lastCrash` (time and summary) or none. The tool `get_crash_report` SHALL
return the latest report, with keys and tokens removed, or say there is none.

#### Scenario: Agent reads a crash
- **WHEN** an unexpected error opens the crash window while an agent follows the events
- **THEN** the agent receives `crash_reported`, and `get_crash_report` returns the report without any key

### Requirement: Sample questions for an agent
`get_state` SHALL report `suggestions`: the sample questions the empty conversation shows (empty when it shows none).
An agent SHALL ask one with `ask_text`, with the same result as clicking it.

#### Scenario: Agent sees the samples
- **WHEN** the conversation is empty in Répondre mode with notebooks off
- **THEN** `get_state.suggestions` lists the four samples shown, none about notebooks

### Requirement: About and Nouveautés for an agent
`set_options side_view` SHALL accept `about`, opening Outils on « À propos » as `journal` opens Journal. `get_state`
SHALL report `whatsNew` (the version and its lines while the Nouveautés banner is shown, else none).

#### Scenario: Agent opens À propos
- **WHEN** an agent sets `side_view` to `about`
- **THEN** Outils shows À propos, and `get_state` reports `toolsView: "about"` with the main side bar view unchanged

### Requirement: Scheduled tasks through the control point
An agent SHALL be able to list the tasks (`list_tasks`), create an instruction task (`create_task`), change a task
(`update_task`: name, instruction, schedule, person, on), delete one (`delete_task`, needing `confirm: true`, refused for
the memory check), run one now (`run_task`), and read the recent runs with their results (`get_task_runs`), on the same
code path as the « Tâches » view.

#### Scenario: Agent creates and runs a task
- **WHEN** an agent calls `create_task` with the instruction « Quelle heure est-il à Tokyo ? », daily at 9 h, for nobody,
  then `run_task` with its id
- **THEN** `list_tasks` shows it with its next run at 9 h, and the events show `task_started` then `task_completed` with
  the answer

#### Scenario: Memory check cannot be deleted
- **WHEN** an agent calls `delete_task` with the memory check's id and `confirm: true`
- **THEN** the call is refused, naming the reason, and the task stays

### Requirement: Scheduled tasks setting, state and events
The « Tâches programmées » setting SHALL be the `set_options` option `scheduled_tasks`. `get_state` SHALL report the
setting, the number of tasks, the next due task and time, and the task running if any. Events SHALL report `task_started`,
`task_completed` (with its result) and `task_failed` (with its reason).

#### Scenario: Setting
- **WHEN** an agent calls `set_options` with `scheduled_tasks: false`
- **THEN** `get_state` reports the option off and no task runs

#### Scenario: Run followed by events
- **WHEN** a task runs
- **THEN** the events show `task_started`, then `task_completed` with its result or `task_failed` with its reason

### Requirement: Conversation deletion follows the memory-check rule
`delete_conversation` SHALL be refused, with the reason and time, for a conversation the memory check still needs, and
`delete_all_conversations` SHALL report how many conversations were kept (`kept`).

#### Scenario: Agent deletes a recent conversation
- **WHEN** an agent calls `delete_conversation` with `confirm: true` on a conversation with an exchange from an hour ago
- **THEN** the call is refused with the time it can be deleted, and the conversation stays

### Requirement: Conversation archiving through the control point
`set_options` SHALL accept `archive_conversations` (the window's option, same code path), `get_state` SHALL report
`archiveConversations`, and `list_conversations` SHALL give `archived` for each conversation.

#### Scenario: Agent turns archiving off
- **WHEN** an agent calls `set_options` with `archive_conversations: false`
- **THEN** the option is off and remembered, and `list_conversations` reports no conversation as archived

### Requirement: Conversation emotion through the control point
`set_options` SHALL accept `voice_emotion` (the window's option, on the same code path, belonging to the active person).
`get_state` SHALL report `voiceEmotion` and `emotion`, the current conversation's emotion. An `emotion_changed` event SHALL
be raised when a conversation's emotion changes. Each `get_history` entry SHALL give the `emotion` its answer was spoken with.

#### Scenario: Agent follows the emotion
- **WHEN** an agent asks a sad question with `ask_text` and then calls `get_state`
- **THEN** `emotion` is the emotion the model chose (for example compatissant), and an `emotion_changed` event was raised

#### Scenario: Agent turns the option off
- **WHEN** an agent calls `set_options` with `voice_emotion: false`
- **THEN** the option is off and remembered for the active person, and the next answers carry no emotion

### Requirement: Projects root through the control point
`set_options` SHALL accept `projects_root` as an absolute existing directory, or an empty string to unset it, on the same path as the window setting. `get_state` SHALL report the current root. Invalid paths SHALL be refused without changing the setting.

#### Scenario: Set root
- **WHEN** an agent sets `projects_root` to an existing absolute directory
- **THEN** the setting is remembered and `get_state` reports it

#### Scenario: Invalid root
- **WHEN** an agent sets `projects_root` to a relative or nonexistent path
- **THEN** the call is refused and the previous root remains set

### Requirement: Manage conversation projects through the control point
An agent SHALL be able to list known projects, create a named project for the current conversation and add the current conversation to a known project, using arguments instead of dialogs. These routes SHALL use the same validation, persistence and refusals as the spoken flow.

#### Scenario: Create a project
- **WHEN** an agent creates project « Jardin » with a configured root
- **THEN** the result gives the project identity and location and the current conversation is documented there

#### Scenario: Existing folder
- **WHEN** an agent requests a project whose folder already exists
- **THEN** the call is refused and the folder remains unchanged

### Requirement: Follow conversation projects
`get_state` SHALL report the current conversation's project, if any, and whether a project-name prompt is pending. Events SHALL report project creation, association and save failures with the relevant conversation and project identifiers.

#### Scenario: Follow a project creation
- **WHEN** the user names a project after the assistant's prompt
- **THEN** an agent observing events sees its creation and association, and `get_state` reports the project
