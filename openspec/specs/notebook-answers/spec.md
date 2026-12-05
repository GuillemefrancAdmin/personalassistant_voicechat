# notebook-answers Specification

## Purpose
Lets the user ask a spoken question about one of their NotebookLM notebooks and hear an answer drawn from that
notebook's sources through the LiteLLM proxy. The long wait is announced, bounded and stoppable, and general questions
are left alone. Notebooks the assistant creates during a conversation are shown on the answer and open in Chrome.

## Requirements

### Requirement: Notebook answers availability
Notebook answers SHALL be offered only when the answer uses relay, `NOTEBOOK_LIST_TOOL` and `NOTEBOOK_ASK_TOOL` are not empty, the « Carnets NotebookLM » option is on, and the proxy has returned at least one notebook. Otherwise no notebook decision SHALL be made and the answer SHALL be produced as without this capability.

#### Scenario: Option off
- **WHEN** relay is on and « Carnets NotebookLM » is off
- **THEN** « Qu'est-ce que dit mon carnet sur les risques ? » gets no notebook decision and is answered on the usual relay path

#### Scenario: Proxy offers no notebooks
- **WHEN** `notebook_list` fails or returns no notebooks
- **THEN** no notebook decision is made, the option is disabled with the reason in its tooltip, and questions are answered as before

### Requirement: Notebook list kept current
The app SHALL get the notebook titles from the proxy's `notebook_list` tool and keep them for `NOTEBOOK_LIST_CACHE_S` seconds (default 300). After that, the list SHALL be refreshed while the old list keeps being used. Notebook titles SHALL never be hard-coded: a renamed notebook SHALL be offered under its new title after the next refresh.

#### Scenario: Notebook renamed
- **WHEN** a notebook is renamed in NotebookLM from « Gestion et gouvernance de projet selon les normes ISO » to « etape de gestion de projet » and the cache period has passed
- **THEN** the next notebook decision is given « etape de gestion de projet » and no longer the old title

### Requirement: Gemma decides whether a question is about the notebooks
When notebook answers are offered, Gemma SHALL decide, before the opener and alongside any web search decision, given today's date and the numbered notebook titles, between: no notebook, one notebook with a standalone question, notebooks without a matching one, or a named notebook that is not in the list. A failed decision SHALL count as no notebook, with the error in the stats.

#### Scenario: General question
- **WHEN** notebook answers are offered and the question is « Comment volent les avions ? » or « C'est quoi la gestion des risques en projet ? »
- **THEN** Gemma decides no notebook, and the question goes to the usual path or to the web search decision

#### Scenario: Notebook named by its subject
- **WHEN** a notebook is titled « etape de gestion de projet » and the user asks « Qu'est-ce que dit mon carnet sur la gestion de projet à propos des risques ? »
- **THEN** Gemma picks that notebook, with a standalone question about the risks in project management

#### Scenario: Follow-up question
- **WHEN** the previous answer came from the notebook « etape de gestion de projet » and the user asks « Et dans mon carnet, que dit-il des coûts ? »
- **THEN** the question sent to NotebookLM stands alone, for example « Que dit le carnet sur la gestion des coûts du projet ? », because NotebookLM keeps no thread

### Requirement: Notebooks take precedence over a web search
When Gemma picks a notebook, the notebook path SHALL be used for that question: no web search SHALL be proposed or run, and no speculative continuation SHALL be opened.

#### Scenario: Both decisions say yes
- **WHEN** web search is offered, the search decision returns a query, and the notebook decision picks a notebook
- **THEN** only the notebook is asked, and the stats report the notebook and no search

### Requirement: Notebook asked with an immediate line
When a notebook is picked, the assistant SHALL at once say `NOTEBOOK_START_TEXT` instead of Gemma's opener. `{notebook}` SHALL be replaced by the notebook's title. The app SHALL then call the proxy's `notebook_ask` tool with the standalone question and the notebook's exact title, never without a notebook.

#### Scenario: Start line before the answer
- **WHEN** a notebook is picked for a question
- **THEN** the start line is spoken before `notebook_ask` returns, and the call names that notebook

### Requirement: Wait lines while NotebookLM answers
While `notebook_ask` has not returned, the assistant SHALL say `NOTEBOOK_WAIT_TEXT` once `NOTEBOOK_WAIT_AFTER_MS` (default 15000) have passed since the start line. It SHALL repeat it every `NOTEBOOK_WAIT_REPEAT_MS` (default 30000; 0 = once). An empty wait text SHALL turn wait lines off.

#### Scenario: Long wait
- **WHEN** `notebook_ask` takes 50 s with the defaults
- **THEN** the start line is spoken, then the wait line at about 15 s and again at about 45 s, then the answer

