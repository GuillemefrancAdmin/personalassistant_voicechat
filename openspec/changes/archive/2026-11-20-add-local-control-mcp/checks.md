# End-to-end checks

Run on 2026-11-20 against the published app (framework-dependent single file, started from an empty folder with only `.env`), with `CONTROL_MCP_ENABLED=1`, port 8765 and a random token, on the real stack (LiteLLM, gemma-audio, LM Studio relay, SearXNG, Voice Studio).

The server was registered in Claude Code with the README's command (`claude mcp add --transport http personalassistant http://127.0.0.1:8765/mcp --header "Authorization: Bearer …"`); `claude mcp list` reports it **✔ Connected**. Claude Code loads MCP servers when a session starts, so the calls below were made from the same session through a minimal MCP client (JSON-RPC `tools/call` over Streamable HTTP, UTF-8) against the same endpoint.

## Setup and security

| Check | Result |
|---|---|
| Setting off | No port 8765 opened; app unchanged |
| Setting on | Listens on `127.0.0.1:8765` only; settings panel shows « Contrôle IA : http://127.0.0.1:8765/mcp » |
| No token / wrong token | HTTP 401 |
| Port already in use | App keeps running; log: `control point failed to start: Failed to bind to address http://127.0.0.1:8765: address already in use.` |
| Every call | One `[control] …` line in `app.log`; refusals logged with their reason |

## 5.1 State, options, text questions, search, stop, events

| Step | Result |
|---|---|
| `get_state` | Mode, options, voice ids and names, listening `off`, speaking false, 0 turns; no key or token |
| `set_options relay=false voice=female-standard mode=answer` | Applied; window updated |
| `set_options mode="dictée"` | Refused: `mode "dictée" is not valid: use "transcribe" or "answer".` |
| `set_options voice="Robot"` | Refused, naming the voice and the voices offered |
| `set_options relay=false chunking=block`, restart the app, `get_state` | Still `relay=false`, `chunking=block` after the restart (then restored) |
| `ask_text « Combien de pattes a une araignée ? » wait=true` | `completed`, relay answer (« … Une araignée possède toujours huit pattes … »), read aloud; stats: Gemma first token 79 ms, relay first token 684 ms, search decision 409 ms, `answerFrom: text` |
| `get_events` (waiting) during that answer | `question`, 87 `answer_text` events in order, `voice_started`, `completed` with stats |
| `get_history limit=1` | The question, `fromControl: true`, `turn: 1`; the card shows « Ta question · via contrôle IA » |
| « Quelle est la météo au Saguenay aujourd'hui ? » | Opener asks to search; `proposedSearch: "météo Saguenay 20 novembre 2026"`; `get_state.pendingSearch` set |
| « Oui » | « D'accord, je lance la recherche. » then the answer from the results (10.7 °C, overcast); `searches: ["météo Saguenay 20 novembre 2026"]` |
| Same question, then « Non » | « D'accord. », no search |
| `ask_text` (long answer) without wait, then `stop` | `generating` true → false; events `voice_stopped`, `failed` with `status: "stopped"` |

The doubled « D'accord, je lance la recherche. » seen in the morning's voice session did **not** occur through `ask_text`: the accepted text is said once. The duplication therefore comes from the voice path, not the answer pipeline (to investigate separately).

Finding fixed during the run: event payloads carried only the internal message id, which an agent cannot match with the `id` returned by `ask_text`. `question`, `completed` and `failed` events now also carry `control_id`.

## 5.2 Microphone injection and recording

Hands-free listening on, Répondre mode. Spoken clip: the app's last real recording (16 kHz mono, 2.39 s, « Arrêtez arrêtez arrêtez »). Knock: a generated 0.25 s noise burst at 48 kHz.

**Barge-in** (assistant reading a long answer about Québec):

```
15:30:09.681 voice_started
15:30:12.215 speech_started {"assistant_speaking": true}
15:30:12.449 speech_confirmed            (234 ms after detection)
15:30:12.450 voice_stopped
15:30:14.226 speech_ended {"ms": 2389, "pause_ms": 917}
15:30:14.229 failed {"control_id": "c1", "status": "replaced"}
15:30:15.122 question {"control_id": "c2", "text": "Arrêtez arrêtez arrêtez"}
15:30:19.893 completed {"control_id": "c2", "status": "completed"}
```

The voice stopped once the speech was confirmed, the question was sent after the pause, and the answer it interrupted was reported as replaced.

**Knock** (assistant reading an answer about combustion engines):

```
15:30:23.459 speech_started {"assistant_speaking": true}
15:30:24.418 speech_dropped
```

`ask_audio` returned `status: "dropped"`; right after, `get_state` showed `speaking: true`: the answer kept playing.

**Refusal**: `ask_audio as=microphone` with listening off → « Microphone audio needs hands-free listening on … ».

**Recording in Transcrire mode**: `ask_audio as=recording` → `completed`, transcript « Arrêtez arrêtez arrêtez », history entry `kind: transcript`, `fromControl: true`.
