# Spec Delta

## MODIFIED Requirements

### Requirement: Active configuration shown
The Serveur view of the side bar SHALL show the LiteLLM URL, the model, the continuation model, the web search tool (or that web search is off), and the Voice Studio URL in use. It SHALL never show API keys.

#### Scenario: Keys hidden
- **WHEN** the user opens the Serveur view with `LITELLM_API_KEY` set
- **THEN** the key's value is not displayed
