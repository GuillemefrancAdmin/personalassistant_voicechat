# Proposal

## Why

In the user's test session of 2026-11-22 (conversation `20261122-215205-2336`), answers invented things or missed
the question. The saved entries and the app log show five causes:

1. **The opener states facts.** Gemma's spoken opening is meant to be generic, but for « reconstiteur d'eau de
   marque Avalon » it said « Avalon, c'est une marque connue pour ses produits de soins capillaires ». The
   continuation built on that, then apologised mid-answer (« je me suis un peu égaré »).
2. **Memories are noise, and stale facts look current.**
   - The Mem0 hook keeps any memory scoring 0.3 or more. On this store, unrelated memories (Ottawa history) score
     0.58–0.64, while relevant ones score 0.70–0.79. So Ottawa history came with questions about Avalon, the
     cinema and spiders.
   - Most memories are the assistant's own past statements (« The assistant reported that the current temperature
     in Jonquière is 10.7 °C »). They are given undated, so an answer cited « 2,7 degrés » as the current
     temperature.
3. **The search answer invents details.** After searching the Cinéma Opéra listings, the answer said « les
   séances sont prévues en fin de journée » and « Il semble que le film dont vous parliez est Villeneuve… ». The
   results had no showtimes. The previous answer had said the film wasn't showing. It also said « D'accord, je
   lance la recherche. » twice.
4. **Searches are proposed for remarks.** « Le temps est beau aujourd'hui. » (a remark, not a question) twice
   triggered « Voulez-vous que je fasse une recherche sur le web ? ».
5. **A follow-up question was taken as « non ».** While a weather search was pending, « Donc est-ce que ta
   recherche est terminée pour les films au cinéma… ? » was classified NON. The whole answer was « D'accord. ».

## What Changes

- **Opener without content.**
  - The relay opening becomes a brief spoken reaction of at most 12 words. It may name the subject only in the
    user's own words, and adds nothing about it.
  - The continuation is told never to build on the opening's content.
  - A continuation that starts by repeating what was already said has that repeat removed.
- **Say "I don't know" instead of guessing.**
  - The answer prompts ask the model to say so plainly when it doesn't know a specific product, brand, local
    business, place or person.
  - The search decision treats such questions as needing a search.
- **Search decision and reply.**
  - Remarks and statements get no search.
  - A reply that asks a question or makes a new request is « autre », never « non ». « non » only counts for a
    clear refusal, and an unclear reply counts as « autre ».
- **Grounded search answers.**
  - The answer after a search uses only facts found in the results.
  - When the asked detail (times, prices…) isn't in them, it says so and where to check.
  - It never says it found something the results don't show.
- **Memory relevance and age** (LiteLLM Mem0 hook, outside this repo):
  - A higher, configurable score threshold (default 0.66), plus a relative cut: hits more than 0.08 below the best
    one are dropped.
  - Each memory is given with its date, under a header saying memories are past notes. They are used only when
    directly relevant, and never as current information (weather, times, prices) or against the question or the
    search results.
  - New memories are extracted from the user's message only, no longer from the assistant's answer.
  - **Cleanup:** remove the memories that are the assistant's past statements. A dry run comes first, the user
    confirms, and a snapshot is taken before deleting.
- **A reliability check** (`tools/answer-eval`): runs this session's failing cases and a few controls through the
  real models. It reports a pass or fail for each rule and the full texts for review, so prompt changes can be
  compared before and after.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `spoken-answers`: the relay opening has no content, the continuation drops a repeated opening, and specifics are
  not guessed.
- `answer-web-search`: the decision skips remarks and searches for specifics, the reply classification defaults to
  another question, and answers are grounded in the results.
- `memory-sources`: memories are filtered by relevance, given with their age, and extracted from the user's
  message only.

## Impact

- **Core:** `DefaultPrompts` (`Opener`, `Continue`, `AnswerText`, `SearchDecide`, `SearchReply`, the search
  continuation's system text in `AnswerPipeline`), `ContinuationFilter` (repeat removal), tests.
- **Proxy:** `mem0_guard_callback.py` (threshold, relative cut, dated block and wording, user-only extraction),
  `docker-compose.yml` (`MEM0_THRESHOLD`), then a restart. The Qdrant cleanup is confirmed by the user.
- **Tools:** a new console `tools/answer-eval` that references Core, like `tools/head-asset/HeadStills`.
- **Not covered:**
  - Transcription errors (« cinéma apéro » for « Opéra », « reconstiteur »): the transcription model is unchanged.
  - Search result quality (SearXNG snippets without showtimes).
  - No window action or remembered setting is added, so there is no new control tool.
