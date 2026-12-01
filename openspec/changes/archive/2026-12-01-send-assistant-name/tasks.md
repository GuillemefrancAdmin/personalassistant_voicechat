# Tasks

## 1. Header

- [x] 1.1 Add an optional assistant-name provider to `LiteLlmClient` and send `X-Assistant-Name` (percent-encoded, none when blank) with every request; pass `() => AssistantName` in `MainViewModel.cs`. Verify: `LiteLlmClientTests` (accented name, rename between requests, blank name) passes.
- [x] 1.2 Proxy side (LiteLLM stack, outside this repo): `extra_headers: ["x-assistant-name"]` on the `notebooklm` MCP server, and the NotebookLM server files new notebooks into the collection of that name. Verify: checked live 2026-12-01, a notebook created through the proxy with `X-Assistant-Name: Test LiteLLM` landed in collection « Test LiteLLM ».
- [x] 1.3 README: say which header carries the assistant's name and what the proxy does with it.

## Workflow follow-up

- Archive, commit on `main` and push.
