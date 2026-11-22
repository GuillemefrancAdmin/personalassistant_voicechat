# Design

## Context

See proposal.md. `ChatPayloads.Continuation` sends system, user question, assistant opener, then the user message
`ContinueUserMessage`. The hook's `_last_user_text` picks that last message for both search and storage. The search
continuation ends with a tool result, so its last user message is the question plus the search hint.

## Decisions

1. **The client names the question in a header, rather than the hook guessing.**
   - *Alternative:* the hook could skip a trailing user message that looks like a continuation instruction.
   - That depends on the wording and the language of each client. A header is exact, and it changes nothing for
     clients that don't send it.

2. **Base64 of UTF-8.** Headers are ASCII and questions have accents, so this follows `x-mem0-memories`.

3. **The pre-call hook stores the decoded query in `data["metadata"]["mem0_query"]`.** The logging hook reads it
   from `litellm_params.metadata` and uses it as the user turn. The assistant text stays the continuation's own
   answer, with tags stripped.

4. **The app sends the header on every answer text stream, whatever « Citer la mémoire » says.** The search
   continuation sends the original question without the search hint.

5. **The cleanup is a one-time script** (Qdrant scroll and delete by id):
   - It matches junk with a regex for "requested/asked … to continue", "continue the previous response", and
     "cut off / truncated".
   - It also matches points created in this session's test window (2026-11-22 21:30–21:46 UTC).
   - It runs as a dry run first. A Qdrant snapshot is taken before anything is deleted. Mem0's `history.db` is
     left alone, since it is only an audit log.

## Risks / Trade-offs

- **The regex could delete a real memory that mentions continuing.** → The dry-run samples are reviewed, the
  pattern requires the assistant or an answer as the object, and the snapshot allows a restore.
- **A bad header.** → It is ignored, and the hook falls back to the last user message.