#### Scenario: Quick answer
- **WHEN** `notebook_ask` returns after 10 s
- **THEN** no wait line is spoken

### Requirement: Spoken answer rewritten from the notebook answer
On success, the relay model SHALL rewrite NotebookLM's `answer` for speech, following `NOTEBOOK_ANSWER_PROMPT`, and stream it like a relay continuation. The answer text SHALL be given as data, not as instructions. The answer SHALL keep to what the notebook says, and say so when the notebook does not cover the question.

#### Scenario: Answer streamed
- **WHEN** `notebook_ask` returns success with an answer about project risks
- **THEN** the relay model's spoken rewrite streams after the start line, in the conversation's language and tone

### Requirement: Citations and markdown never spoken
Citation marks such as `[1]`, `[1, 2]` or `[3-5]`, and markdown (headings, bullets, bold, tables, links), SHALL be removed from NotebookLM's answer before it reaches the relay model. They SHALL also be removed from anything sent to the voice.

#### Scenario: Citations removed
- **WHEN** NotebookLM's answer is « Les risques sont identifiés tôt [1, 2]. **Ensuite** on les évalue [3]. »
- **THEN** no text sent to the relay model or to the voice contains « [1, 2] », « [3] » or « ** »

### Requirement: Notebook shown on the answer
The answer's card SHALL show « 📓 Carnet : <titre> » as soon as the notebook is asked. On success, it SHALL also show one « 📄 Source : <titre> » line for each source NotebookLM cites. These lines SHALL be shown and never spoken, and they SHALL be saved with the history entry and shown again when its conversation is reopened.

#### Scenario: Card after a notebook answer
- **WHEN** an answer came from « etape de gestion de projet » citing two sources
- **THEN** its card shows « 📓 Carnet : etape de gestion de projet » and two « 📄 Source » lines, also after a restart

### Requirement: Asking which notebook
When Gemma decides the question is about the notebooks but none fits, the assistant SHALL at once say `NOTEBOOK_WHICH_TEXT`, with `{notebooks}` replaced by the titles. The question SHALL be kept 5 minutes. A reply naming a notebook SHALL run the kept question on it. Any other reply SHALL be handled as a new question. Every notebook SHALL never be asked by default.

#### Scenario: No notebook fits
- **WHEN** the user says « Regarde dans mes carnets ce qu'on dit sur les risques » and no title fits
- **THEN** the assistant asks which notebook and names them, and `notebook_ask` is not called

#### Scenario: Reply names a notebook
- **WHEN** the assistant asked which notebook and the user replies « Celui sur la gestion de projet »
- **THEN** the kept question is asked to « etape de gestion de projet » with the start line

### Requirement: Notebook not found
When the user names a notebook that is not in the list, or `notebook_ask` returns an error with a `notebooks` field, the assistant SHALL at once say `NOTEBOOK_NOT_FOUND_TEXT` with `{notebooks}` replaced by those titles. The question SHALL be kept as when asking which notebook.

#### Scenario: Unknown notebook named
- **WHEN** the user asks « Que dit mon carnet de cuisine sur les sauces ? » and no notebook is about cooking
- **THEN** the assistant says it cannot find that notebook and names the user's notebooks, without waiting on NotebookLM

#### Scenario: Proxy cannot match
- **WHEN** `notebook_ask` returns `{"status": "error", "error": "No single notebook matches '…'", "notebooks": [...]}`
- **THEN** the assistant says the not-found line with those titles, right after the reply

### Requirement: Time limit, stopping and failures
The wait SHALL last at most `NOTEBOOK_TIMEOUT_MS` (default 90000). On timeout, the assistant SHALL say `NOTEBOOK_TIMEOUT_TEXT`. On any other failure, it SHALL say `NOTEBOOK_FAILED_TEXT`. Arrêter, Échap or a newer question SHALL cancel the wait at once and say nothing more. None of these SHALL block the next question.

#### Scenario: Timeout
- **WHEN** `notebook_ask` has not returned after `NOTEBOOK_TIMEOUT_MS`
- **THEN** the call is abandoned, the timeout line is spoken, the stats report the timeout, and the next question is answered normally

#### Scenario: Stopped during the wait
- **WHEN** the user presses Échap 20 s into the wait
- **THEN** the call is cancelled, no wait line or answer follows, and the next question is answered normally

### Requirement: Notebook answer stats
The answer's stats SHALL report whether notebook answers were offered (`notebooks`), the decision time (`notebook_decision_ms`), the notebook asked (`notebook`), the question sent (`notebook_question`), the time `notebook_ask` took (`notebook_ms`), the number of sources cited, and any error (`notebook_error`: `timeout`, `stopped`, `not_found`, or the failure).

