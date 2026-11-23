## Why

The assistant asks « Voulez-vous que je fasse une recherche sur le web ? » and waits for « oui » before it looks anything up. That extra turn is slow and error-prone: in the last session the « Oui » was answered about the UGC Opéra in Paris, and the next turn (« à Jonquière ») lost the question. The user wants the web consulted automatically when it is needed. They also want to see what the browser is showing while it reads pages, instead of only reading « 🌐 Page lue » lines afterwards.

## What Changes

- New option **« Recherche automatique »** under « Recherche web », on by default and remembered. When Gemma decides a search is needed, the app runs it at once: it says `SEARCH_AUTO_TEXT` (default « Je regarde sur le web. »), then searches, reads pages if « Lire les pages web » is on, and answers the question from the results. There is no confirmation question and no pending search.
- With the option off, the current flow is unchanged: the app proposes the search and waits for « oui / non ». The confirmation path stays as a user-selectable alternative.
- New **web view**: a small panel in the bottom-left corner of the window shows the page the headless browser is reading, live, with its title and site.
  - It appears when browsing starts and follows the page most recently opened (a followed link replaces its start page).
  - It keeps the last page in view until the next question, and a × closes it for this answer.
  - It is shown only while « Afficher la page web » is on (on by default, remembered).
  - Frames stay in memory only: nothing is saved to disk or history.
- **Local control**:
  - New `set_options` options `auto_search` and `show_web_view`.
  - New tools `hide_web_view` (the × button) and `get_web_view` (the current frame as an image, with title and address).
  - `get_state` reports both options and the view (visible, title, url).
  - New events `web_view_shown` and `web_view_hidden`.
- **Stats**: an answer's stats show that its search ran automatically.

## Capabilities

### New Capabilities
- `web-view`: the live panel that shows the page being read: when it appears, what it follows, how it is closed, its option, and that frames are never stored.

### Modified Capabilities
- `answer-web-search`:
  - With « Recherche automatique » on, a decided search runs at once without a confirmation question. The confirmation and reply requirements apply only when it is off.
  - New option requirement for « Recherche automatique ».
- `local-control`:
  - The options `auto_search` and `show_web_view`.
  - The tools `hide_web_view` and `get_web_view`.
  - The web view in `get_state` and its events.

## Impact

- **Core**:
  - `AnswerPipeline`: the automatic search path, reusing the confirmed-search path, and a new `PageFrame` pipeline event.
  - `AnswerRequest.AutoSearch`.
  - `AppSettings.SearchAutoText`.
  - `UserPreferences`: `AutoSearch` and `ShowWebView`.
  - `IBrowseSession`: an optional frame callback.
  - `BrowsePlanner`: forwards frames.
  - `AnswerStats.SearchAuto`.
- **Browser**: `PlaywrightPageBrowser` streams frames with the Chromium screencast (CDP `Page.startScreencast`), so the view is live without extra screenshots. It falls back to a screenshot after each load.
- **App**:
  - `MainViewModel`: options, `WebView` state, frame throttling, and the `HideWebView` command.
  - `MainWindow.xaml`: the bottom-left overlay and two checkboxes.
  - The control adapter and `ControlCoverage`.
- **Control**: `ControlTools` (two options, two tools, events) and `Contracts`.
- **Tests and tools**: Core tests and `tools/answer-eval`, with automatic-search cases.
- **Docs**: README and `.env.example`.
- **Dependencies**: none new. Microsoft.Playwright already exposes CDP sessions.
