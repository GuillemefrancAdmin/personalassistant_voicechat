## 1. Proxy

- [x] 1.1 `X-Mem0-Speaker` parsing, `MEM0_OWNER_SPEAKERS`, scope `<account>::<speaker>` for reads, writes and the profile
- [x] 1.2 Owner's notes as background for another speaker, under their own heading
- [x] 1.3 Standing health and diet facts (`MEM0_STANDING_PATTERN`, at most 5)
- [x] 1.4 `test_stack.py` scenario `memory_speaker`; French store/retrieve test and extraction bench kept next to it
- [x] 1.5 `MEM0_OWNER_SPEAKERS` in docker-compose, proxy recreated

## 2. App

- [x] 2.1 `MemoryHeaders.Speaker` and the speaker in `ForAnswer`, invalid ids ignored
- [x] 2.2 `Persona.Id`; the pipeline's memory speaker (recognised, pending asker, active profile) and `AnswerStats.MemorySpeaker`
- [x] 2.3 Relances and onboarding answers name their person
- [x] 2.4 Core tests; `deploy/litellm/README.md` documents the header

## 3. Data and check

- [x] 3.1 Maxime's notes moved to her store (backup first)
- [x] 3.2 Live check: Maxime's fact not given to François, the allergy given to an indirect question
- [x] 3.3 Release build and both test projects pass
