# Tasks

## 1. Réactivité setting

- [x] 1.1 Add `Reactivity` to `UserPreferences` (`rapide|equilibre|qualite`, default `equilibre`, unknown value falls back like `Chunking` does); verify with a Core test of save/load and the fallback
- [x] 1.2 Add optional `VAD_PAUSE_FAST_MS` / `VAD_PAUSE_NORMAL_MS` / `CONTINUE_MODEL_FAST` to `AppSettings` with today's values as defaults; verify a Core test asserts defaults unchanged when unset
- [x] 1.3 Add the « Réactivité » segmented control (Rapide / Équilibré / Qualité) next to « Découpage » in the Réglages view, bound to a `[RelayCommand]`/property on `MainViewModel`; verify by running the app and seeing it persist across restarts
- [x] 1.4 Expose it through the control point: `reactivity` in `ControlTools.OptionNames`, `get_state`, `set_options` (refuse unknown values naming the option), implemented in `AssistantControlAdapter` on the same path as the window; map it in `ControlCoverage.cs`; verify Core.Tests against `FakeController` and `ControlCoverageTests` passing

## 2. Speculative continuation

- [x] 2.1 Confirm whether the llama-swap/LiteLLM route accepts a partial assistant turn (trailing assistant message, `partial: true`) for `CONTINUE_MODEL`; record the answer in this change; verification is a curl against the route showing streamed continuation of an open assistant turn
  - Result (2026-11-27, curl through LiteLLM :4000 → llama-swap :9292 → Strata, `reasoning-local`): **supported**. With `partial: true` on the trailing assistant message and `reasoning_effort: "none"`, the reply continues mid-sentence without repeating the opener ("…ne sont pas des insectes, mais bien des arachnides", first content 2.1 s). Without `partial`, the model repeats the whole opener (first content 0.3 s). With `reasoning_effort: "low"` the stream carries only `reasoning_content` until max_tokens — speculation must send the same effort handling as today, and the probe uses "none".
- [x] 2.2 In `AnswerPipeline`, when relay applies and Réactivité is not Qualité, open the continuation at `QuestionReady` with the question payload and an empty opener marker, keeping the stream handle; wire `ContinueOpenMs` into `AnswerStats`; verify Core.Tests against a stub server assert the request opened before the opener stream finished
- [x] 2.3 On opener completion, prepend the final opener client-side and reuse the speculative deltas through `ContinuationFilter(alreadySaid: answer)`; discard (dispose without text) when the opener was empty, cancelled, or the answer takes the search path (a cut opener keeps the speculation, see the 2026-11-28 live run); verify Core.Tests cover each discard case and that no duplicate opening text reaches the output
- [x] 2.5 Keep the serial order in Équilibré when the relay model starts fast (median first token of its last 3 continuations ≤ `RELAY_FAST_MS`, default 1500 ms; 0 = off): the speculation can't hear the opener and fast models (Gemma 4 26B, 2026-11-28) restate the subject; record `speculationSkipped`, report `relayStartMs`/`speculating` in `get_state`; verify Core.Tests: a fast route goes serial from the second answer, a slow one keeps speculating, Rapide always speculates, `RELAY_FAST_MS=0` disables
- [x] 2.4 Probe route support once per model at warm-up (DiagnosticsRunner gains a « relais spéculatif » line) and fall back to serial order when unsupported; verify a fake-route test shows `relay_speculative=false` behavior identical to today

## 3. Hands-free pause and barge-in

