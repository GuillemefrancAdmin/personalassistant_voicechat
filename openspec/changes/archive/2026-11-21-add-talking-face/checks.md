# Checks

Run on 2026-11-21 against the real stack, with the Release build driven through the local control point (`127.0.0.1:8765`) and the window (UI Automation and screenshots). A screenshot is a still: lip movement over time is judged from several stills and from the unit tests, not seen.

## 4.1 Live checks on the face

| Step | Result |
| --- | --- |
| Idle | Face drawn in the record card, round button on its right, Arrêter below; a small smile and an orange/magenta outline. |
| Question sent, answer being generated | Thinking look: eyes up and aside, one brow raised, amber outline. |
| Answer read aloud | Speaking: mouth open with different shapes in successive screenshots (a flat oval, a wider opening), and a closed smile in the pauses between sentences. |
| Arrêter mid-answer (`stop`) | Mouth closed and idle look in the next screenshot; the voice and generation stopped. (The 0.1 s bound is covered by the unit test `Stop_closes_the_mouth_within_a_tenth_of_a_second`, not measured live.) |
| Hands-free speech (microphone audio through the control point) | Listening look: wide eyes, raised brows, blue outline; the small waveform appeared under the face and « Je t'écoute… » showed. |
| Push-to-record from the round button | Listening look, small waveform, red card border and the duration, as before. |
| Hands-free barge-in over a long answer | The voice stopped within about half a second of polling; log: `speech confirmed, interrupting the assistant` 0.13 s after speech started; the face went to thinking with the mouth closed while the new question was processed. |
| « Visage animé » off (`set_options face=false`) | The record card is today's waveform card, unchanged; log `[face] mouth analysis off`; `"face": false` saved in the preferences; the state reports `face: false`. On again: face back, `mouth analysis on`. |
| Same question 3 times with the face on and 3 times off (alternating) | First sound 1453 / 6093 / 3376 ms on (median 3376) and 4984 / 3280 / 1390 ms off (median 3280): no difference beyond the spread, which comes from the relay model and Voice Studio. |
| CPU use, idle face visible / window minimised / restored | 0.14 % / 0.02 % / 0.17 % of the machine's 32 logical processors. Drawing stops when minimised. |
| Published exe | Started from an empty folder holding the publish output and `.env`: face drawn, `mouth analysis on`, control point up. |

### Not done, and why

- **Lips against sound on the user's speakers.** This needs eyes and ears on the real output; the offset constant (the 50 ms output buffer) has not been judged by a person. If the lips lead or lag, the constant is `LatencyMs` in `PlaybackEngine`. Recorded as open at archive time, by the user's choice.

## Replay with the face in view (after pinning the record card)

The record card, Arrêter and the status line now stay at the top of the right pane, and Réglages and the entries scroll under them (conversation-library delta in this change). Checked on 2026-11-21 with four spoken exchanges: replaying exchange #1, the oldest, scrolled it into view at the bottom while the face stayed fully visible above it with the mouth open on the replayed answer (`replay-pinned.png`).


## 4.2 Build, tests, validation, publish

| Check | Result |
| --- | --- |
| `dotnet test` | 418 passed, 0 failed. The full suite then passed ten runs in a row, after a test of mine that assumed the order of the synthesiser's calls was made order-independent. |
| `openspec validate --all --strict` | 14 passed, 0 failed |
| `dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true` | Succeeded; the published app shows the face |
