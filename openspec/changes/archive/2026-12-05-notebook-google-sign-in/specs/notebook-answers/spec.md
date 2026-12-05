# Spec Delta

## ADDED Requirements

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
« Se connecter à Google » SHALL run the NotebookLM sign-in on this PC, which opens Google's sign-in page in Chrome, and wait at most 5 minutes for it to finish. After a successful sign-in, it SHALL send the new NotebookLM cookies to the proxy's NotebookLM server and read the notebook list again. The banner SHALL show progress while this runs and the outcome when it ends. Cookie values SHALL never be shown, logged or reported.

#### Scenario: Sign-in restores the notebooks
- **WHEN** the user presses « Se connecter à Google », signs in, and the proxy accepts the cookies
- **THEN** the notebook list is read again, the banner disappears, and notebook answers are available

#### Scenario: Sign-in tool missing
- **WHEN** the NotebookLM command-line tool is not installed on this PC
- **THEN** the banner says so and gives the install command, and nothing is sent to the proxy

#### Scenario: Sign-in cancelled or timed out
- **WHEN** the user closes the sign-in window, or 5 minutes pass without a sign-in
- **THEN** the banner says the sign-in did not finish and offers « Se connecter à Google » again

#### Scenario: Proxy refuses the cookies
- **WHEN** the proxy refuses the cookie update because the tool is not allowed for the app's key
- **THEN** the banner says the proxy must allow it for the app's key, and the local sign-in is kept
