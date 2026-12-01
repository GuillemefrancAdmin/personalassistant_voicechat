# Proposal

## Why

The LiteLLM proxy now gives the assistant NotebookLM tools, and files every notebook the assistant creates into a
NotebookLM collection named after the assistant. The proxy does not know that name: each person picks it (Assistant ›
Identité, default « Georges »), so the app has to send it.

## What Changes

- Every request to LiteLLM's `/chat/completions` carries `X-Assistant-Name`: the active person's assistant name,
  percent-encoded UTF-8 (header values must be ASCII). A rename applies from the next request.
- No header when the name is blank. The proxy then files into its default collection (« Georges »).

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `user-profiles`: the active person's assistant name is sent to the proxy.

## Impact

- `LiteLlmClient` (an optional name provider and the header), `MainViewModel.cs` (passes `AssistantName`), Core.Tests,
  README. No new window action or remembered setting, so no control tool.
