# Tasks

## 1. App

- [x] 1.1 `MemoryHeaders.Query` and its encoding; the pipeline sends `X-Mem0-Query` (base64 UTF-8 of the question) on the opener and both continuations, alongside `X-Mem0-Cite` when on. Core.Tests: the header decodes to the question on every answer stream, the search continuation sends the question without the hint, and transcriptions send none.

## 2. Hook

- [x] 2.1 Back up the hook; decode `X-Mem0-Query` in the pre-call hook, search with it, keep it in `metadata["mem0_query"]`; the logging hook uses it as the user turn. Verify with the container unit script: search query and stored turn come from the header, and an invalid or missing header falls back.
- [x] 2.2 Restart `litellm-proxy` and verify live: a continuation-shaped request with the header gets memories about its question (logs show the query), and the stored turn is the question. Document the header in `deploy/litellm/README.md`.

## 3. Cleanup

- [x] 3.1 Take a Qdrant snapshot of `mem0_litellm`; dry-run the cleanup script and review the samples; delete the junk and test-window memories; verify the count dropped by the reported number and the kept samples are intact.

## 4. Check

- [x] 4.1 `dotnet test` green, `openspec validate --all --strict` passes, README updated.

## Workflow follow-up

- Archive, commit on `main` and push.
