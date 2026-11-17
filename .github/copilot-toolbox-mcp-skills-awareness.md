# GitHub Copilot Toolbox — MCP & Skills awareness

_Generated: 2026-11-17T13:08:57.091Z_

## How to use this report

- **Saved copy:** This file is **`.github/copilot-toolbox-mcp-skills-awareness.md`** — refreshed whenever the toolbox runs an MCP & Skills scan (including on workspace open when auto-scan is enabled). It is meant for **Copilot workspace context** together with `.github/copilot-instructions.md` (which gets a shorter replaceable summary when auto-merge is on).
- **MCP:** Lists **configured** servers from `mcp.json`. **Live tool use** still requires **Copilot Chat → Agent** with those servers **trusted/started** in the MCP tools UI.
- **Skills:** **On-disk** folders with `SKILL.md`. Copilot does not auto-load them; attach `SKILL.md` or paths in chat when useful.
- **Task routing:** When the user’s request matches a server’s purpose (e.g. Confluence → Confluence/Atlassian MCP), prefer that **server id** from the tables below.

---

## MCP — workspace

Workspace `mcp.json` _(folder: gemma4-transcribe)_

- **d:\Github\gemma4-transcribe\.vscode\mcp.json** — _File missing_

_No active workspace servers in mcp.json._

## MCP — user profile

- **C:\Users\guill\AppData\Roaming\Code\User\mcp.json** — _File exists — no servers defined_

_No active user-scoped servers in mcp.json._

## Skills (local `SKILL.md` folders)

### Project-scoped

- **openspec-apply-change** — `d:\Github\gemma4-transcribe\.claude\skills\openspec-apply-change`
  - Implement tasks from an OpenSpec change. Use when the user wants to start implementing, continue implementation, or work through tasks. Also use when the user says "openspec apply", "opsx apply", or "openspec implement".

- **openspec-archive-change** — `d:\Github\gemma4-transcribe\.claude\skills\openspec-archive-change`
  - Archive a completed OpenSpec change in the experimental workflow. Use when the user wants to finalize and archive a change after implementation is complete. Also use when the user says "openspec archive" or "opsx archive

- **openspec-explore** — `d:\Github\gemma4-transcribe\.claude\skills\openspec-explore`
  - Enter OpenSpec explore mode - a thinking partner for exploring ideas, investigating problems, and clarifying requirements in a project that uses OpenSpec. Use when the user wants to think through something before or duri

- **openspec-propose** — `d:\Github\gemma4-transcribe\.claude\skills\openspec-propose`
  - Propose a new OpenSpec change with all artifacts generated in one step. Use when the user wants to quickly describe what they want to build and get a complete proposal with design, specs, and tasks ready for implementati

- **openspec-sync-specs** — `d:\Github\gemma4-transcribe\.claude\skills\openspec-sync-specs`
  - Sync delta specs from an OpenSpec change to main specs. Use when the user wants to update main specs with changes from a delta spec, without archiving the change. Also use when the user says "openspec sync" or "opsx sync

- **openspec-update-change** — `d:\Github\gemma4-transcribe\.claude\skills\openspec-update-change`
  - Update an OpenSpec change by revising its existing planning artifacts and keeping them coherent with one another. Use when the user wants to revise a change's plan, fold new decisions into it, or reconcile its artifacts 

- **openspec-apply-change** — `d:\Github\gemma4-transcribe\.agents\skills\openspec-apply-change`
  - Implement tasks from an OpenSpec change. Use when the user wants to start implementing, continue implementation, or work through tasks. Also use when the user says "openspec apply", "opsx apply", or "openspec implement".

- **openspec-archive-change** — `d:\Github\gemma4-transcribe\.agents\skills\openspec-archive-change`
  - Archive a completed OpenSpec change in the experimental workflow. Use when the user wants to finalize and archive a change after implementation is complete. Also use when the user says "openspec archive" or "opsx archive

- **openspec-explore** — `d:\Github\gemma4-transcribe\.agents\skills\openspec-explore`
  - Enter OpenSpec explore mode - a thinking partner for exploring ideas, investigating problems, and clarifying requirements in a project that uses OpenSpec. Use when the user wants to think through something before or duri

- **openspec-propose** — `d:\Github\gemma4-transcribe\.agents\skills\openspec-propose`
  - Propose a new OpenSpec change with all artifacts generated in one step. Use when the user wants to quickly describe what they want to build and get a complete proposal with design, specs, and tasks ready for implementati

- **openspec-sync-specs** — `d:\Github\gemma4-transcribe\.agents\skills\openspec-sync-specs`
  - Sync delta specs from an OpenSpec change to main specs. Use when the user wants to update main specs with changes from a delta spec, without archiving the change. Also use when the user says "openspec sync" or "opsx sync

- **openspec-update-change** — `d:\Github\gemma4-transcribe\.agents\skills\openspec-update-change`
  - Update an OpenSpec change by revising its existing planning artifacts and keeping them coherent with one another. Use when the user wants to revise a change's plan, fold new decisions into it, or reconcile its artifacts 

### User-scoped

_None found._

---

## Suggested next steps

- **MCP:** Command Palette → `MCP: List Servers` (or this extension’s hub **MCP** tab) → start/trust servers in **Copilot Chat → Agent → tools**.
- **Edit config:** `MCP: Open Workspace Folder MCP Configuration` / `MCP: Open User Configuration`.
- **Refresh this report:** run **Intelligence — scan MCP & Skills awareness** again after changing `mcp.json` or adding skills.

_Report from GitHub Copilot Toolbox extension._
