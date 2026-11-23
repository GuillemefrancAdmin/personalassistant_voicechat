## 1. Layout

- [x] 1.1 Add a shared viewer template, docked at the bottom of the right pane under the chat messages, with a splitter (height remembered, `UserPreferences.WebViewHeight`), floating bottom-right when that pane is hidden, and a full-window host.
- [x] 1.2 Add `WebViewViewModel.Expanded` (reset when the panel hides), `MainViewModel.ToggleWebViewExpandedCommand` and the ⛶ button.
- [x] 1.3 Use full-size screencast frames (1280 × 900 at most, JPEG q60).

## 2. Control

- [x] 2.1 Add the `expand_web_view` tool, `IAssistantController.SetWebViewExpandedAsync` (refused with no page) and `web_view.expanded` in `get_state`. Map them in `ControlCoverage`, with `WebViewHeight` exempt as a divider's position.
- [x] 2.2 Core tests against `FakeController`.
- [x] 2.3 Live check through the control MCP: docked under the chat messages, enlarged to the window, back, and floating bottom-right with the right pane hidden. Dragging the divider could not be done in the headless desktop-control mode; it uses the same binding as the other dividers.

## 3. Docs

- [x] 3.1 README and the web view description.
