# LiteLLM stack: moved

The LiteLLM proxy stack (proxy :4000 + Postgres + Qdrant for Mem0 memory) now lives in
`D:\Github\memory\mem0\litellm` (moved 2026-11-19). Compose project, container, network
(`litellm_default`) and volume names are unchanged, so SearXNG and the apps keep working.

```powershell
cd D:\Github\memory\mem0\litellm; docker compose up -d
.\deploy\start-all.ps1 -WithLiteLLM   # still works: -LiteLLMDir defaults to that folder
```
