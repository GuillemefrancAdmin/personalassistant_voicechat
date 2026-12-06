## Why

Since memories follow the person speaking, a voice the app does not recognise still writes into the account owner's
memory (François's, shared with his other tools). A visitor's « Je suis allergique au gluten » would become François's
fact. The user asked that every unrecognised person's memories go to one common store.

## What Changes

- With speaker recognition on and at least one voice enrolled, a question whose voice was analysed and matched nobody,
  and any request while the active profile is the guest (a typed question, a relance), names the shared guest store
  (`X-Mem0-Speaker: guest`). The proxy keeps it as `<account>::guest`, like any other person, with the owner's matching
  notes as background.
- A recording too short to identify, or an identification that failed or timed out, keeps the current choice (who asked
  the pending question, else the active profile): the voice was not judged.
- With recognition off or no voice enrolled, nothing is named, as before.

## Capabilities

### New Capabilities

### Modified Capabilities
- `memory-sources`: the speaker named with each request includes the shared guest store.

## Impact

- App: `MemoryHeaders.GuestSpeaker`, `AnswerPipeline` (memory speaker), `MainViewModel.PersonaOf` (guest persona id).
- Proxy: no code change (`guest` is a valid speaker id); `deploy/litellm/README.md` documents it.
- No new window action or setting: no control route; `memorySpeaker` in the answer's stats shows `guest`.
