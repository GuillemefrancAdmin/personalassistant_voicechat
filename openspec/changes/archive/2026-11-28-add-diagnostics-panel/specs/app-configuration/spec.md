# Spec Delta

## MODIFIED Requirements

### Requirement: Models loaded at startup
At startup the app SHALL load, in the background with small requests whose results are discarded: the relay model (when
`CONTINUE_MODEL` is set), then Gemma with text and with a short silent recording, and alongside them Whisper (when it is
configured), the web search (when `WEB_SEARCH_TOOL` is set) and each allowed voice, or the selected voice. The window SHALL be
usable at once, and failures SHALL only be logged. Each step's result SHALL also be kept as the result of a check run, so the
« Vérifications » view can show what startup found without running the checks again.

#### Scenario: Startup
- **WHEN** the app starts with LiteLLM, the relay model, the search tool and Voice Studio available
- **THEN** each step and its duration are written to the app log, and the first question does not pay the model loading

#### Scenario: Service down
- **WHEN** the app starts while Voice Studio is stopped
- **THEN** the voice step is logged as failed, no error banner is shown, and the app stays usable

#### Scenario: Startup result kept
- **WHEN** the user opens the « Vérifications » view after a startup where one step failed
- **THEN** that step is shown as failed with the reason startup recorded, next to its date