- [x] 3.1 Make `VoiceActivityDetector.EndSilenceMs` an instance value chosen per utterance from Réactivité and the floor-decay proxy (design D2), with `.env` overrides; verify Core.Tests: punctuated-style ending submits ~500 ms after end of speech in Rapide, mid-phrase keeps 700/900 ms
- [x] 3.2 Add `DuckGain` to `ScheduledMixer` (80 ms ramp down, 250 ms back) multiplied in the render loop; expose through `PlaybackEngine`; verify a Core test renders silence-then-restored samples and that `Paused` still wins over ducking
- [x] 3.3 In `MainViewModel`, duck on speech-start detection while speaking, un-duck when the burst is dropped, hard-pause at confirmation as today; verify by running hands-free with speakers and observing the voice dip and recover on a knock
  - Verified 2026-11-28 through the control MCP (`ask_audio as=microphone`): a 300 ms noise burst injected over a playing answer → `vad: speech started`, then `burst too short, dropped`; `get_state` still `speaking: true`, `paused: false` (the answer kept playing). The audible dip itself was not listened to.

## 4. Playback lock-in

- [x] 4.1 Audit the chunk scheduler for any wait before the first chunk plays (warm-up synthesis, mixer open, merge rule) and remove accidental serialization; add the spec scenario as a Core test: with one chunk ready and request two in flight, playback starts immediately

## 5. Rapide fast route

- [x] 5.1 Add `reasoning-fast` alias to `deploy/litellm/config.yaml` (Gemma 4 E4B + continue prompt) and document `CONTINUE_MODEL_FAST` in `.env.example`; verify a curl through LiteLLM returns a streamed continuation
  - Done 2026-11-28 in the shared LiteLLM folder (`D:\Github\memory\mem0\litellm\config.yaml`; `deploy/litellm` now only points there): `reasoning-fast` → `gemma-4-e4b-it-audio` on :8091, backup `config.yaml.bak-before-reasoning-fast-20261128`. `.env.example` already documents `CONTINUE_MODEL_FAST=reasoning-fast`. A streamed continuation through LiteLLM gave its first content in 1.13 s.
- [x] 5.2 Use `ContinueModelFast` only under Rapide with fallback to `CONTINUE_MODEL` on any failure; verify a Core test forces the fast route down and asserts the answer still completes from the slow model

## 6. Integration check

- [x] 6.1 Run the full suite (`dotnet test -c Release`) with the app closed
- [ ] 6.2 Live pass through the control MCP: `set_options reactivity=rapide`, ask three questions, confirm stats show `continueOpenMs` set and first continuation word under ~1.5 s after the opener ends; hands-free: a punctuated question submits within ~600 ms of stopping; a knock ducks and restores the voice without dropping the answer
  - Partial run 2026-11-28 (relay `relay-gemma-26b`, no `CONTINUE_MODEL_FAST`): Rapide text questions had `continueOpenMs` set (0.21–0.48 s); first continuation word 0.7, 1.0 and 1.1 s after the opener ended, except one cold answer right after a LiteLLM restart (18 s). Knock: ok (see 3.3). **Not met:** a punctuated hands-free question (synthesized WAV through `ask_audio as=microphone`) was submitted after a 704 ms pause, not ~500–600 ms: the level-only « falling ending » proxy did not fire on it. Follow-up: `make-conversation-natural` (Turn ending). Also seen in Rapide: Gemma 26B speculative answers restate the subject mid-answer (« …Le nombre de lunes de la planète Mars. La planète Mars possède deux lunes… »).
- [x] 6.3 Measure again with Qualité selected and record both number sets next to the 2026-11-26 baseline (continueFirstTokenMs ≈ 4.5 s) in this change, so the gain stays visible
  - Measured 2026-11-28, same five questions back to back: baseline 2026-11-26 Strata ≈ 4.5 s `continueFirstTokenMs`; Strata Équilibré 4.7–24 s (expert paging stalls); Gemma 4 26B Équilibré 1.0–4.1 s (restates the opener); **Gemma 4 26B Qualité 0.6–1.0 s after the opener, clean**; Gemma 26B Équilibré with the fast-relay rule (2.5): serial from the 2nd answer, 0.63–0.99 s.

## Workflow follow-up

- Archive the change with the OpenSpec archive workflow once the live check passes; commit on `main` and push to origin.
