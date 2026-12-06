## MODIFIED Requirements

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

## ADDED Requirements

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
