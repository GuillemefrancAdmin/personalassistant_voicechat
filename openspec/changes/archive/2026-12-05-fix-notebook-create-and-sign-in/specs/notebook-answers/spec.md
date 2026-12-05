# Spec Delta

## ADDED Requirements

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

## MODIFIED Requirements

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
