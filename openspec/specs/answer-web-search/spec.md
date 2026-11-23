# answer-web-search Specification

## Purpose
Lets the relay model look up current information on the web while it answers a spoken question, so answers about recent or changing facts are up to date, without slowing down questions that need no search.

## Requirements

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

### Requirement: Gemma decides when a search is needed
When web search is offered, Gemma SHALL decide, right after the question is transcribed and before the opener, whether a correct answer depends on recent or changing information or on a specific product, brand, local business, place or person, replying "NON" (always for a remark that asks nothing) or a short French query, dated when relevant; today's date SHALL be given. The relay model SHALL NOT be asked before the opener. A failed decision SHALL count as no search, with the error in the stats.

#### Scenario: Timeless question
- **WHEN** web search is offered and the question is "Comment volent les avions ?"
- **THEN** Gemma replies "NON", the usual opener and continuation follow, and no tool is offered to the relay model

#### Scenario: Question about current events
- **WHEN** web search is offered and the question is "Quelle est la météo à Montréal aujourd'hui ?" on 18 November 2026
- **THEN** Gemma replies with a query such as "météo Montréal 18 novembre 2026"

#### Scenario: A remark
- **WHEN** web search is offered and the user says « Le temps est beau aujourd'hui. »
- **THEN** Gemma replies "NON" and no search is proposed

#### Scenario: A specific product
- **WHEN** web search is offered and the question is « C'est quoi le réchaud 10 L de la marque Avalon ? »
- **THEN** Gemma replies with a query such as "réchaud 10 L Avalon"

### Requirement: Opener asks the user to confirm the search
When « Recherche automatique » is off and Gemma decides a search is needed, its opener SHALL say that it doesn't have this current information at hand and ask whether the user wants a web search, without giving any fact or answer. The answer SHALL end after the opener, with no continuation and no search. The app SHALL show the proposed query and remember the proposed search (question and query) for 5 minutes, waiting for the reply.

#### Scenario: Confirmation asked
- **WHEN** « Recherche automatique » is off and Gemma decides to search for "Quelle température fait-il à Saguenay aujourd'hui ?"
- **THEN** the user hears something like « Je n'ai pas la météo d'aujourd'hui sous la main. Voulez-vous que je fasse une recherche sur le web ? », no search runs, and the answer shows « Recherche proposée : … — réponds « oui » ou « non » »

### Requirement: Current date given to the relay model
When the relay model answers after a confirmed search, its instructions SHALL state the current local date in French (for example « Nous sommes le mercredi 18 novembre 2026. », with « 1er » for the first of the month), so it can judge how recent the results are. Gemma's search decision SHALL also be given today's date, so its queries can be dated.

#### Scenario: Date in the instructions
- **WHEN** a relay continuation after a confirmed search is requested on 18 November 2026
- **THEN** the model's instructions include « mercredi 18 novembre 2026 »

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

### Requirement: Searches shown to the user
Each search SHALL be shown on its answer before its results are used, for example "🔎 Recherche : météo Montréal aujourd'hui", and a proposed search SHALL be shown as awaiting the user's « oui » or « non ». Queries SHALL NOT be read aloud or added to the answer text, and they SHALL stay on the answer's history entry.

#### Scenario: Search announced
- **WHEN** a confirmed search starts with a query
- **THEN** the query is shown on the message, and the spoken answer does not contain it

### Requirement: Web search stats
The answer's stats SHALL report whether web search was offered (`web_search`), the time Gemma's decision or reply classification took (`search_decision_ms`), the search proposed to the user (`search_pending`), how the reply was understood (`confirm_reply`), the queries run, the total search time in milliseconds, the number of results per search, and any search error.

#### Scenario: Stats after a search
- **WHEN** an answer used one search that returned 5 results in 900 ms
- **THEN** the stats include `web_search` = true, `confirm_reply` = oui, the query, a search time of about 900 ms and 5 results, plus the decision time

