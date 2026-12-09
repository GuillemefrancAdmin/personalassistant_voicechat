# Design

## Context

See the proposal for motivation. `ConversationLibrary` assigns completed entries to the conversation captured when the question began; `ConversationStore` serializes writes under local application data and reports failures. `SavedConversation` already contains chronological entries, including transcriptions and displayed answer text. The existing spoken scheduled-task flow in `MainViewModel.Tasks` uses a pending state and handles `QuestionReady` in `MainViewModel.Pipeline`. The local control point already supports text questions, settings, state and events.

## Goals / Non-Goals

**Goals:**
- Keep the existing conversation library authoritative while producing useful, readable files outside it.
- Make creation and explicit association work from speech, text and local control.
- Avoid accidental overwrite, path escape and data loss.

**Non-Goals:**
- Generate new reports, copy audio, infer project membership, or automatically add project documents to model context.
- Depend on the separate OpenCode proposal, move the conversation store, or delete project files when a conversation is deleted.

## Decisions

1. **Project root as a computer preference.** Add a French settings field backed by `UserPreferences`, empty by default. Validate an absolute existing directory on save; do not silently create or substitute a root. Store each created project's stable id, display name and absolute folder in an app-owned registry, so changing the default root does not move or hide earlier projects. Expose the same validation through `set_options`.

2. **Ask, then create.** Use a pending project-name state, modeled on the existing scheduled-task interaction, for both transcribed speech and `ask_text`. Capture the originating conversation id and root at the request, prompt for a name even if the request contains a suggested one, handle cancel or an unrelated question, and do not create if the original conversation is no longer available. Prioritize existing onboarding, pending confirmations and voice commands so the new flow cannot consume their replies. Control tools can instead take the name or known project id directly; all routes call the same service.

3. **Validate and reserve the folder.** Validate a single Windows component including reserved names, trailing dots/spaces, separators and `.` / `..`. Check the resolved target is directly beneath the chosen root and reject reparse-point escapes. Use an atomic create-new operation that detects a pre-existing directory, including races; never adopt or overwrite it. Report name and access errors and keep the naming flow available to retry. The root is a location chosen by the user, not a sandbox against unrelated processes.

4. **Separate, maintained exports.** Keep one UTF-8 Markdown transcript per associated conversation under an app-owned project subdirectory, using its stable id for filenames. Include title, timestamps, questions, answers and transcriptions in order; no audio or secret configuration. Keep a durable mapping from conversation id to project id, with at most one association per conversation, and record the last successfully written content fingerprint. Export the current snapshot when associated, then enqueue updates keyed to the captured conversation id after completed entries change. The user can explicitly add another conversation using a known project id/name; list projects so the choice is discoverable.

5. **Protect user files and recover from failure.** Create export files with create-new semantics, and before later replacement compare the on-disk fingerprint with the last successful write; if missing or changed externally, leave it alone and report a conflict. Write replacements through a temporary file in the same directory and atomically replace only app-owned exports, handling concurrent edits as conflicts. Serialize writes per conversation and flush on shutdown, surface failures in the UI and control events, and reconcile stale exports from the authoritative store after restart without overwriting externally changed documents. Do not remove arbitrary folders during recovery. Deleting a conversation removes its app-store data and association, but retains the last export and all other project files.

6. **Control parity.** Add `projects_root` to `ControlTools.OptionNames`, `IAssistantController`, the adapter and coverage map. Provide list/create/associate project tools with path/name arguments; report current association, pending naming and project lifecycle/save failures in state/events. Keep the existing control token and loopback restrictions. These are additions to, not replacements for, `ask_text` and the existing conversation tools.

## Risks / Trade-offs

- **Duplicated private conversation data** → Explain that project files are ordinary files governed by the selected folder's permissions and remain after conversation deletion; no automatic cleanup or upload.
- **External editing races** → Serialize app writes, detect changed exports and refuse rather than overwrite; document how the user resolves a conflict.
- **Crash between registry and file writes** → Persist enough state for idempotent restart reconciliation; surface irrecoverable failures without deleting user content.
- **Root moves or external removal** → Keep original paths in the registry and report unavailable projects rather than silently recreate or redirect them.
- **Voice ambiguity** → Pending prompts are scoped to the originating conversation and use existing flow precedence; ambiguous input must not create a folder.

## Migration Plan

Ship with no root configured and no automatic project associations. Existing conversations and preferences continue to load unchanged. The user configures a root and explicitly creates or associates projects. Removing or disabling the feature does not move or delete the generated project files.
