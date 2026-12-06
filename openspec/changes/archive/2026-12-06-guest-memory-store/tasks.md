## 1. App

- [x] 1.1 `MemoryHeaders.GuestSpeaker`; the pipeline names `guest` for an analysed voice that matched nobody
- [x] 1.2 The guest persona carries `guest` when recognition is on and a voice is enrolled
- [x] 1.3 Core tests: unknown voice, a voice too short to judge, the guest persona

## 2. Docs and check

- [x] 2.1 `deploy/litellm/README.md`: the shared guest store
- [x] 2.2 Proxy check: a `guest` request stores in `<account>::guest`
- [x] 2.3 Release build and both test projects pass