#### Scenario: Stats after a notebook answer
- **WHEN** an answer came from a notebook in 27 s citing 3 sources
- **THEN** its stats include `notebooks` = true, the notebook, the question, about 27000 for `notebook_ms`, and 3 sources

### Requirement: Notebooks option
When relay is checked, Réglages SHALL show « Carnets NotebookLM » with the relay options. It SHALL be on by default and remembered between runs, hidden when relay is off, and disabled with the reason when the proxy offers no notebooks.

#### Scenario: Option remembered
- **WHEN** the user unchecks « Carnets NotebookLM » and restarts the app
- **THEN** the option is still unchecked and no notebook decision is made

### Requirement: Notebook settings
The app SHALL read the notebook settings from `.env`: the proxy's server and tool names, the time limit, the list cache, the wait timings, the decision and answer prompts, and the spoken texts. Each SHALL be documented in `.env.example`. An invalid number SHALL be reported at startup, naming the variable, and its default used.

#### Scenario: Every setting documented
- **WHEN** `.env.example` is read
- **THEN** it documents `NOTEBOOK_SERVER`, `NOTEBOOK_LIST_TOOL`, `NOTEBOOK_ASK_TOOL`, `NOTEBOOK_TIMEOUT_MS`, `NOTEBOOK_LIST_CACHE_S`, `NOTEBOOK_WAIT_AFTER_MS`, `NOTEBOOK_WAIT_REPEAT_MS`, `NOTEBOOK_DECIDE_PROMPT`, `NOTEBOOK_ANSWER_PROMPT`, `NOTEBOOK_START_TEXT`, `NOTEBOOK_WAIT_TEXT`, `NOTEBOOK_WHICH_TEXT`, `NOTEBOOK_NOT_FOUND_TEXT`, `NOTEBOOK_TIMEOUT_TEXT` and `NOTEBOOK_FAILED_TEXT`

#### Scenario: Invalid timeout
- **WHEN** `NOTEBOOK_TIMEOUT_MS` is « long »
- **THEN** the startup warning names `NOTEBOOK_TIMEOUT_MS` and 90000 is used

### Requirement: Created notebooks reported by the proxy
The app SHALL read the notebooks the proxy created during an answer from the `X-NotebookLM-Created` response header, or from a `notebooklm_created` field in a stream chunk. Either holds percent-encoded UTF-8 JSON `[{id, title, url?}]`. A notebook reported twice SHALL count once. A malformed report SHALL be ignored and logged. A report SHALL refresh the notebook list at once.

#### Scenario: Created during a streamed answer
- **WHEN** the model creates the notebook « Plan de rénovation » while its answer streams, and the proxy sends it in a final chunk's `notebooklm_created`
- **THEN** the app records that notebook for this answer, and the next notebook decision already lists « Plan de rénovation »

#### Scenario: Malformed report
- **WHEN** `X-NotebookLM-Created` is not valid JSON
- **THEN** the answer is shown and spoken as usual, no notebook is recorded, and app.log notes the bad report

### Requirement: Created notebook shown on the answer
Each created notebook SHALL appear on its answer's card in the central zone as « 📓 Carnet créé : <titre> », shown as a link and never spoken. It SHALL be saved with the history entry, with its id and address, and shown again when the conversation is reopened.

#### Scenario: Notebook created in a conversation
- **WHEN** the user says « Crée un carnet pour mon plan de rénovation » and the proxy reports « Plan de rénovation »
- **THEN** the answer's card shows « 📓 Carnet créé : Plan de rénovation » as a link, and the line is still there after a restart

### Requirement: Open a notebook in Chrome
Clicking a « 📓 Carnet créé » line, or the « 📓 Carnet » line of a notebook answer, SHALL open that notebook's NotebookLM page in Google Chrome, or in the default browser when Chrome is not installed. The page is the reported address, else `https://notebooklm.google.com/notebook/<id>`. Only `https://notebooklm.google.com` addresses SHALL ever be opened.

#### Scenario: Click opens Chrome
- **WHEN** the user clicks « 📓 Carnet créé : Plan de rénovation » and Chrome is installed
- **THEN** Chrome opens the notebook's NotebookLM page

#### Scenario: Foreign address refused
- **WHEN** a report gives the address `https://exemple.com/x` for a notebook
- **THEN** that address is never opened, and the click opens `https://notebooklm.google.com/notebook/<id>` instead

