## Context

- **Search decision.** `AnswerPipeline.RunAsync` already decides a search with Gemma (`DecideSearchAsync`) before the opener. When it gets a query, today it sets `pendingQuery`: the opener asks « oui / non », and a `SearchProposed` event stores a `PendingSearch`.
- **Confirmed search.** The confirmed-search path (`reply == Yes`) does everything the automatic search needs: it sets `fixedText` instead of Gemma's opener, starts `searchClient.SearchAsync`, then browses (when on) and runs the relay continuation from the results.
- **A named site** already skips confirmation in the same way.
- **Browsing.** It runs in `BrowsePlanner.RunAsync`. It reads start pages in parallel, follows one link chain from each, and writes `PageOpened` / `PageFailed` to a `ChannelWriter<BrowseEvent>`. The pipeline turns these into `PageVisited` / `PageSkipped` while the answer streams.
- **The browser.** `PlaywrightPageBrowser` uses the installed Edge (Chromium), headless, with one private context per answer. It already takes one JPEG screenshot per page for the model.

## Goals / Non-Goals

**Goals:**
- The automatic search reuses the confirmed-search path, so grounding, browsing, stats and history behave identically. Only the trigger differs.
- The view is live, with frames as the page paints, not one picture at the end. It must cost little: no extra page loads, and no frames when the panel is off.

**Non-Goals:**
- The user cannot click or scroll inside the panel: it is a view, not a browser.
- No visible (headed) browser window, and no recording or replay of frames.
- No change to which pages are read, or to the limits.

## Decisions

1. **Automatic search = confirmed path with no pending.**
   - In the decision block, when `req.AutoSearch` is set and Gemma gave a query (and no named site), set `searchQuery = query` and `fixedText = settings.SearchAutoText`, start `SearchAsync`, and leave `pendingQuery` empty.
   - Set `stats.SearchAuto = true`. Leaving `pendingQuery` empty means no `SearchProposed` and no `PendingSearch`, so the next recording is a new question.
   - A pending search that already exists when the option is turned on is still answered by the reply logic: it keeps its own 5-minute rule.
   - Rejected alternative: letting the relay model call a search tool itself. That adds a model round trip before speech, and an earlier change removed tool calls for being slow and unreliable.
2. **Spoken line is a setting.** `SEARCH_AUTO_TEXT` defaults to « Je regarde sur le web. ». `SEARCH_ACCEPTED_TEXT` stays « D'accord, je lance la recherche. », which reads as a reply to « oui » and sounds wrong unprompted.
3. **Frames from the Chromium screencast.**
   - For each page, open a CDP session (`context.NewCDPSessionAsync(page)`) and send `Page.startScreencast` with `format=jpeg`, `quality=50`, `maxWidth=640`, `maxHeight=400`. Acknowledge each `Page.screencastFrame` and forward its bytes.
   - The browser throttles at the source to at most 5 frames per second per page.
   - The screencast starts before `GotoAsync` and stops when the read ends (success, failure or cancellation).
   - If the CDP session cannot be opened, send one screenshot after DOM content loads and one after the read.
   - Rejected alternative: periodic `ScreenshotAsync`. It is slower (a full capture each time), competes with the page's load, and misses paints.
4. **Frame plumbing.**
   - `PageReadOptions` gains `Action<PageFrame>? OnFrame`. `PageFrame` is a Core record of the URL and the JPEG bytes.
   - The planner sets it only when the request asks for frames (`AnswerRequest.WebView`, true when « Afficher la page web » is on). The planner writes new `BrowseEvent`s, `PageLoading(url)` at each read start and `PageFrame`, to the existing channel.
   - The pipeline yields `PageLoading` / `PageFrame` pipeline events.
   - With the option off, `OnFrame` is null and no screencast starts.
5. **View state in the view model.**
   - `MainViewModel.WebView` holds visibility, title, site, URL and the current `BitmapSource`. The image is decoded off the UI thread and frozen.
   - **Following:** the view follows the URL of the latest `PageLoading` and ignores frames from other pages. A failed page reverts to the previous page if it has shown frames, or else shows its reason.
   - **UI updates:** at most 5 per second, and the latest frame wins.
   - **Hiding:** a new question hides the view and drops the image; so does the × (`HideWebViewCommand`). That hides it for this answer only, through a per-answer flag.
6. **Layout.**
   - A `Border` in the window's root grid spans all columns, with `HorizontalAlignment=Left`, `VerticalAlignment=Bottom` and a margin clear of the 48 px activity bar (`60,0,0,16`), at 320 × 200 plus a caption line, with a high `Panel.ZIndex`.
   - It overlaps the bottom of the side bar or conversation list. That corner is the user's request.
7. **Control.**
   - `auto_search` and `show_web_view` are added to `ControlTools.OptionNames` and `SetOptions`.
   - `hide_web_view` returns the new state.
   - `get_web_view` returns an MCP image content block (base64 JPEG of the last frame), plus a text block with the title and URL. If nothing is shown, it returns a text block saying so.
   - `get_state` gains `auto_search`, `show_web_view` and `web_view {visible, title, url}`.
   - Events `web_view_shown` and `web_view_hidden`. Frames themselves are not events, being too large and frequent.
   - `ControlCoverage` maps `AutoSearch` → Option("auto_search"), `ShowWebView` → Option("show_web_view") and `HideWebViewCommand` → Tool("hide_web_view").
8. **Evaluation.** Add `tools/answer-eval` cases with `AutoSearch`:
   - The cinema question is answered in one turn from fixed results and pages.
   - A remark runs no search.
   - A timeless question runs no search.
   - The existing confirmation cases run with `AutoSearch=false`.

## Risks / Trade-offs

- **Unwanted searches.** An automatic search runs whenever Gemma says one is needed. A misjudged decision costs a few seconds and a web request the user didn't approve. The decision prompt already sends remarks to NON, the eval covers this, and the option turns confirmation back on.
- **Privacy.** Queries go to the configured search endpoint without the user's « oui ». They contain only what the user asked, as with a confirmed search, and the README states this.
- **Cost and stability.** Screencast frames are about 20–50 KB each at 640 px, at most 5/s per page, and only while pages load. Two parallel pages give about 10 frames/s before the view model drops all but the latest. If Edge drops the CDP session, the read continues without frames.
- **Display.** The panel can cover the bottom of the conversation list for an answer's duration. The × and the option handle that.
- **Sites that block headless browsers.** Sites that answer 403 show their reason in the panel rather than a picture.
