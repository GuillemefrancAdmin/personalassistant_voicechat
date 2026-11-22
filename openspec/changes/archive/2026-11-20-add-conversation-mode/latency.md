# Conversation mode: latency and search follow-ups

Measured on 2026-11-19 against the real stack (LiteLLM → `gemma-audio`, relay `reasoning-local` in LM Studio, SearXNG), relay on.
Questions were synthesized with Voice Studio (16 kHz WAV) and sent through each app's own code path:

- **Web app**: the live `/transcribe` endpoint, with the turns in the `history` form field.
- **Desktop app**: a console harness running the app's Core `AnswerPipeline` with `AnswerRequest.History` (the same code the WPF app calls, without the UI).

The histories were 0, 4 and 10 turns about animal legs. 10 turns is 7,540 characters, just under the default `CONVERSATION_MAX_CHARS` of 8000. The question was « Et une fourmi, combien de pattes a-t-elle ? ». After a warm-up request, 3 rounds alternated the history sizes; the values are medians in ms.

## First token (task 5.1)

| History | Web: Gemma first token | Web: relay first token | Desktop: Gemma first token | Desktop: relay first token |
|---|---|---|---|---|
| 0 turns | 55 | 965 | 86 | 772 |
| 4 turns (3,012 characters) | 255 | 718 | 263 | 731 |
| 10 turns (7,540 characters) | 337 | 804 | 340 | 816 |

- **Gemma** (the first word the user hears) is about 0.25–0.28 s slower at the cap: the history is processed before the first token. Gemma reported about 2,086 prompt tokens with 10 turns, against 181 without.
- **The relay model's** first token shows no measurable slowdown (within run-to-run noise of about ±0.3 s). The prefix cache of llama.cpp and LM Studio absorbs most of the repeated history.
- **Verdict**: well within the 0.5 s budget. `CONVERSATION_MAX_CHARS` stays at 8000.
- On repeated identical prompts, LiteLLM sometimes omits `usage`, so `prompt_tokens` is empty for those runs. That comes from upstream and is unrelated to this change.

## Search follow-ups (task 5.2)

Web search on, relay on. Same results in both apps:

| Follow-up | History | Expected | Web app | Desktop app |
|---|---|---|---|---|
| « Et demain ? » | Today's weather in Montréal (-3 °C, light snow) | A search about tomorrow in Montréal | Proposed « météo Montréal 20 novembre 2026 » (today is the 19th) ✓ | Proposed « météo Montréal 20 novembre 2026 » ✓ |
| « Et pourquoi la nuit il est noir ? » | Why the sky is blue (Rayleigh scattering) | No search | No search, answered from knowledge ✓ | No search ✓ |
| « Et en degrés Fahrenheit ? » | Confirmed Saguenay search: « -5 degrés Celsius » | Answer from the earlier result, no search | « vingt-trois degrés Fahrenheit environ » (-5 °C = 23 °F) ✓ | « environ vingt-trois degrés Fahrenheit » ✓ |

Without the conversation, the same three questions get generic answers: a reflection on "tomorrow", no search, and a Celsius/Fahrenheit conversion formula with no value. This was observed by accident during a first run that reached a stale server process.
