# Proposal

## Why

The relay continuation ends with a fixed "continue" user message, and the proxy's Mem0 hook uses the last user
message both to search memories and as the user turn it stores. So answers get irrelevant memories, and the store
fills with facts about "the user asked the assistant to continue" (333 of 623 memories).

## What Changes

- **App:** every answer stream made from the question's text (the opener, the continuation and the continuation
  after a search) sends the question in the request header `X-Mem0-Query`, as base64 of UTF-8.
- **Hook** (`mem0_guard_callback.py`, outside this repo): when `X-Mem0-Query` is present and valid, it searches
  Mem0 with that text and stores it as the user turn, instead of the last user message. Without the header,
  nothing changes.
- **One-time cleanup of the Qdrant collection:**
  - Delete the junk memories about continuing or cut-off answers.
  - Delete the memories created by this session's live tests.
  - Take a snapshot first.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `memory-sources`: the proxy finds and stores memories from the question the client names, and the app names it.

## Impact

- **Core:** `AnswerPipeline` (request headers), `MemoryHeaders` (query header encoding).
- **Proxy:** `mem0_guard_callback.py`, then a restart of `litellm-proxy`. `deploy/litellm/README.md` documents the
  header.
- **Data:** the `mem0_litellm` Qdrant collection, with a snapshot taken before deleting. No window action or setting
  is added, so there is no new control tool.
