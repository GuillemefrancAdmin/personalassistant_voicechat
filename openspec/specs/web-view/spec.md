# web-view Specification

## Purpose
Shows the user, in a small panel of the window, the web page the assistant's headless browser is reading for an answer, live, so they can see what it sees.

## Requirements

### Requirement: Live view of the page being read
While the assistant reads web pages for an answer, the app SHALL show the page at the bottom-right: docked under the chat messages of the right pane (the messages get shorter), or floating in the bottom-right corner (about 320 × 200) while that pane is hidden. The panel SHALL show the page's picture, updated live (at least 2 updates per second while it changes), with its title and site under it. It SHALL appear when the first page starts loading.

#### Scenario: Search reads a cinema page
- **WHEN** an automatic search opens the cinema's page while the right pane is open
- **THEN** within a second the page shows at the bottom of the right pane, under the shortened chat messages, with « Cinéma Opéra — cine.ex » under it

#### Scenario: Named site
- **WHEN** the user says « Va sur example.com »
- **THEN** the panel shows example.com's page while it is read

#### Scenario: Right pane hidden
- **WHEN** a page is read while the right pane is hidden
- **THEN** the panel floats in the bottom-right corner of the window

### Requirement: The view follows the latest page
When several pages are read for one answer, the panel SHALL show the page that started loading most recently, including a followed link. A page that fails SHALL NOT replace the one shown. If no page loads at all, the panel SHALL say why, for example « Page refusée (HTTP 403) ».

#### Scenario: Link followed
- **WHEN** the browser follows the « Horaires » link from the cinema's home page
- **THEN** the panel switches to the showtimes page

#### Scenario: Blocked page
- **WHEN** one of two result pages answers HTTP 403
- **THEN** the panel keeps showing the other page

### Requirement: Closing the view
The panel SHALL stay on the last page shown after browsing ends, until the next question starts or the user closes it with its × button. Closing it SHALL hide it for the current answer only: the next browsing shows it again. Starting a new question SHALL hide it.

#### Scenario: Close during browsing
- **WHEN** the user clicks × while pages are still being read
- **THEN** the panel disappears and stays hidden until the next answer that browses

#### Scenario: Next question
- **WHEN** the user asks another question after an answer that browsed
- **THEN** the panel disappears when the new question starts

### Requirement: Web view option
Réglages SHALL offer « Afficher la page web » under « Lire les pages web », on by default and remembered between runs, enabled only when browsing is available. When it is off, the panel SHALL never be shown and browsing SHALL work the same.

#### Scenario: Option off
- **WHEN** the user unchecks « Afficher la page web » and restarts
- **THEN** it is still unchecked, and pages are read without the panel appearing

### Requirement: Frames are never stored
The pictures shown in the panel SHALL be kept in memory only, for the page being shown. They SHALL NOT be saved to disk, to the history or to a conversation, and they SHALL be dropped when the panel hides.

#### Scenario: After an answer
- **WHEN** an answer that browsed is saved and the app is restarted
- **THEN** its history shows the « Page lue » lines and no page picture

### Requirement: Resize the docked view
A divider between the chat messages and the docked web view SHALL set the view's height, at least 140 pixels, with the messages keeping at least 120 pixels. The height SHALL be remembered between runs.

#### Scenario: Taller view
- **WHEN** the user drags the divider up and restarts the app
- **THEN** the next docked web view has the taller height

### Requirement: Enlarge the view to the window
A ⛶ button on the panel SHALL enlarge the web view to fill the window, over everything else, with a sharp picture of the page at its full size. The same button SHALL put it back where it was. It SHALL go back to its place whenever the panel hides (×, next question, option off).

#### Scenario: Read the page in full
- **WHEN** the user clicks ⛶ while the panel shows a page
- **THEN** the page fills the window and can be read, and clicking the button again puts it back under the chat messages

#### Scenario: Next question
- **WHEN** the view fills the window and the user asks another question
- **THEN** the view hides and the next page shows docked again
