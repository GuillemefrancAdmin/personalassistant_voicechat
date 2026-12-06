## Context

The proxy's Mem0 hook (`mem0_guard_callback.py`) takes the memory scope only from the key record (`user_id`). The app's key
belongs to the user's LiteLLM account, shared with OpenBot and Open WebUI, so that scope is the account owner's memory.
The app knows the speaker (voice recognition, active profile) but never tells the proxy.

## Decisions

- **Header, not key.** `X-Mem0-Speaker: <profile id>` (32 hex characters today; the proxy accepts `[A-Za-z0-9_-]{1,64}`
  and ignores anything else). One key per person would need key management in the app for nothing.
- **Sub-scope of the key's account.** A speaker's store is `<account>::<speaker>`. The header can only narrow the key's
  own account, never reach another one, so the security rule (identity from the key record) holds.
- **Owner keeps the account memory.** `MEM0_OWNER_SPEAKERS=<account>=<profile id>[,…]` on the proxy. Without it every
  speaker gets a sub-scope and the account memory becomes the background for all; with it, the owner's voice facts stay
  visible to the other tools. No header behaves as today (guest, older app).
- **Speaker choice in the app.** Recognised speaker of this question, else the pending search / notebook's asker (a « oui »
  is too short to identify), else the active profile (`Persona.Id`, new). Decided after recognition, where the memory sink
  is built, so the speculative continuation already carries it.
- **Owner notes as background.** For a non-owner speaker the question is also searched in the account memory with the same
  threshold; those hits come last under « Notes about another person, the account owner… ». Identity queries and the
  profile read only the speaker's store.
- **Health facts by pattern.** The speaker's notes are read (`get_all`, a Qdrant scroll, no embedding) and those matching
  `MEM0_STANDING_PATTERN` (allerg, intoleran, celiac, diabet, asthma, epilep, medication, vegan…) are always given, at most 5.
  A fixed semantic query also pulled « hates cilantro »; a pattern is predictable and costs ~ms.

## Risks / Trade-offs

- A misrecognised voice stores a fact in the wrong person's store; the same risk exists for settings today.
- Deleting a voice profile leaves its store in the proxy; cleaning it needs the profile id (follow-up).
- Notes from before this change stay in the account memory; Maxime's four are moved by hand once.
