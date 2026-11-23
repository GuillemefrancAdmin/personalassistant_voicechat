## 1. Automatic search

- [x] 1.1 Add the user preference `AutoSearch` (default true), the setting `SEARCH_AUTO_TEXT` (« Je regarde sur le web. »), `AnswerRequest.AutoSearch` and `AnswerStats.SearchAuto`.
- [x] 1.2 In `AnswerPipeline`, when `AutoSearch` is on and Gemma gives a query (and no named site), run the search at once:
  - Say `SEARCH_AUTO_TEXT` instead of the opener.
  - Browse when « Lire les pages web » is on.
  - Answer from the results.
  - Leave no pending search.
- [x] 1.3 Show « recherche automatique » in `StatsPresenter`. Show the search line as run, not proposed, in the answer and the history.
- [x] 1.4 Core tests:
  - Automatic search runs without `SearchProposed`.
  - A remark runs no search.
  - With the option off, the search is proposed as before.
  - A « oui » after an automatic search is a new question.
  - A named site still opens directly.

## 2. Live frames from the browser

- [x] 2.1 Core:
  - Records `PageFrame(Uri, byte[] Jpeg)`.
  - `PageReadOptions.OnFrame`.
  - The `BrowseEvent`s `PageLoading` and `PageFrame`.
  - Pipeline events `PageLoading` and `PageFrame`.
  - `AnswerRequest.WebView` sets `OnFrame`.
- [x] 2.2 `BrowsePlanner`: emit `PageLoading` at each read start, and forward frames to the channel only when frames are asked for.
- [x] 2.3 `PlaywrightPageBrowser`:
  - Run a CDP screencast for each page (JPEG q50, 640 × 400, at most 5 frames/s, each frame acknowledged), started before navigation and stopped when the read ends.
  - Fall back to screenshots if CDP fails.
- [x] 2.4 Tests:
  - Planner and pipeline forward frames and `PageLoading` with `FakePageBrowser`, and emit no frames when the view is off.
  - A real-Edge test receives at least one frame for a local `data:` page, gated like the existing browser test.

## 3. Web view panel

- [x] 3.1 `MainViewModel`:
  - The `ShowWebView` preference (default true) and the « Recherche automatique » / « Afficher la page web » properties.
  - `WebView` state (visible, title, site, url, image) that follows the latest `PageLoading` and ignores frames from other pages.
  - A failed page keeps the previous picture, or shows its reason.
  - JPEG decoded off the UI thread and frozen, at most 5 UI updates/s.
  - Hidden at the next question.
  - `HideWebViewCommand` hides it for this answer only.
- [x] 3.2 `MainWindow.xaml`:
  - The bottom-left overlay (320 × 200, caption « title — site », × button) over all columns, clear of the activity bar.
  - Checkboxes « Recherche automatique » (under Recherche web) and « Afficher la page web » (under Lire les pages web), with their enabled states.
- [x] 3.3 Never save frames: check that the history, conversations and `SavedEntry` are unchanged.

## 4. Local control

- [x] 4.1 `Contracts`: state gets `AutoSearch`, `ShowWebView` and `WebView {Visible, Title, Url}`; options get `AutoSearch` and `ShowWebView`.
- [x] 4.2 `ControlTools`:
  - `auto_search` and `show_web_view` in `OptionNames` and `set_options`.
  - The tools `hide_web_view` and `get_web_view` (an image content block plus a text block, or a text block "no page shown").
  - The events `web_view_shown` and `web_view_hidden` in the `get_events` description.
  - The search stats' `search_auto` in the completion.
- [x] 4.3 `IAssistantController` and `AssistantControlAdapter`: on the same code paths as the window. Map the commands and settings in `ControlCoverage`.
- [x] 4.4 Core tests against `FakeController`: set and read both options, `hide_web_view`, and `get_web_view` with and without a frame. App `ControlCoverageTests` passes.

## 5. Evaluation, docs and live check

- [x] 5.1 `tools/answer-eval`:
  - Automatic cases: the cinema question in one turn with fixed results and pages, a remark and a timeless question with no search.
  - Existing confirmation cases with `AutoSearch=false`.
  - Run against the live models and save the report in the change folder.
- [x] 5.2 README (options, automatic search and its privacy note, web view, control rows, settings row `SEARCH_AUTO_TEXT`) and `.env.example`.
- [x] 5.3 Live check through the control MCP:
  - With `auto_search` on, ask the cinema question: `search_started` comes with no `search_proposed`, a `web_view_shown` event follows, and `get_web_view` returns a picture of the page.
  - `hide_web_view` closes the panel.
  - The options survive a restart.
  - Restore the user's settings afterwards.
- [ ] 5.4 Run all tests, validate OpenSpec strictly, commit on main and push.
