## MODIFIED Requirements

### Requirement: Two-pane window
The window SHALL have, left to right, a side bar (conversations, with a menu for Assistant, Réglages, Voix reconnues and Outils; a narrow rail when it is hidden), a centre pane with the talking head large and centred and, under it, the round Enregistrer / Écouter button, Arrêter and the status line, and a history pane with the selected conversation's entries, and a right activity bar whose Historique icon shows that pane. Réglages and Outils SHALL open in windows of their own. Clicking an active icon SHALL hide its pane. Both panes SHALL be resizable.

#### Scenario: Window layout
- **WHEN** the app starts for the first time
- **THEN** the side bar shows the conversation list, the talking head is in the centre with the round button under it, and the selected conversation's entries are in the history pane on the right

#### Scenario: Options folded away
- **WHEN** the user hides the side bar
- **THEN** the side bar is hidden and the conversation pane widens, and the side bar's view, open state and width are remembered at the next start

#### Scenario: Record card stays in view
- **WHEN** the user replays an exchange far down a long conversation
- **THEN** that exchange is scrolled into view in the history pane, and the face stays visible in the centre

#### Scenario: Settings in the side bar
- **WHEN** the user clicks Réglages in the side bar menu
- **THEN** the Réglages window opens with every option, the side bar keeps its view, and the conversation pane holds no options

#### Scenario: History hidden
- **WHEN** the user clicks the active Historique icon in the right activity bar
- **THEN** the history pane is hidden, the head stays centred in the wider centre pane, clicking the icon again brings the pane back, and the choice and the pane's width are remembered at the next start

#### Scenario: Round button under the head
- **WHEN** the side bar is open or hidden
- **THEN** the round Enregistrer / Écouter button is shown once, centred under the talking head, and the side bar and the activity bar hold no copy of it
