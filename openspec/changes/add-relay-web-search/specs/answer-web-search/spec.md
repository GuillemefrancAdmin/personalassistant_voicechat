# Spec Delta

## Purpose

Lets the relay model look up current information on the web while it answers a spoken question, so answers about recent or changing facts are up to date, without slowing down questions that need no search.

## ADDED Requirements

### Requirement: Web search availability
Web search SHALL be offered to the relay model only when all of these hold: the answer uses relay, `WEB_SEARCH_TOOL` is not empty, and the request's `web_search` option is on. In every other case the continuation SHALL be requested exactly as without this capability, with no tool offered.

#### Scenario: Search tool not configured
- **WHEN** relay is on, the `web_search` option is on, and `WEB_SEARCH_TOOL` is empty
- **THEN** the continuation is requested without any tool and the stats report `web_search` = false

#### Scenario: Option turned off
- **WHEN** relay is on, `WEB_SEARCH_TOOL` is set, and the request has `web_search` = false
- **THEN** no tool is offered and the answer streams as a normal relay answer

#### Scenario: Not in relay mode
- **WHEN** an answer is generated without relay (relay unchecked, no transcribed question, or `CONTINUE_MODEL` empty), or in transcribe mode
- **THEN** no web search is offered, whatever the `web_search` option

### Requirement: Gemma decides when a search is needed
When web search is offered, Gemma SHALL decide, right after the question is transcribed and before the opener is requested, whether a correct answer depends on recent or changing information. It SHALL reply either "NON" or a short search query in French, dated when relevant; today's date SHALL be given to it. The relay model SHALL NOT be asked before the opener. If the decision request fails, the answer SHALL continue as if no search were needed, and the error SHALL be reported in the stats.

#### Scenario: Timeless question
- **WHEN** web search is offered and the question is "Comment volent les avions ?"
- **THEN** Gemma replies "NON", the usual opener and continuation follow, and no tool is offered to the relay model

#### Scenario: Question about current events
- **WHEN** web search is offered and the question is "Quelle est la météo à Montréal aujourd'hui ?" on 18 November 2026
- **THEN** Gemma replies with a query such as "météo Montréal 18 novembre 2026"

### Requirement: Opener asks the user to confirm the search
When Gemma decides a search is needed, its opener SHALL say that it doesn't have this current information at hand and ask whether the user wants it to search the web, without giving any fact or answer. The answer SHALL end after the opener, with no continuation and no search, and the stream SHALL carry a confirmation event holding a single-use token and the proposed query. The proposed search SHALL be kept on the server for 5 minutes.

#### Scenario: Confirmation asked
- **WHEN** Gemma decides to search for "Quelle température fait-il à Saguenay aujourd'hui ?"
- **THEN** the user hears something like « Je n'ai pas la météo d'aujourd'hui sous la main. Voulez-vous que je fasse une recherche sur le web ? », no search runs, and the stream ends with a confirmation event carrying the query

