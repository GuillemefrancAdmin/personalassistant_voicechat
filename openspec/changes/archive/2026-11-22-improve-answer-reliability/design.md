# Design

## Context

See proposal.md, Why. The evidence comes from conversation `20261122-215205-2336` and a score probe of the Mem0
store:

| Question | Relevant memories | Unrelated memories (Ottawa history) |
| --- | --- | --- |
| Avalon | 0.70 | 0.61 |
| Cinéma Opéra | 0.77 / 0.73 | 0.62 |
| Spider legs | — | 0.64 / 0.62 / 0.58 |

The models: the opener and the search decisions run on Gemma 4 E4B (`gemma-audio`). The continuation runs on
Gemma 4 26B (`reasoning-local`, reasoning off). Both are local, and both follow short, concrete rules better
than long nuanced ones.

## Goals / Non-Goals

**Goals:**
- Cut the five observed failure modes, with the fixes measured by a repeatable check.

**Non-Goals:**
- Transcription accuracy.
- Better search results (page fetching, more sources).
- Model changes.
- Self-verification passes that add latency, such as a second model call to fact-check each answer.

## Decisions

1. **Opener: a reaction, not an introduction.**
   - The current prompt asks for an opening "that introduces its subject in general terms". The small model reads
     that as permission to describe the subject.
   - The new prompt asks for one short reaction of at most 12 words. It allows the subject only in the user's
     words, with examples (« Avalon, voyons ça. », « Bonne question, je regarde. ») and a counter-example
     (« Avalon, c'est une marque de soins capillaires » is forbidden).
   - The 25-word cap (`RELAY_MAX_WORDS`) stays as the hard stop. Its default is unchanged, so it doesn't touch the
     configuration spec. The user can lower it in `.env`.
   - *Alternative:* fixed canned openers chosen by the app. They are safer but repetitive and can't match the
     question. Kept as a fallback idea if the check still finds facts in openers.

2. **Repeated opening removed by code.**
   - `ContinuationFilter` gets the text already said. At the start of the continuation, it buffers until it can
     tell whether the continuation begins with that text. The comparison is normalised: lower case, no
     punctuation, collapsed spaces. If it does, that prefix is dropped.
   - This is deterministic, unlike a prompt, and costs only the buffering of the first few tokens.

3. **"I don't know" rule in `AnswerText` and `Continue`.** It says plainly: do not describe a specific product,
   brand, local business, place or person you are not sure about; say you don't know it and ask for a detail, or
   offer to search.

4. **Search decision.**
   - Add "specific products, brands, local businesses, places or people that may not be widely known" to the search
     cases.
   - Add "a remark or statement that asks nothing (« Le temps est beau aujourd'hui. ») → NON", with that example.

5. **Reply classification.** The prompt lists AUTRE first and says:
   - A question or new request is AUTRE.
   - NON is only a clear refusal of the search.
   - When unsure, AUTRE.
   - `ParseClassification` already maps anything else to AUTRE. Only the prompt changes.

6. **Grounding rule for the answer after a search.**
   - Replace the generic "Answer from the results; if they don't answer the question, say so briefly" with explicit
     rules:
     - Only facts found in the results.
     - Name what is missing (« les horaires ne sont pas dans les résultats »).
     - Suggest where to check.
     - Never say « j'ai trouvé » for something absent, never guess times, prices or titles, never repeat the
       acknowledgement.
   - It goes in the search continuation's system text in `AnswerPipeline`. `WebSearchPrompt` is configurable, so
     the default text changes and the hint stays.

7. **Memory relevance.**
   - `MEM0_THRESHOLD` default 0.66: between the observed noise (≤0.64) and the relevant hits (≥0.70).
   - Plus a relative cut: drop hits more than 0.08 below the best one.
   - Mem0's search is asked with `threshold = MEM0_THRESHOLD` and `top_k`. The relative cut is applied in the hook.
   - The scores depend on the embedding model (nomic-embed v1.5). The value is configurable and documented with the
     probe method.

8. **Dated past notes.**
   - Each memory line becomes `[M1] (2026-11-20) fact`, using Mem0's `created_at`.
   - The header says these are notes from past conversations: use one only when it directly concerns the question,
     never as current weather, times, prices or availability, and never against the question or search results.

9. **User-only extraction.**
   - `memory.add` gets only the user turn (the named question or the last user message).
   - The assistant's answers produced most of the store ("The assistant reported…", Ottawa history), and those are
     not facts about the user.
   - *Trade-off:* a fact the user confirms only by agreeing to an assistant statement is lost. That's acceptable
     for reliability.

10. **Cleanup of assistant statements.**
    - A dry run lists memories whose text starts with or centres on the assistant ("The assistant …",
      "As of the assistant's …"), plus general-knowledge lines that don't mention the user. Ottawa history is the
      example of the latter.
    - The user reviews the counts and samples and confirms. A snapshot is taken, then those points are deleted.
    - Nothing is deleted without that confirmation.

11. **Reliability check: `tools/answer-eval`.**
    - A console program that uses Core's `AnswerPipeline` with the repo's `.env`, against the live LiteLLM.
    - It runs cases from the session: the Avalon question, the Avalon clarification, a remark, a pending search
      with a follow-up question, a search with results lacking times, and a timeless question.
    - Checks per case:
      - Search decision NON or a query.
      - Reply class.
      - The opener has no word from a deny-list of facts for that case.
      - No duplicated sentence.
      - No time pattern (`\d{1,2} ?h`, « fin de journée ») when the fake results have none.
    - Search results come from a fixed fake handler, so the grounding case is repeatable. The models are real.
    - It prints PASS/FAIL per rule and the texts. It runs three times per case, because the models aren't
      deterministic.
    - It is not part of `dotnet test`: it needs the live stack.

## Risks / Trade-offs

- **Model behaviour isn't guaranteed by prompts.** → The check measures it, and failures stay visible per rule.
  The repeat removal is enforced in code.
- **A 0.66 threshold could drop a relevant but loosely worded memory.** → It's configurable, and the relative cut
  keeps clusters around the best hit.
- **User-only extraction stores less.** → The facts that matter (projects, preferences, places) come from what
  the user says.
- **Cleanup deletes data.** → A dry run, the user's confirmation, and a snapshot, as before.

## Migration Plan

1. Run `tools/answer-eval` on the current build to record the baseline.
2. Ship the prompt and code changes, and the hook changes with a restart.
3. Run the check again and compare.
4. Clean up the store after confirmation.
5. *Rollback:* the hook backup and the snapshot. The prompts can be overridden in `.env`.
