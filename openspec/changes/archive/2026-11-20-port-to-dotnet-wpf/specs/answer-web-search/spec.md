# Spec Delta

<!-- Base: the answer-web-search capability added by the add-relay-web-search change,
     which must be archived before this change. The desktop app keeps that behaviour;
     these deltas only replace the server/browser wording (form fields, SSE events,
     tokens, browser storage) and drop the tool-loop limit, which the answer flow
     no longer uses. Requirements not listed here carry over unchanged.
     Two requirements are restated (REMOVED + ADDED under a new name) rather than
     MODIFIED, because a MODIFIED block may not drop a scenario the current spec
     still has: "The user confirms by voice" (the confirmation token disappears with
     the browser) and "Search failure falls back to an answer" (its "Model does not
     support tools" scenario belongs to the removed tool loop). Same behaviour, minus
     what the desktop app no longer does. -->

## MODIFIED Requirements

### Requirement: Web search availability
Web search SHALL be offered only when all of these hold: the answer uses relay, `WEB_SEARCH_TOOL` is not empty, and the "Recherche web" option is on. In every other case the answer SHALL be produced exactly as without this capability: no search decision, no confirmation question and no tool offered to the relay model.

#### Scenario: Search tool not configured
- **WHEN** relay is on, the "Recherche web" option is on, and `WEB_SEARCH_TOOL` is empty
- **THEN** the continuation is requested without any tool and the stats report `web_search` = false

#### Scenario: Option turned off
- **WHEN** relay is on, `WEB_SEARCH_TOOL` is set, and the "Recherche web" option is off
- **THEN** no search is decided or offered and the answer streams as a normal relay answer

#### Scenario: Not in relay mode
- **WHEN** an answer is generated without relay (relay unchecked, no transcribed question, or `CONTINUE_MODEL` empty), or in Transcrire mode
- **THEN** no web search is offered, whatever the "Recherche web" option

### Requirement: Opener asks the user to confirm the search
When Gemma decides a search is needed, its opener SHALL say that it doesn't have this current information at hand and ask whether the user wants it to search the web, without giving any fact or answer. The answer SHALL end after the opener, with no continuation and no search. The app SHALL show the proposed query and remember the proposed search (the question and the query) for 5 minutes, waiting for the user's reply.

#### Scenario: Confirmation asked
- **WHEN** Gemma decides to search for "Quelle température fait-il à Saguenay aujourd'hui ?"
- **THEN** the user hears something like « Je n'ai pas la météo d'aujourd'hui sous la main. Voulez-vous que je fasse une recherche sur le web ? », no search runs, and the answer shows « Recherche proposée : … — réponds « oui » ou « non » »

### Requirement: Current date given to the relay model
When the relay model answers after a confirmed search, its instructions SHALL state the current local date in French (for example « Nous sommes le mercredi 18 novembre 2026. », with « 1er » for the first of the month), so it can judge how recent the results are. Gemma's search decision SHALL also be given today's date, so its queries can be dated.

#### Scenario: Date in the instructions
- **WHEN** a relay continuation after a confirmed search is requested on 18 November 2026
- **THEN** the model's instructions include « mercredi 18 novembre 2026 »

### Requirement: Searches shown to the user
Each search SHALL be shown on its answer before its results are used, for example "🔎 Recherche : météo Montréal aujourd'hui", and a proposed search SHALL be shown as awaiting the user's « oui » or « non ». Queries SHALL NOT be read aloud or added to the answer text, and they SHALL stay on the answer's history entry.

#### Scenario: Search announced
- **WHEN** a confirmed search starts with a query
- **THEN** the query is shown on the message, and the spoken answer does not contain it

### Requirement: Web search option in the UI
When relay is checked, the app SHALL show a "Recherche web" option, on by default and remembered between runs. When relay is unchecked, the option SHALL be hidden and web search SHALL be off.

#### Scenario: Option remembered
- **WHEN** the user unchecks "Recherche web" and restarts the app
- **THEN** the option is still unchecked and no search is decided or proposed

## ADDED Requirements

### Requirement: The reply to a proposed search
The app SHALL read the user's next submitted recording, in push-to-record or hands-free mode, as the reply to the search it proposed, and a proposed search SHALL be used for one reply only. The app SHALL keep the proposed search on its own side for 5 minutes — no token is handed to the user. Common short replies SHALL be recognised directly, and any other reply SHALL be classified by Gemma as yes, no or another question.

#### Scenario: Short replies recognised directly
- **WHEN** the reply is « oui », « ouais », « d'accord », « vas-y » or « OK » — or, to decline, « non », « pas besoin », « laisse faire »
- **THEN** it is taken as yes or no without asking Gemma

#### Scenario: Confirmed
- **WHEN** the reply to a confirmation question is « Oui, vas-y. »
- **THEN** the user hears `SEARCH_ACCEPTED_TEXT` at once, the proposed search runs, and the relay model answers the original question from its results, without a tool being offered to it

#### Scenario: Declined
- **WHEN** the reply is « Non merci. »
- **THEN** the user hears `SEARCH_DECLINED_TEXT` and the answer ends, with no search and no relay model request

#### Scenario: Another question instead
- **WHEN** the reply is « Pourquoi le ciel est bleu ? »
- **THEN** it is handled as a new question, and the proposed search is dropped

#### Scenario: Expired or already answered
- **WHEN** a recording is submitted more than 5 minutes after the confirmation question, or after another recording already replied to it
- **THEN** it is handled as a new question

### Requirement: A failed search still gets an answer
If a search fails (LiteLLM or the search provider unreachable, error status, timeout after 8 s, or no results), the app SHALL tell the model the search was unavailable through the tool result and still stream an answer. A failed search SHALL never end the answer with an error or leave it empty.

#### Scenario: Search provider down
- **WHEN** the user confirms a search and the search endpoint returns an error or times out
- **THEN** the model is told the search failed, it answers from its own knowledge, the user hears an answer, and the stats report the search error

## REMOVED Requirements

### Requirement: Search call limit
**Reason**: Since the voice-confirmation revision, the relay model is never offered the `web_search` tool: a search runs only after the user confirms it, once, with the query Gemma proposed. The tool loop that this limit governed is dead code in `server.py` and is not ported. The "Model does not support tools" scenario of "Search failure falls back to an answer" goes with it.
**Migration**: `WEB_SEARCH_MAX_CALLS` is still read and validated, so existing `.env` files keep working, but it has no effect. A model-driven search loop would come back as its own change.

### Requirement: The user confirms by voice
**Reason**: this is the browser protocol — the UI sends a single-use confirmation token with the next recording and the server matches it. The desktop app has no token and no upload form: `MainViewModel` holds the proposed search itself (`_pendingSearch`, 5-minute expiry, consumed by exactly one recording) and reads the next recording, push-to-record or hands-free, as the reply. The reply classification itself is unchanged.
**Migration**: restated above as "The reply to a proposed search", which keeps the three reply scenarios and replaces "Unknown or expired token" with "Expired or already answered" (the pending search timed out, or one recording already answered it). The archive refuses to drop a scenario from a MODIFIED block, hence remove-and-restate instead of modify.

### Requirement: Search failure falls back to an answer
**Reason**: its second scenario, "Model does not support tools", belongs to the tool loop the removed "Search call limit" governed — it needs a continuation request that *offers* `web_search` to the relay model, which the desktop app never does (a confirmed search runs in the app and its results are handed to the model). No retry-without-the-tool path exists in the .NET answer flow.
**Migration**: restated above as "A failed search still gets an answer" with the one surviving scenario; the 8 s search timeout, which was implicit in the old text, is now stated.
