## Why

Since the relay route `relay-gemma-26b` moved to Qwen4 Compact in LiteLLM, the continuation sometimes swaps a French word
for a Chinese one: « Qu'est-ce que tu veux探讨 ? » (seen 2026-12-06). The French voice cannot say it and the screen shows a
stray word.

## What Changes

- The relay continuation filter removes Chinese, Japanese and Korean characters (ideographs, kana, hangul, CJK
  punctuation), even when a run is split across deltas, and keeps a single space where a word was removed.
- The answer's stats report what was removed (`foreignDropped`), and the app log's `done:` line names it.
- The LiteLLM route stays as configured: this is a guard in the app, not a model change.

## Capabilities

### New Capabilities

### Modified Capabilities
- `spoken-answers`: a new requirement, « Continuation keeps to French script ».

## Impact

- Core: `ForeignScript` and `ContinuationFilter` (`Text/TextUtilities.cs`), `AnswerStats.ForeignDropped`.
- App: the log line. A user who asks for Chinese words gets them dropped in the relay continuation, which the French
  voice could not say anyway.
