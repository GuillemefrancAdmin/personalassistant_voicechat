# Tasks

## 1. Baseline

- [x] 1.1 Create `tools/answer-eval` (console, references Core, reads the repo's `.env`, fake search results, real models) with the session cases and per-rule checks; run it on the current build, three runs per case, and save the report as the baseline. Verify: the report shows the observed failures (opener facts on Avalon, search proposed for the remark, follow-up taken as NON, invented showtimes).

## 2. Answers

- [x] 2.1 Rewrite `DefaultPrompts.Opener` (reaction of at most 12 words, subject only in the user's words, no content, examples and counter-example) and add the "never build on the opening" and "don't guess specifics" rules to `Continue` and `AnswerText`. Verify: prompt tests updated; eval opener rule passes on all runs.
- [x] 2.2 `ContinuationFilter` drops a continuation prefix that repeats the text already said (opening or `SEARCH_ACCEPTED_TEXT`), normalised, even split across tokens. Core.Tests: repeated acknowledgement removed, partial match kept, no repeat untouched.

## 3. Web search

- [x] 3.1 `SearchDecide`: remarks → NON (with example), specific products/brands/local businesses/places/people → query. `SearchReply`: AUTRE first, questions and requests are AUTRE, NON only a clear refusal, unsure → AUTRE. Verify: eval decision and reply rules pass; existing search tests green.
- [x] 3.2 Grounding rules in the default `WebSearchPrompt` and the search continuation's system text (only facts from the results, name what's missing and where to check, never claim to have found, no guessed times/prices/titles, no repeated acknowledgement). Verify: eval grounding case passes on all runs.

## 4. Memory (LiteLLM hook)

- [x] 4.1 Back up the hook; `MEM0_THRESHOLD` default 0.66 and the 0.08 relative cut; memory lines `[Mn] (YYYY-MM-DD) fact` with the past-notes header; `memory.add` with the user turn only. Container unit script: threshold and relative cut, dated block, user-only add.
- [x] 4.2 Set `MEM0_THRESHOLD` in `docker-compose.yml` (documented with the probe method in `deploy/litellm/README.md`), restart `litellm-proxy`; live probe: the spider question gets no Ottawa memory, the Jonquière question gets dated memories.
- [x] 4.3 Cleanup dry run (assistant statements and general knowledge not about the user): show counts and samples to the user and wait for confirmation; then snapshot and delete; verify the counts.

## 5. Check and docs

- [x] 5.1 Run `tools/answer-eval` again and compare with the baseline (report in the change folder); `dotnet test` green; README (relay opener, search, memory) and `.env.example` comments updated; `openspec validate --all --strict` passes.

## Workflow follow-up

- Archive, commit on `main` and push.
