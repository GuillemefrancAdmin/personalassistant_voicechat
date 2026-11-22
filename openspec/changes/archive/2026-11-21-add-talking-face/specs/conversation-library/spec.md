# Spec Delta

## MODIFIED Requirements

### Requirement: Two-pane window
The window SHALL be split into a left pane holding the conversation list and a right pane showing the selected conversation. The right pane SHALL show at its top the record card with its Arrêter button and status line, which stay in place, and under them a scrolling part with a collapsible "Réglages" panel holding the options, then the conversation's entries. The divider between the panes SHALL be movable, and the left pane SHALL keep a width of at least 200 px.

#### Scenario: Window layout
- **WHEN** the app starts
- **THEN** the conversation list is on the left, and the record card and the selected conversation's entries are on the right

#### Scenario: Options folded away
- **WHEN** the user folds "Réglages"
- **THEN** the options are hidden, the entries move up, and the folded state is remembered at the next start

#### Scenario: Record card stays in view
- **WHEN** the user replays an exchange far down a long conversation
- **THEN** that exchange is scrolled into view under the record card, and the record card and its face stay visible at the top
