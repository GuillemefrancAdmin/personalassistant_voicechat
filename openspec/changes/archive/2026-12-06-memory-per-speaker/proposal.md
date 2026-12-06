## Why

Everyone who talks to the assistant shares one long-term memory: the memory of the LiteLLM account the app's key belongs
to, which the user's other tools (OpenBot, Open WebUI) also use. A fact Maxime says (« Je vis en appartement ») is stored as
« The user lives in an apartment » and later given to François as his own. Memories must belong first to the person who
is speaking. Tests also showed that a fact that matters at every meal, a food allergy, is not found by an indirect
question (« Je peux manger un sandwich au beurre d'arachide ? » scores 0.19 against the 0.28 threshold).

## What Changes

- The app names the person speaking (their voice profile id) to the memory proxy with each answer, relance and onboarding
  answer (`X-Mem0-Speaker`): the recognised speaker of the question, else who asked a pending search or notebook question,
  else the active profile. The guest sends nothing, as before.
- The proxy keeps each recognised person's memories in their own store under the key's account. The account owner (set
  on the proxy, `MEM0_OWNER_SPEAKERS`) and requests without a speaker keep the account's memory, as before, so the other
  tools still see the owner's facts.
- For another person, their own notes come first; the account owner's notes that match the question are given after them,
  labelled as notes about another person.
- The speaker's health and diet facts (allergies, intolerances, conditions, medication, diets) are given with every request.
- The answer's stats report the speaker the memory was asked for (`memorySpeaker`).
- Existing notes that came from Maxime move to her store.

## Capabilities

### New Capabilities

### Modified Capabilities
- `memory-sources`: memories per person speaking, the owner's notes as background, standing health facts.

## Impact

- App: `MemoryHeaders`, `AnswerPipeline` (memory sink, stats), `NudgeWriter`, `OnboardingMemory`, `Persona` (profile id).
- Proxy (outside this repo, `D:\Github\memory\mem0\litellm`): `mem0_guard_callback.py`, `docker-compose.yml`
  (`MEM0_OWNER_SPEAKERS`), `test_stack.py` scenario `memory_speaker`; `deploy/litellm/README.md` documents the header.
- No new window action or remembered setting: no control route to add; the speaker is reported in answer stats.
