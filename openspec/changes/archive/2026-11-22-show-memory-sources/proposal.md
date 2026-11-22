# Proposal

## Why

The LiteLLM proxy's Mem0 hook silently prepends long-term memories to some requests, so nothing in an answer tells the
user what the model got from its memory and what it made up or knew. The user wants to see, for each answer, which
memories were used and roughly where.

## What Changes

- **LiteLLM Mem0 hook** (`D:\Github\memory\mem0\litellm\mem0_guard_callback.py`, outside this repo):
  - Every request that receives memories gets the response headers `x-mem0-count` (number of memories) and
    `x-mem0-memories` (base64 of a UTF-8 JSON list of `{"tag": "M1", "memory": "…"}`). This works for streamed and
    non-streamed answers.
  - When the client sends the request header `X-Mem0-Cite: 1`, the memories are numbered `[M1]`, `[M2]`… in the
    system message, and the model is asked to end each sentence that relies on one with its tag. Without the header,
    the memory block stays as it is today, so other clients of the proxy see no change.
  - The tags are removed from the answer before Mem0 extracts new facts from it.
- **App: memories under each answer.**
  - The app reads the headers on its answer streams and shows a « Mémoire » block under the answer in the history,
    listing each memory with its tag. Memories the answer cites are marked « cité ».
  - The answer text keeps its `[M1]` tags on screen. The tags are never read aloud, never sent back to the model as
    conversation context, and the list is saved with the conversation.
- **App: new option « Citer la mémoire »** (Réglages, default on, remembered). When it is on, the app asks for
  tags (`X-Mem0-Cite: 1`). When it is off, the memory list is still shown but the answer has no tags.
- **Local control:**
  - A `cite_memory` option of `set_options`, reported in `get_state`.
  - A `memories` event when an answer's memories arrive.
  - Each memory, with whether the answer cites it, in the result of a question the agent waited for and in the
    completion event.

## Capabilities

### New Capabilities

- `memory-sources`: what the app shows and does with the long-term memories the proxy used for an answer (the list,
  the citation tags, the option), and the header contract it expects from the proxy.

### Modified Capabilities

- `local-control`: `get_state` and `set_options` gain `cite_memory`, events gain `memories`, and waited answers
  carry their memories.

## Impact

- **Proxy:** `mem0_guard_callback.py` in the LiteLLM stack (`D:\Github\memory\mem0\litellm`; not version-controlled
  there), then a restart of `litellm-proxy`. `deploy/litellm/README.md` documents the header contract.
- **Core:** `LiteLlmClient`/`ChatStream` (request header, response headers), `AnswerPipeline` (a new event),
  memory tag helpers in `Text`, `SavedEntry` (memories saved), `UserPreferences.CiteMemory`.
- **App:** `MainViewModel`, `ExchangeViewModel`, the history entry template and Réglages in `MainWindow.xaml`.
- **Control:** `ControlTools` (`cite_memory` option, `memories` event), `Contracts` (state, options, question
  result), `AssistantControlAdapter`, `ControlCoverage`.
- **Scope of the hook:** today it skips the `gemma-audio` group, so in the app memories reach only answers from
  `CONTINUE_MODEL` (the relay continuation) and from any other answer model that isn't on that list. This change
  does not alter which groups get memories.
