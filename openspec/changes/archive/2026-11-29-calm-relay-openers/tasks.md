# Tasks

## 1. Openings and echoes

- [x] 1.1 Update the Opener and Continue prompts. Verify: a Core test checks that both prompts carry the new rules.
- [x] 1.2 Make `ContinuationFilter` drop an echoed short exclamation at the start of the continuation, waiting for the first end mark (or five words) before deciding. Verify: ContinuationFilterTests for an echo, new content, streamed deltas, the end of the stream, and no opening.
- [x] 1.3 Verify live: after a remark and a « Exactement. », the openings are sentences with content, and no answer starts with a doubled reaction.
