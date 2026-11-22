# Proposal

## Why

Web search today gives the relay model only the search results' snippets (title, URL and two lines, from SearXNG
through LiteLLM). Most answers need the page itself: showtimes, opening hours, prices and product sheets are on the
page, often behind one link, and often drawn by JavaScript. In the 2026-11-22 session the Cinéma Opéra answer had
titles but no times, because the times were never in the snippets. The user wants the local model to browse the web
and see what pages show.

## What Changes

- **A headless browser in the app.** An invisible Microsoft Edge, driven by Playwright with the Edge already
  installed on Windows (Chrome as fallback), opens pages, renders their JavaScript, extracts their readable text and
  links, and takes a screenshot.
- **Read the result pages.** After a confirmed search, the app opens the best results (by default the first two
  distinct sites). It gives the relay model their text, not just the snippets.
- **Follow links.** For each page, the relay model may choose one of its links to open next (for example
  « Horaires »), up to a limit of pages and time per answer. It replies only "answer now" or "open link n" from a
  numbered list. The app never clicks buttons, fills forms, logs in or downloads.
- **See the page.** Screenshots of the last pages read (at most 2) go to the relay model with the page text.
  `reasoning-local`, Gemma 4 26B, accepts images. This covers pages whose content is in images or layout.
- **Open a named site.** When the user names a site or address (« va sur cinemaentreprise.com »), the search
  decision returns it and the app opens it directly, without the « oui / non » confirmation, since the user asked
  for it.
- **Shown, not spoken:**
  - The answer card and the history entry list each page read: « 🌐 Page lue : title — site ».
  - When browsing takes more than 3 s with nothing said yet, a short fixed line is spoken
    (`BROWSE_WAIT_TEXT`, « Je consulte la page… »).
  - Pages read are saved with the entry: title and address, not the content.
- **Safety:**
  - A fresh private browser session for each answer: no cookies or history kept, no downloads, no permissions.
  - http(s) only, and no local or private network addresses (the LiteLLM, Qdrant and Voice Studio ports are
    unreachable).
  - Page text is given to the model as untrusted data, never as instructions.
  - Hard limits: pages per answer, time per page and per answer, characters per page.
  - Arrêter / Échap stops browsing.
- **Option « Lire les pages web »** (Réglages, under « Recherche web », default on, remembered).
  - Off: search works as today, from the snippets.
  - Unavailable without Edge or Chrome, with the reason shown.
- **Settings** (`.env`): `BROWSER_CHANNEL`, `BROWSE_INITIAL_PAGES`, `BROWSE_MAX_PAGES`, `BROWSE_PAGE_TIMEOUT_MS`, `BROWSE_TOTAL_TIMEOUT_MS`,
  `BROWSE_MAX_CHARS`, `BROWSE_SCREENSHOTS`, `BROWSE_WAIT_TEXT`, `BROWSE_OPEN_TEXT`.
- **Local control:**
  - A `browse_pages` option, reported in `get_state` with the browser's availability.
  - `page_opened` and `page_failed` events.
  - The pages read, in waited results.

## Capabilities

### New Capabilities

- `web-browsing`: opening, reading, seeing and following web pages for an answer, the limits and safety rules, the
  option and its settings, and how pages read are shown and saved.

### Modified Capabilities

- `local-control`: the `browse_pages` option, the page events, and pages in waited results.

## Impact

- **New project** `src/PersonalAssistant.VoiceChat.Browser`, which references Core: the Playwright implementation
  of a Core interface (`IPageBrowser`).
  - New dependency: `Microsoft.Playwright` (NuGet). It uses the installed Edge/Chrome, so no browser download, but
    it ships its driver, adding about 110 MB to the output and the installer (measured).
- **Core:**
  - `Browsing/`: the browse planner (pages, link choices, limits) and the page text and link formatting.
  - `AnswerPipeline`: browsing between the search and the continuation, a named site in the search decision, new
    events.
  - `ChatPayloads`: page text and screenshots in the continuation.
  - `AppSettings`, `UserPreferences.BrowsePages`, `SavedEntry.Pages`.
- **App:**
  - `MainViewModel`: option, events, wait line, saving.
  - `ExchangeViewModel` and `MainWindow.xaml`: page lines and the checkbox.
  - The installer script: the Playwright driver files.
- **Control:** `Contracts`, `ControlTools`, `AssistantControlAdapter`, `ControlCoverage`.
- **Prompts:** `SearchDecide` (a named site), a new link-choice prompt, and the page-content wrapper in the search
  continuation.
- **Latency:**
  - A browsed answer adds about 2–8 s: Edge starts once per session in about 1 s, then about 1–3 s per page, and
    about 0.5–1 s per link choice.
  - The continuation's first word comes later. The spoken wait line covers the silence.
