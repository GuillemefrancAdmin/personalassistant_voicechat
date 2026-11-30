# Tasks

## 1. Memory in the proxy (`D:\Github\memory\mem0\litellm`, backups first)

- [x] 1.1 Back up `mem0_guard_callback.py` and the collection (`backups/qdrant-mem0_litellm_v2-before-context-profile-<date>.json`).
- [x] 1.2 Store the turn with the `X-Mem0-Context` text as a parenthesised context prefix. Update the extraction rules (context only, self-standing facts). Drop a new note that only repeats the context. Verify: the « Tu as des enfants ? » → « Oui, deux filles. » turn stores a note about two daughters; « Tu aimes le jardinage ? » → « Pas vraiment. » stores nothing about liking gardening.
- [x] 1.3 On `X-Mem0-Profile: 1`, add the user's facts with `get_all` (no question logs, newest first, `MEM0_PROFILE_MAX` 30, 2,500 chars), after identity and before search hits. Fall back with a warning on failure. Verify: proxy log line, and a profile request returns the CNC / mechanics note for « Quel genre de projet est-ce que j'aime ? ».
- [x] 1.4 Add a memory round-trip check to `test_stack.py`, using fake facts deleted afterwards. Recreate the proxy and confirm `test_stack.py` passes.

## 2. Memory in the app

- [x] 2.1 Add `MemoryHeaders.Context` and `MemoryHeaders.Profile`. Add `PersonalQuestions.IsAboutUser` (French regex with exclusions). Verify: Core tests with phrasings from the logs (matches and non-matches).
- [x] 2.2 In `AnswerPipeline`, send the context (the previous answer's last sentence or the pending relance) and, for questions about the user, the profile header and `ABOUT_USER_PROMPT` in every answer prompt. Add `AnswerRequest.Preceding` as an assistant turn before the question. Verify: Core tests on the headers, payload order and prompt.
- [x] 2.3 Add `ABOUT_USER_PROMPT` (default, catalog, help, README). Verify: the configuration and catalog tests.

## 3. Relances

- [x] 3.1 Add `ConversationNudges` in Core (launch and silence schedules, blockers, waiting for a free moment, `NextDue`). Verify: Core tests with `FakeTimeProvider` for 60/120/180 s, speech cancelling, 10/20 min then waiting, busy deferral and the toggle off.
- [x] 3.2 Add the relance text: the Gemma request (read-only, profile, 8 s timeout, last three avoided, tu/vous, name), clean-up to one sentence, and fallback phrases. Add the settings `NUDGE_*` in a « Relances » group shown in Assistant. Verify: Core tests with a fake LiteLLM for a memory-based phrase, a timeout falling back, and no repeat.
- [x] 3.3 In the view model: the 1 s timer, `NudgesEnabled` (remembered, shared), `NudgeNow(reason)` returning the refusal, speaking, the notice, the `nudge:` log, the `nudged` event, and `_pendingNudge` passed as `Preceding` and as the context. Verify: a live relance at about 60 s after launch.
- [x] 3.4 Window: the « RELANCES » toggle in the centre row next to « Arrêter » and « Pause », and the « Relances » section in Assistant (checkbox, timings, phrases). Verify: screenshots of both.

## 4. Control

- [x] 4.1 Add `set_options nudges`, the `nudge` tool, the `nudged` event, and `get_state` `nudges` with `nextNudgeSeconds`. Implement them in `AssistantControlAdapter`. Verify: Core ControlTests against `FakeController` (option, tool success and refusal, state).
- [x] 4.2 Map `Nudges` and `ToggleNudges` in `ControlCoverage`. Verify: ControlCoverageTests.
- [x] 4.3 Live check through the control MCP:
  - `nudge` speaks a personal relance and a `nudged` event follows;
  - `set_options nudges: false` stops them, and the setting survives a restart;
  - a reply to a relance is understood and stored with its context;
  - in a new conversation, « Qu'est-ce que tu sais de moi ? » brings the facts told.

  Delete the test facts and conversations afterwards.

## 5. Docs and release

- [x] 5.1 Update the README (memory behaviour, relances, the toggle, control) and `deploy/litellm/README.md` (the context and profile headers, `MEM0_PROFILE_MAX`). Save a memory note about the new proxy headers.
- [x] 5.2 Bump the version, build the installer, install, then commit and push.
