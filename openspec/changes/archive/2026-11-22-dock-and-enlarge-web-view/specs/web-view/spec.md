## MODIFIED Requirements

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

## ADDED Requirements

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