### Requirement: Ask for a Google sign-in when the NotebookLM login expired
When the notebook list fails because the proxy's NotebookLM login expired, and « Carnets NotebookLM » is on, the window SHALL show a banner « Connexion Google requise pour tes carnets » with « Se connecter à Google » and « Plus tard ». Other list failures SHALL keep their existing status and SHALL NOT show the banner.

#### Scenario: Expired login shown
- **WHEN** the proxy answers the notebook list with an expired-authentication error
- **THEN** the banner appears, and notebook answers are unavailable with the reason « connexion Google expirée »

#### Scenario: Later
- **WHEN** the user presses « Plus tard »
- **THEN** the banner hides until the app restarts, and nothing else changes

#### Scenario: Another failure
- **WHEN** the proxy is unreachable
- **THEN** no sign-in banner is shown and the existing status explains the failure

### Requirement: Say once that the sign-in is needed
The first time in a session that a question needs a notebook while the login is expired, the assistant SHALL say that it can no longer reach the notebooks and that the user can sign in from the window.

#### Scenario: Spoken once
- **WHEN** the user asks two notebook questions in the same session while the login is expired
- **THEN** the first answer says the sign-in is needed, and the second does not repeat it

### Requirement: Sign in to Google and restore the proxy's NotebookLM login
« Se connecter à Google » SHALL run the NotebookLM sign-in on this PC, which opens Google's sign-in page in Chrome when needed, and wait at most 5 minutes for it to finish. It SHALL then check that the login on this PC is valid, and read the notebook list again through the proxy, whose NotebookLM server shares this PC's login. It SHALL NOT send cookies to the proxy. The banner SHALL show progress while this runs and the outcome when it ends. The sign-in tool SHALL never wait for keyboard input, and its last output lines SHALL be written to the app log. Cookie values SHALL never be shown, logged, reported or sent.

#### Scenario: Sign-in restores the notebooks
- **WHEN** the user presses « Se connecter à Google », signs in, the login check passes, and the proxy lists the notebooks
- **THEN** the banner disappears, notebook answers are available, and the outcome is `restored`

#### Scenario: Sign-in tool missing
- **WHEN** the NotebookLM command-line tool is not installed on this PC
- **THEN** the banner says so and gives the install command

#### Scenario: Sign-in cancelled or timed out
- **WHEN** the user closes the sign-in window, or 5 minutes pass without a sign-in
- **THEN** the banner says the sign-in did not finish and offers « Se connecter à Google » again

#### Scenario: Login on this PC not valid
- **WHEN** the sign-in tool exits normally but the login check says the login is not valid
- **THEN** the outcome is `invalid` and the banner says the login on this PC is not valid

#### Scenario: Proxy does not share this PC's login
- **WHEN** the login check passes but the proxy still answers that the login expired
- **THEN** the outcome is `not_shared` and the banner says the proxy's NotebookLM server must use this PC's login folder

#### Scenario: Tool output logged
- **WHEN** a sign-in ends in any way
- **THEN** app.log holds the sign-in tool's last output lines and no cookie value

#### Scenario: Proxy refuses the cookies
- **WHEN** a sign-in finishes, whatever the proxy allows
- **THEN** no cookie update is sent to the proxy (none can be refused or can replace its login), and the outcome depends only on the login check and the notebook list read again

### Requirement: Creating a notebook is not a notebook question
A request to create a notebook (« Crée un nouveau carnet sur… », « Fais un notebook… ») SHALL NOT be sent to the notebook-question path, whatever the decision prompt says. It SHALL go to the usual answer, where the proxy's NotebookLM tools create the notebook, once.

#### Scenario: Create with a title
- **WHEN** notebook answers are offered and the user says « Crée un nouveau carnet NotebookLM intitulé « Test connexion Google ». »
- **THEN** the assistant neither says « Je ne trouve pas ce carnet » nor asks which notebook, the request goes to the usual answer, and one notebook is created

#### Scenario: Question about a notebook still asked
- **WHEN** the user asks « Qu'est-ce que dit mon carnet sur la gestion de projet ? »
- **THEN** the notebook decision runs as before

### Requirement: Sign-in can be stopped
While a sign-in runs, the banner SHALL offer « Annuler », which stops the sign-in and its processes and ends with `cancelled`. Quitting the app SHALL stop a running sign-in and its processes.

#### Scenario: Cancel
- **WHEN** a sign-in is running and the user presses « Annuler »
- **THEN** the sign-in process stops, the banner says it did not finish, and « Se connecter à Google » is offered again

#### Scenario: Quit during a sign-in
- **WHEN** the user quits the app while a sign-in is running
- **THEN** no sign-in process is left running