### Requirement: The user confirms by voice
The UI SHALL send the confirmation token with the user's next recording. The server SHALL read that recording's transcription as the reply: common short replies (« oui », « ouais », « d'accord », « vas-y », « OK » / « non », « pas besoin », « laisse faire ») SHALL be recognised directly, and other replies SHALL be classified by Gemma as yes, no or another question.

#### Scenario: Confirmed
- **WHEN** the reply to a confirmation question is « Oui, vas-y. »
- **THEN** the user hears `SEARCH_ACCEPTED_TEXT` at once, the proposed search runs, and the relay model answers the original question from its results, without the tool being offered again

#### Scenario: Declined
- **WHEN** the reply is « Non merci. »
- **THEN** the user hears `SEARCH_DECLINED_TEXT` and the answer ends, with no search and no relay model request

#### Scenario: Another question instead
- **WHEN** the reply is « Pourquoi le ciel est bleu ? »
- **THEN** it is handled as a new question, and the proposed search is dropped

#### Scenario: Unknown or expired token
- **WHEN** a recording carries a token that is unknown, already used or older than 5 minutes
- **THEN** it is handled as a new question

### Requirement: Current date given to the relay model
When web search is offered, the relay model's instructions SHALL state the current local date, so it can tell when a question depends on recent information and can write dated queries.

#### Scenario: Date in the instructions
- **WHEN** a relay continuation with web search is requested on 18 November 2026
- **THEN** the model's instructions include that date

### Requirement: Search through the LiteLLM search endpoint
Each `web_search` call SHALL be run by sending its query to the LiteLLM proxy's search endpoint with the search tool named by `WEB_SEARCH_TOOL`, asking for at most `WEB_SEARCH_MAX_RESULTS` results (default 5), with the same API key as the chat requests. The search provider SHALL be configured only in LiteLLM.

#### Scenario: Search performed
- **WHEN** the model calls `web_search` with the query "météo Montréal aujourd'hui"
- **THEN** the app sends that query to LiteLLM's search endpoint for the configured search tool and receives up to `WEB_SEARCH_MAX_RESULTS` results, each with a title, URL and snippet

### Requirement: Results returned to the model and answer streamed
After a confirmed search, the app SHALL give the relay model the results (title, URL, snippet and date when known) as the tool's result, then request the answer and stream it to the user like any relay continuation, keeping the existing continuation rules (no repeat of what was said, end marker removed, no markdown). When no search was confirmed, the continuation SHALL be requested without the tool.

#### Scenario: Answer after a search
- **WHEN** a search returns results
- **THEN** the model's next response is streamed token by token to the user, continuing after Gemma's spoken opener

### Requirement: Search call limit
The app SHALL run at most `WEB_SEARCH_MAX_CALLS` searches per answer (default 2). Once the limit is reached, the model SHALL be asked to answer with what it has, and no tool SHALL be offered for that final request.

#### Scenario: Limit reached
- **WHEN** the model has called `web_search` twice with `WEB_SEARCH_MAX_CALLS` = 2 and calls it a third time
- **THEN** no third search is run and the model is asked for its final answer without tools

### Requirement: Search failure falls back to an answer
If a search fails (LiteLLM or the search provider unreachable, error status, timeout, or no results), the app SHALL tell the model the search was unavailable through the tool result and still stream an answer. A failed search SHALL never end the answer with an error or leave it empty.

#### Scenario: Search provider down
- **WHEN** the model calls `web_search` and the search endpoint returns an error or times out
- **THEN** the model is told the search failed, it answers from its own knowledge, the user hears an answer, and the stats report the search error

#### Scenario: Model does not support tools
- **WHEN** the continuation request with the tool is rejected by the model server
- **THEN** the app retries the continuation once without the tool and streams that answer

### Requirement: Searches shown to the user
Each search SHALL be announced to the UI before its results are used, as a dedicated stream event carrying the query. The UI SHALL show the query on the answer (for example "Recherche : météo Montréal aujourd'hui"), and show a proposed search as awaiting the user's « oui » or « non »; queries SHALL NOT be read aloud or added to the answer text.

#### Scenario: Search announced
- **WHEN** the model calls `web_search` with a query
- **THEN** the UI receives a search event with that query and shows it on the message, and the spoken answer does not contain it

### Requirement: Web search stats
The answer's stats SHALL report whether web search was offered (`web_search`), the time Gemma's decision or reply classification took (`search_decision_ms`), the search proposed to the user (`search_pending`), how the reply was understood (`confirm_reply`), the queries run, the total search time in milliseconds, the number of results per search, and any search error.

#### Scenario: Stats after a search
- **WHEN** an answer used one search that returned 5 results in 900 ms
- **THEN** the stats include `web_search` = true, `confirm_reply` = oui, the query, a search time of about 900 ms and 5 results, plus the decision time

### Requirement: Web search option in the UI
When relay is checked, the UI SHALL show a "Recherche web" option, on by default and remembered in the browser, and SHALL send it with each answer request. When relay is unchecked, the option SHALL be hidden and not sent.

#### Scenario: Option remembered
- **WHEN** the user unchecks "Recherche web" and reloads the page
- **THEN** the option is still unchecked and answer requests carry `web_search` = false