### Requirement: Web search option in the UI
When relay is checked, the app SHALL show a "Recherche web" option, on by default and remembered between runs. When relay is unchecked, the option SHALL be hidden and web search SHALL be off.

#### Scenario: Option remembered
- **WHEN** the user unchecks "Recherche web" and restarts the app
- **THEN** the option is still unchecked and no search is decided or proposed

### Requirement: The reply to a proposed search
The app SHALL read the user's next submitted recording as the reply to the search it proposed, for one reply only and for 5 minutes, kept on its own side (no token handed to the user). Common short replies SHALL be recognised directly; Gemma SHALL classify any other reply as yes, no or another question, where a question or a request is another question, "no" needs a clear refusal, and an unclear reply is another question.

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

#### Scenario: A follow-up question is not a refusal
- **WHEN** a weather search is pending and the reply is « Donc est-ce que ta recherche est terminée pour les films au cinéma ? »
- **THEN** it is handled as a new question, not answered with `SEARCH_DECLINED_TEXT`

#### Scenario: Expired or already answered
- **WHEN** a recording is submitted more than 5 minutes after the confirmation question, or after another recording already replied to it
- **THEN** it is handled as a new question

### Requirement: A failed search still gets an answer
If a search fails (LiteLLM or the search provider unreachable, error status, timeout after 8 s, or no results), the app SHALL tell the model the search was unavailable through the tool result and still stream an answer. A failed search SHALL never end the answer with an error or leave it empty.

#### Scenario: Search provider down
- **WHEN** the user confirms a search and the search endpoint returns an error or times out
- **THEN** the model is told the search failed, it answers from its own knowledge, the user hears an answer, and the stats report the search error

### Requirement: Answers grounded in the results
The answer after a search SHALL use only facts found in the results. When the detail asked for (such as showtimes or prices) is not in them, it SHALL say so plainly and suggest where to check, and it SHALL NOT say it found something the results do not show.

#### Scenario: Showtimes missing from the results
- **WHEN** the user asks the Cinéma Opéra's films and showtimes and the results list titles without times
- **THEN** the answer gives the titles found, says the times are not in the results, and invents no time such as « en fin de journée »

### Requirement: Automatic search
When « Recherche automatique » is on and Gemma decides a search is needed, the app SHALL run it at once, without asking. The user SHALL hear `SEARCH_AUTO_TEXT` (default « Je regarde sur le web. ») in place of Gemma's opener. The search SHALL then run, its pages SHALL be read when « Lire les pages web » is on, and the relay model SHALL answer the question from the results. No search SHALL be left pending, and the next recording SHALL be a new question.

#### Scenario: Cinema question answered in one turn
- **WHEN** « Recherche automatique » is on and the user asks « Quels films au cinéma Opéra de Jonquière ce soir ? »
- **THEN** the user hears « Je regarde sur le web. », the search for the cinema runs, and the answer gives the showtimes from the results, with no « oui / non » asked

#### Scenario: Remark
- **WHEN** « Recherche automatique » is on and the user says « Le temps est beau aujourd'hui. »
- **THEN** Gemma replies "NON", no search runs, and the usual opener and continuation follow

#### Scenario: Next recording after an automatic search
- **WHEN** the user says « Oui » right after an answer made with an automatic search
- **THEN** it is handled as a new question, not as the reply to a proposed search

#### Scenario: Stats
- **WHEN** an answer was made with an automatic search
- **THEN** its stats show the search query and that it ran automatically

### Requirement: Automatic search option
When « Recherche web » is shown, Réglages SHALL offer « Recherche automatique » under it, on by default and remembered between runs. It SHALL be enabled only while « Recherche web » is checked. When it is off, a decided search SHALL be proposed and confirmed as before.

#### Scenario: Back to confirmation
- **WHEN** the user unchecks « Recherche automatique » and asks about today's weather
- **THEN** the opener asks whether to search the web and no search runs until the user says « oui »

#### Scenario: Remembered
- **WHEN** the user unchecks « Recherche automatique » and restarts the app
- **THEN** the option is still unchecked
