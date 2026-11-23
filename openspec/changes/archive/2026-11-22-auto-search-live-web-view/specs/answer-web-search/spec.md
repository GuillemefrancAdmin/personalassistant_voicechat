## ADDED Requirements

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

## MODIFIED Requirements

### Requirement: Opener asks the user to confirm the search
When « Recherche automatique » is off and Gemma decides a search is needed, its opener SHALL say that it doesn't have this current information at hand and ask whether the user wants a web search, without giving any fact or answer. The answer SHALL end after the opener, with no continuation and no search. The app SHALL show the proposed query and remember the proposed search (question and query) for 5 minutes, waiting for the reply.

#### Scenario: Confirmation asked
- **WHEN** « Recherche automatique » is off and Gemma decides to search for "Quelle température fait-il à Saguenay aujourd'hui ?"
- **THEN** the user hears something like « Je n'ai pas la météo d'aujourd'hui sous la main. Voulez-vous que je fasse une recherche sur le web ? », no search runs, and the answer shows « Recherche proposée : … — réponds « oui » ou « non » »
