# web-view Specification

## Purpose
Shows the user, in a small panel of the window, the web page the assistant's headless browser is reading for an answer, live, so they can see what it sees.

## Requirements

### Requirement: Live view of the page being read
While the assistant reads web pages for an answer, the app SHALL show the page in a small panel in the bottom-left corner of the window, about 320 × 200 pixels, above the other content. The panel SHALL show the page's picture, updated live as it loads and settles (at least 2 updates per second while it changes), with its title and site under it. It SHALL appear when the first page starts loading.

#### Scenario: Search reads a cinema page
- **WHEN** an automatic search opens the cinema's page
- **THEN** within a second the bottom-left panel shows the page as it loads, with « Cinéma Opéra — cine.ex » under it

#### Scenario: Named site
- **WHEN** the user says « Va sur example.com »
- **THEN** the panel shows example.com's page while it is read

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
