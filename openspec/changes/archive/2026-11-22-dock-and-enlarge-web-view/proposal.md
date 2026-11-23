## Why

The web view floated over the bottom of the side bar and covered the list under it, and at 320 × 200 the page was hard to read. The user wants it in the bottom-right, under the chat messages of the right pane, which get shorter to make room, and wants to be able to enlarge it to the whole window.

## What Changes

- With the right pane (history) open, the web view is docked at its bottom, under the chat messages. The messages get shorter instead of being covered. A divider sets its height, which is remembered.
- With the right pane hidden, it floats in the bottom-right corner.
- A ⛶ button enlarges it to fill the window. The same button, or the panel hiding, brings it back.
- Live frames now come at the page's full size (1280 × 900 at most) instead of 640 × 400, so the enlarged view is sharp.
- **Control:**
  - New tool `expand_web_view`.
  - `get_state` → `web_view.expanded`.
  - The docked height is exempt from control, like the other divider positions.

## Capabilities

### New Capabilities

### Modified Capabilities
- `web-view`: where the panel sits (docked under the chat messages, or floating bottom-right); it can be resized and enlarged to the window.
- `local-control`: enlarge or shrink the web view.

## Impact

- **App:**
  - `MainWindow.xaml`: a shared template for the viewer, docked in the right pane with a splitter, floating, and full window.
  - `MainViewModel`: `WebViewHeight`, placement properties, `ToggleWebViewExpandedCommand`.
  - `WebViewViewModel.Expanded`.
  - The control adapter and `ControlCoverage`.
- **Core:** `UserPreferences.WebViewHeight`.
- **Control:** `ControlTools.expand_web_view`, `IAssistantController.SetWebViewExpandedAsync`, `WebViewState.Expanded`.
- **Browser:** the screencast size.
- **Docs and tests:** README, Core control tests.
