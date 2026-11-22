# Tasks

## 1. Core contracts and planner

- [x] 1.1 `Browsing/IPageBrowser`, `PageRead`, `PageReadOptions`, `BrowseLimits` from settings; `AppSettings` browse settings with startup validation. Core.Tests: defaults, invalid numbers named.
- [x] 1.2 `BrowsePlanner` (start pages from distinct sites, one link chain per start page, page and time limits, cancellation, `PageOpened`/`PageFailed`) and `LinkChooser` (`DefaultPrompts.BrowseChoose`, strict `ANSWER` / `OPEN n` parsing). Core.Tests with a fake browser and fake LLM: follows a chosen link, stops at the page limit and the total timeout, treats garbage replies as ANSWER, skips failed pages, stops on cancellation.
- [x] 1.3 Page content formatting for the continuation (`<<<PAGE n>>>` markers, caps) and screenshots as `image_url` parts in `ChatPayloads.SearchContinuation`; data-only rule in `WebSearchPrompt`. Core.Tests on the payload.

## 2. Pipeline

- [x] 2.1 Browse between the search and the continuation when the option is on and the browser available; `SITE <url>` in the search decision opens a named site without confirmation, with `BROWSE_OPEN_TEXT`; the 3 s `BROWSE_WAIT_TEXT` line; new events and stats. Core.Tests: browsed answer gets page text, option off unchanged, named site skips confirmation, wait line once, cancellation stops browsing.

## 3. Browser project

- [x] 3.1 `PersonalAssistant.VoiceChat.Browser` with `Microsoft.Playwright`: lazy Edge/Chrome launch by channel, private context per answer, text, links and screenshot extraction, idle shutdown. Verify with a small integration test (skipped when no browser) on a local static file served through the test's own HTTP server on a public-looking host alias, or on `https://example.com`.
- [x] 3.2 Network guard: scheme check, host and DNS resolution check against loopback, private, link-local, CGNAT and IPv6 local ranges on every request and redirect, download and media blocking. Unit tests for the address classifier (127.0.0.1, 10.x, 172.16–31, 192.168.x, 169.254.x, 100.64.x, ::1, fc00::/7, fe80::/10, `localhost`, dotless hosts, a public address).

## 4. App, control and docs

- [x] 4.1 `UserPreferences.BrowsePages`, `MainViewModel` option and availability (warm-up check), page lines on the card and in the history (`ExchangeViewModel`, `SavedEntry.Pages`), events, `QuestionResult.Pages`; « Lire les pages web » checkbox with its disabled reason. Verify by screenshot after a browsed answer.
- [x] 4.2 Control: `browse_pages` in `ControlOptions`/`ControlState` (with `BrowserAvailable`), `OptionNames`, descriptions and events in `ControlTools`, adapter, `ControlCoverage`; Core.Tests against `FakeController`; live check through the control MCP: set the option, ask a question that browses with wait, see `page_opened` events and the pages in the result, and the option after a restart.
- [x] 4.3 Installer copies the Playwright driver; README (web browsing section, settings, safety), `.env.example`.

## 5. Evaluation

- [x] 5.1 `tools/answer-eval` cases with a fake page browser (showtimes one link away, injected instruction, page limit) and one live case against a real site; report saved in the change folder; `dotnet test` green; `openspec validate --all --strict` passes.

## Workflow follow-up

- Archive, commit on `main` and push.
