import { useState, useRef, useCallback, useEffect } from "react";

const VISUALIZER_BARS = 32;

// Stream transcription from the server via SSE, calling onToken for each chunk.
// Returns the full transcription text when done.
// signal: optional AbortSignal to cancel the request.
// onQuestion: called once in "answer" mode with the transcribed question
// (sent by the server as an SSE "event: question" before the answer tokens).
// onStats: called once with the server's timing/token stats (SSE "event: stats"),
// plus client-side timings (client_first_token_ms, client_total_ms).
// expressive: ask Gemma for Voice Studio sound tags ([laughter], [sigh]...).
// relay: Gemma writes the opening, a stronger model (CONTINUE_MODEL) the rest.
// webSearch: with relay, let that model search the web (server: WEB_SEARCH_TOOL).
// onSearch: called with each query the model searches (SSE "event: search").
// confirmSearch: token of the search Gemma proposed in the previous answer;
// this recording is then the user's reply (« oui » / « non » / another question).
// onConfirm: called with {token, query} when Gemma asks to confirm a search (SSE "event: confirm").
// history: Conversation option, the earlier turns [{user, assistant}] (the server keeps the latest that fit).
// recognizeSpeakers: the "Reconnaître les voix" option; previousSpeaker: id of the speaker of the previous answer
// (a known speaker is greeted by name only when it changes); onSpeaker: called with {id, name, score, ms, skipped,
// error} when recognition ran (SSE "event: speaker").
async function transcribeWithGemma4(audioBlob, endpoint, onToken, signal, mode = "transcribe", onQuestion, onStats, expressive = false, relay = false, webSearch = true, onSearch, confirmSearch = "", onConfirm, history = null, recognizeSpeakers = false, previousSpeaker = "", onSpeaker) {
  if (endpoint && endpoint.trim()) {
    const formData = new FormData();
    formData.append("audio", audioBlob, "recording.webm");
    formData.append("mode", mode);
    if (expressive) formData.append("expressive", "true");
    if (relay) {
      formData.append("relay", "true");
      formData.append("web_search", webSearch ? "true" : "false");
      if (webSearch && confirmSearch) formData.append("confirm_search", confirmSearch);
    }
    if (mode === "answer" && history && history.length) formData.append("history", JSON.stringify(history));
    if (mode === "answer" && recognizeSpeakers) {
      formData.append("recognize_speakers", "true");
      if (previousSpeaker) formData.append("previous_speaker", previousSpeaker);
    }
    return streamSse(endpoint, { method: "POST", body: formData }, onToken, signal, onQuestion, onStats, onSearch, onConfirm, onSpeaker);
  }
  return demoTranscription(onToken, signal);
}

async function streamSse(endpoint, init, onToken, signal, onQuestion, onStats, onSearch, onConfirm, onSpeaker) {
  {
    const tStart = performance.now();
    let clientFirstTokenMs = null;
    try {
      const res = await fetch(endpoint, { ...init, signal });
      if (!res.ok) {
        let detail = "";
        try { detail = (await res.json()).error || ""; } catch {}
        throw new Error(`Server error: ${res.status}${detail ? ` — ${detail}` : ""}`);
      }

      const reader = res.body.getReader();
      const decoder = new TextDecoder();
      let full = "";
      let buffer = "";
      let eventName = "";

      while (true) {
        const { done, value } = await reader.read();
        if (done) break;
        buffer += decoder.decode(value, { stream: true });
        const lines = buffer.split("\n");
        buffer = lines.pop();
        for (const line of lines) {
          if (line === "") {
            eventName = ""; // blank line ends an SSE event
          } else if (line.startsWith("event: ")) {
            eventName = line.slice(7).trim();
          } else if (line.startsWith("data: ")) {
            const data = line.slice(6);
            if (eventName === "question") {
              if (onQuestion) onQuestion(data);
              continue;
            }
            if (eventName === "speaker") {
              try { if (onSpeaker) onSpeaker(JSON.parse(data)); } catch {}
              continue;
            }
            if (eventName === "search") {
              // Shown on the message, never added to the (spoken) answer text.
              if (onSearch) onSearch(data);
              continue;
            }
            if (eventName === "confirm") {
              // Gemma asked whether to search: the next recording is the reply.
              try { if (onConfirm) onConfirm(JSON.parse(data)); } catch {}
              continue;
            }
            if (eventName === "stats") {
              if (onStats) {
                try {
                  onStats({
                    ...JSON.parse(data),
                    client_first_token_ms: clientFirstTokenMs,
                    client_total_ms: performance.now() - tStart,
                  });
                } catch {}
              }
              continue;
            }
            if (data === "[DONE]") break;
            if (clientFirstTokenMs === null) clientFirstTokenMs = performance.now() - tStart;
            full += data;
            if (onToken) onToken(full);
          }
        }
      }
      return full;
    } catch (e) {
      if (e.name === "AbortError") return null;
      throw new Error(`Failed to reach endpoint: ${e.message}`);
    }
  }
}

async function demoTranscription(onToken, signal) {
  // Demo mode: simulate streaming transcription
  const demos = [
    "This week I traveled to Chicago to deliver my final farewell address to the nation following in the tradition of presidents before me.",
    "Whether we've seen eye to eye or rarely agreed at all, my conversations with you, the American people, are what have kept me honest.",
    "Gemma 4 supports comprehensive multimodal capabilities including speech to text transcription out of the box.",
    "The small variants, E2B and E4B, support audio input alongside images and text for truly multimodal understanding.",
  ];
  const text = demos[Math.floor(Math.random() * demos.length)];
  const words = text.split(" ");
  let partial = "";
  for (const word of words) {
    if (signal && signal.aborted) return null;
    partial += (partial ? " " : "") + word;
    if (onToken) onToken(partial);
    await new Promise((r) => setTimeout(r, 60));
  }
  return text;
}

const LIVE_INTERVAL_MS = 5000;
const TTS_ENDPOINT = "/speak";
const VOICES_ENDPOINT = "/voices";
const MAX_RADIO_VOICES = 3; // up to this many voices: radio buttons instead of a list
const VOICE_STORAGE_KEY = "personalassistant_voicechat.voice2"; // renamed once to adopt the new server default voice
const CHUNKING_STORAGE_KEY = "personalassistant_voicechat.ttsChunking";
const EXPRESSIVE_STORAGE_KEY = "personalassistant_voicechat.expressive";
// ".v2": relay became on by default; browsers that saved "off" before start on.
const RELAY_STORAGE_KEY = "personalassistant_voicechat.relay.v2";
const WEB_SEARCH_STORAGE_KEY = "personalassistant_voicechat.webSearch";
const CONVERSATION_STORAGE_KEY = "personalassistant_voicechat.conversation";
const RECOGNIZE_STORAGE_KEY = "personalassistant_voicechat.recognizeSpeakers";
const SPEAKERS_ENDPOINT = "/speakers";
// Sentences read aloud to enrol a voice (about 3 s each).
const ENROLL_SENTENCES = [
  "Le petit chat gris saute sur la table de la cuisine.",
  "Quelle heure est-il à Montréal en ce moment ?",
  "J'aimerais écouter de la musique douce ce soir.",
];

// Who spoke last after an answer completed (same rule as the server's and the desktop app's): a known voice;
// "" when a voice was compared and not recognised; unchanged when the recording was too short, had nothing
// to compare with, or recognition failed.
function nextPreviousSpeaker(previous, s) {
  if (!s) return previous;
  if (s.id) return s.id;
  if (s.skipped || s.error) return previous;
  if (s.score != null) return "";
  return previous;
}
const HANDS_FREE_STORAGE_KEY = "personalassistant_voicechat.handsFree";

// The app was renamed from gemma4-transcribe: copy settings saved under the old keys once.
(function migrateStorageKeys() {
  try {
    const OLD = "gemma4-transcribe.";
    const NEW = "personalassistant_voicechat.";
    for (const key of Object.keys(localStorage)) {
      if (!key.startsWith(OLD)) continue;
      const renamed = NEW + key.slice(OLD.length);
      if (localStorage.getItem(renamed) === null) localStorage.setItem(renamed, localStorage.getItem(key));
      localStorage.removeItem(key);
    }
  } catch {
    // Storage unavailable (private mode): nothing to migrate.
  }
})();

// Audio context for capture, at the browser's default rate.
function createCaptureContext(stream) {
  const AC = window.AudioContext || window.webkitAudioContext;
  const ctx = new AC();
  return { ctx, source: ctx.createMediaStreamSource(stream) };
}

// Hands-free mode: the microphone stays open; speech starts a recording
// (and stops the voice), and a pause sends it. Levels are in dBFS.
const VAD_MIN_START_DB = -50; // never trigger below this level
const VAD_START_ABOVE_FLOOR_DB = 12; // speech = this much above the background noise
const VAD_END_ABOVE_FLOOR_DB = 6; // lower threshold to end speech (hysteresis)
const VAD_ECHO_EXTRA_DB = 10; // stricter while the assistant talks (speaker echo)
const VAD_START_MS = 100; // loud for this long = speech has started (short enough for a quick « oui »)
const VAD_END_SILENCE_MS = 900; // quiet for this long = the question is over
const VAD_MIN_SPEECH_MS = 150; // voiced time (pre-roll not counted); shorter bursts (a click) are dropped
const VAD_MAX_SPEECH_MS = 30000;
const VAD_PREROLL_MS = 500; // audio kept from just before speech was detected
const UPLOAD_RATE = 16000; // hands-free clips are sent at 16 kHz, what the server converts to anyway
const VAD_WARMUP_MS = 500; // learn the background noise before detecting speech
// The noise floor follows quieter frames at once and rises this fast when
// everything stays louder (a fan, the mic's automatic gain), whatever the
// state, so a loud room can never pass for endless speech.
const VAD_FLOOR_RISE_DB_PER_S = 4;
const VAD_FLOOR_MIN_DB = -90; // digital silence (mic warming up) does not pin the floor
const VAD_END_BELOW_SPEECH_DB = 20; // also "quiet": this far below the speech's own level
// Voice Studio (OmniVoice) inline sound tags. They go to the TTS as is, and
// are hidden from the text shown on screen.
const SOUND_TAG_RE = /\s*\[(?:laughter|sigh|confirmation-[a-z]+|question-[a-z]+|surprise-[a-z]+|dissatisfaction-[a-z]+)\]/gi;
const stripSoundTags = (text) => text.replace(SOUND_TAG_RE, "").replace(/^\s+/, "");
const ONE_SHOT_MAX_CHARS = 4000; // Voice Studio's /v1/audio/speech limit is 4096
// How the answer is cut into Voice Studio requests. Voice Studio shapes the
// intonation over the whole text it gets, so fewer cuts sound more natural;
// more cuts let the first sound start earlier.
const TTS_CHUNKING = [
  ["sentences", "Phrase par phrase", "Lecture morceau par morceau pendant que la réponse s'écrit : le son démarre le plus tôt, mais avec une coupure à chaque phrase."],
  ["first", "1re phrase + reste", "La première phrase est lue dès qu'elle est écrite, puis tout le reste de la réponse est synthétisé d'un bloc : une seule coupure."],
  ["block", "Tout d'un coup", "Toute la réponse est synthétisée en une fois quand elle est complète : le rendu le plus naturel, mais le son démarre plus tard."],
];
const TTS_MAX_IN_FLIGHT = 2; // Voice Studio: 1 running + 1 queued, 429 beyond
const TTS_MAX_CHUNK_CHARS = 400; // cap when merging waiting sentences into one request
const TTS_START_DELAY_S = 0.05; // scheduling headroom before a chunk that starts now
// Pauses measured in Voice Studio's own one-block renders: ~0.45-0.65 s
// between sentences, ~0.3-0.4 s after a comma.
const TTS_CLAUSE_PAUSE_S = 0.2; // pause after a chunk ending on , ; :
const TTS_SENTENCE_PAUSE_S = 0.4; // pause after a chunk ending a sentence
// Each chunk is peak-normalized on its own by Voice Studio, so loudness jumps
// by 2-3 dB between sentences. Bring every chunk to the same speech RMS.
const TTS_TARGET_RMS_DB = -16;
const TTS_MAX_GAIN_DB = 6;

// Gain that brings a chunk's speech (samples above the noise floor) to
// TTS_TARGET_RMS_DB, limited so it never clips or boosts by more than
// TTS_MAX_GAIN_DB.
function loudnessGain(buffer) {
  const data = buffer.getChannelData(0);
  let sum = 0;
  let n = 0;
  let peak = 0;
  for (let i = 0; i < data.length; i++) {
    const v = Math.abs(data[i]);
    if (v > peak) peak = v;
    if (v > 0.02) {
      sum += v * v;
      n++;
    }
  }
  if (!n || !peak) return 1;
  const rmsDb = 10 * Math.log10(sum / n);
  const gainDb = Math.max(-TTS_MAX_GAIN_DB, Math.min(TTS_MAX_GAIN_DB, TTS_TARGET_RMS_DB - rmsDb));
  return Math.min(10 ** (gainDb / 20), 0.99 / peak);
}
// Short gain ramps at each chunk's edges, so audio never jumps to or from
// a non-zero sample (heard as a click).
const TTS_FADE_IN_S = 0.01;
const TTS_FADE_OUT_S = 0.05;
const FIRST_CHUNK_MIN_WORDS = 5; // first chunk ends at the first clause of 5+ words
const FIRST_CHUNK_MAX_WORDS = 12; // ...or after 12 words if there is no punctuation

// Cut leading/trailing silence from a decoded chunk, keeping a margin, so
// consecutive chunks join without dead air. The end keeps a longer margin:
// the last syllable fades out below the threshold, and cutting it short
// sounds like a click.
function trimSilence(ctx, buffer, threshold = 0.01, startMarginS = 0.03, endMarginS = 0.15) {
  const data = buffer.getChannelData(0);
  let a = 0;
  let b = data.length;
  while (a < b && Math.abs(data[a]) < threshold) a++;
  while (b > a && Math.abs(data[b - 1]) < threshold) b--;
  a = Math.max(0, a - Math.round(startMarginS * buffer.sampleRate));
  b = Math.min(data.length, b + Math.round(endMarginS * buffer.sampleRate));
  if (b <= a || (a === 0 && b === data.length)) return buffer;
  const out = ctx.createBuffer(buffer.numberOfChannels, b - a, buffer.sampleRate);
  for (let c = 0; c < buffer.numberOfChannels; c++) {
    out.copyToChannel(buffer.getChannelData(c).subarray(a, b), c);
  }
  return out;
}

// Concatenate Float32 frames and encode a 16-bit mono WAV blob. Kept at the
// microphone's rate: the server's ffmpeg resamples to 16 kHz far better than
// a quick averaging here would (which cost transcription accuracy).
function framesToWav(frames, rate) {
  const total = frames.reduce((n, f) => n + f.length, 0);
  let input = new Float32Array(total);
  let o = 0;
  for (const f of frames) {
    input.set(f, o);
    o += f.length;
  }
  // Down to UPLOAD_RATE (3x smaller from 48 kHz, so faster to send from a
  // phone), averaging each output sample's input span as a simple low-pass.
  if (rate > UPLOAD_RATE) {
    const step = rate / UPLOAD_RATE;
    const out = new Float32Array(Math.floor(total / step));
    for (let i = 0; i < out.length; i++) {
      const a = Math.floor(i * step), b = Math.min(total, Math.floor((i + 1) * step));
      let s = 0;
      for (let j = a; j < b; j++) s += input[j];
      out[i] = s / Math.max(1, b - a);
    }
    input = out;
    rate = UPLOAD_RATE;
  }
  const n = input.length;
  const view = new DataView(new ArrayBuffer(44 + n * 2));
  const str = (off, s) => [...s].forEach((c, i) => view.setUint8(off + i, c.charCodeAt(0)));
  str(0, "RIFF");
  view.setUint32(4, 36 + n * 2, true);
  str(8, "WAVEfmt ");
  view.setUint32(16, 16, true);
  view.setUint16(20, 1, true);
  view.setUint16(22, 1, true);
  view.setUint32(24, rate, true);
  view.setUint32(28, rate * 2, true);
  view.setUint16(32, 2, true);
  view.setUint16(34, 16, true);
  str(36, "data");
  view.setUint32(40, n * 2, true);
  for (let i = 0; i < n; i++) {
    const v = Math.max(-1, Math.min(1, input[i]));
    view.setInt16(44 + i * 2, v < 0 ? v * 0x8000 : v * 0x7fff, true);
  }
  return new Blob([view], { type: "audio/wav" });
}

function WaveformVisualizer({ analyser, isRecording }) {
  const canvasRef = useRef(null);
  const animRef = useRef(null);

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext("2d");
    const W = canvas.width;
    const H = canvas.height;

    const draw = () => {
      ctx.clearRect(0, 0, W, H);
      if (analyser && isRecording) {
        const data = new Uint8Array(analyser.frequencyBinCount);
        analyser.getByteFrequencyData(data);
        const step = Math.floor(data.length / VISUALIZER_BARS);
        const barW = W / VISUALIZER_BARS - 3;
        for (let i = 0; i < VISUALIZER_BARS; i++) {
          const v = data[i * step] / 255;
          const h = Math.max(4, v * H * 0.85);
          const x = i * (barW + 3) + 1.5;
          const y = (H - h) / 2;
          const gradient = ctx.createLinearGradient(x, y, x, y + h);
          gradient.addColorStop(0, `rgba(251, 146, 60, ${0.6 + v * 0.4})`);
          gradient.addColorStop(1, `rgba(217, 70, 239, ${0.5 + v * 0.5})`);
          ctx.beginPath();
          ctx.roundRect(x, y, barW, h, 3);
          ctx.fillStyle = gradient;
          ctx.fill();
        }
      } else {
        // Idle state — gentle sine wave
        const t = Date.now() / 1200;
        const barW = W / VISUALIZER_BARS - 3;
        for (let i = 0; i < VISUALIZER_BARS; i++) {
          const v = 0.15 + 0.1 * Math.sin(t + i * 0.35);
          const h = Math.max(4, v * H * 0.5);
          const x = i * (barW + 3) + 1.5;
          const y = (H - h) / 2;
          ctx.beginPath();
          ctx.roundRect(x, y, barW, h, 3);
          ctx.fillStyle = `rgba(148, 163, 184, ${0.25 + 0.1 * Math.sin(t + i * 0.5)})`;
          ctx.fill();
        }
      }
      animRef.current = requestAnimationFrame(draw);
    };
    draw();
    return () => cancelAnimationFrame(animRef.current);
  }, [analyser, isRecording]);

  return (
    <canvas
      ref={canvasRef}
      width={480}
      height={120}
      style={{ width: "100%", maxWidth: 480, height: 120 }}
    />
  );
}

function fmtMs(ms) {
  if (ms === null || ms === undefined || !isFinite(ms)) return null;
  return ms >= 1000 ? `${(ms / 1000).toFixed(2)} s` : `${Math.round(ms)} ms`;
}

function fmtBytes(n) {
  if (!n) return null;
  return n >= 1024 * 1024 ? `${(n / 1024 / 1024).toFixed(1)} Mo` : `${Math.round(n / 1024)} Ko`;
}

// Per-message timings: server stats from /transcribe, plus TTS stats measured
// in the browser while the answer is read aloud.
// Recognition ran for this answer when the server sent any speaker_* stat.
function speakerStatsPresent(stats) {
  return ["speaker_name", "speaker_score", "speaker_skipped", "speaker_error"].some((k) => stats[k] != null);
}

function speakerWho(stats) {
  if (stats.speaker_name) return stats.speaker_name;
  if (stats.speaker_skipped === "short") return "trop court";
  if (stats.speaker_error === "timeout") return "délai dépassé";
  if (stats.speaker_error) return `indisponible — ${stats.speaker_error}`;
  if (stats.speaker_score != null) return "inconnue";
  return null;
}

function StatsBar({ stats, voiceName }) {
  if (!stats) return null;
  const tts = stats.tts;
  const isAnswer = stats.mode === "answer";
  const sttMs = isAnswer ? stats.question_ms : stats.generate_ms;
  const sttGroup = [
    "STT",
    [
      [
        "Décodage",
        fmtMs(sttMs),
        isAnswer
          ? "Transcription de la question (en parallèle de la réponse)"
          : "Transcription complète : envoi à LiteLLM → dernier token",
      ],
      !isAnswer && ["1er token", fmtMs(stats.first_token_ms), "Envoi à LiteLLM → premier mot transcrit"],
      [
        "Temps réel",
        sttMs && stats.audio_ms ? `${(stats.audio_ms / sttMs).toFixed(1)}×` : null,
        "Durée de l'audio / temps de décodage (plus c'est haut, plus c'est rapide)",
      ],
    ],
  ];
  const groups = [
    [
      "Entrée",
      [
        ["Audio", fmtMs(stats.audio_ms), "Durée de l'enregistrement"],
        ["Upload", fmtBytes(stats.upload_bytes), "Taille du webm envoyé au serveur"],
        ["Conversion", fmtMs(stats.convert_ms), "ffmpeg : webm → WAV 16 kHz"],
      ],
    ],
    sttGroup,
    isAnswer && speakerStatsPresent(stats) && [
      "Voix",
      [
        ["Qui parle", speakerWho(stats), "Personne reconnue à sa voix, ou « inconnue » : réponse sans prénom"],
        [
          "Score",
          stats.speaker_score != null ? stats.speaker_score.toFixed(2).replace(".", ",") : null,
          "Ressemblance (0 à 1) avec la voix enregistrée la plus proche ; reconnue à partir du seuil",
        ],
        [
          "Temps",
          !stats.speaker_skipped && (!stats.speaker_error || stats.speaker_error === "timeout") ? fmtMs(stats.speaker_ms) : null,
          "Temps de la reconnaissance de la voix (en parallèle de la transcription)",
        ],
      ],
    ],
    isAnswer && [
      "LLM",
      [
        ["1er token", fmtMs(stats.first_token_ms), "Envoi à LiteLLM → premier token de la réponse"],
        ["Génération", fmtMs(stats.generate_ms), "Envoi à LiteLLM → dernier token de Gemma (le début seulement, en mode relais)"],
      ],
    ],
    isAnswer && stats.relay && [
      "Relais",
      [
        [
          "Suite",
          stats.continued ? "oui" : stats.opener_chars ? "rien à ajouter" : "réponse courte",
          "Le modèle avancé a-t-il écrit la suite ? « réponse courte » : Gemma a tout dit avant la coupure",
        ],
        ["1er token", fmtMs(stats.continue_first_token_ms), "Demande au modèle avancé → premier mot de la suite"],
        ["Durée", fmtMs(stats.continue_ms), "Demande au modèle avancé → fin de la suite"],
        [
          "Recherche web",
          stats.web_search
            ? stats.search_queries?.length
              ? `${stats.search_queries.length} (${(stats.search_results || []).join(" + ")} résultats)`
              : "non utilisée"
            : "désactivée",
          "Recherches web faites par le modèle avancé (résultats gardés par recherche)",
        ],
        ["Recherche proposée", stats.search_pending || null, "Gemma a jugé qu'il fallait chercher et demande ta confirmation"],
        [
          "Ta réponse",
          stats.confirm_reply ? { oui: "oui, recherche lancée", non: "non, arrêt", autre: "autre question" }[stats.confirm_reply] : null,
          "Comment ta réponse à la demande de recherche a été comprise",
        ],
        ["Temps décision", fmtMs(stats.search_decision_ms), "Gemma décide s'il faut chercher (ou comprend ta réponse)"],
        ["Temps recherche", stats.search_queries?.length ? fmtMs(stats.search_ms) : null, "Temps total passé à chercher sur le web"],
        ["Erreur recherche", stats.web_search_error || null, "Dernière erreur de recherche ; la réponse continue sans les résultats"],
      ],
    ],
    [
      "Tokens",
      [
        [
          "Entrée → sortie",
          stats.prompt_tokens != null ? `${stats.prompt_tokens} → ${stats.completion_tokens ?? "?"}` : null,
          "Tokens du prompt (audio + texte) → tokens générés",
        ],
        ["Vitesse", stats.tokens_per_s ? `${stats.tokens_per_s} tok/s` : null, "Vitesse de décodage après le premier token"],
        ["Serveur", fmtMs(stats.server_ms), "Temps total passé dans le serveur pour cette requête"],
        ["Total", fmtMs(stats.client_total_ms), "Temps total vu par le navigateur (upload + serveur)"],
      ],
    ],
    tts && tts.count > 0 && [
      "TTS",
      [
        ["Voix", voiceName || tts.voice || null, "Voix Voice Studio utilisée"],
        ["Phrases", String(tts.count), "Nombre de phrases synthétisées"],
        [
          "Synthèse",
          fmtMs(tts.synthMs.reduce((a, b) => a + b, 0) / tts.synthMs.length),
          "Temps moyen de synthèse par phrase (requête /speak)",
        ],
        ["1re phrase", fmtMs(tts.synthMs[0]), "Temps de synthèse de la première phrase"],
        ["Audio généré", fmtMs(tts.audioMs), "Durée totale de l'audio synthétisé"],
        [
          "RTF",
          tts.audioMs ? (tts.synthMs.reduce((a, b) => a + b, 0) / tts.audioMs).toFixed(2) : null,
          "Temps de synthèse / durée de l'audio (sous 1 = plus rapide que le temps réel)",
        ],
        ["Attentes", tts.stallMs > 0 ? fmtMs(tts.stallMs) : null, "Silences entre deux phrases en attendant la synthèse"],
      ],
    ],
    (tts?.firstAudioMs != null || stats.client_first_token_ms != null) && [
      "Latence",
      [
        [
          "Voix → voix",
          fmtMs(tts?.firstAudioMs),
          "Fin de l'enregistrement → premier son de la réponse",
        ],
        [
          "1er texte",
          fmtMs(stats.client_first_token_ms != null && stats.stop_to_request_ms != null
            ? stats.stop_to_request_ms + stats.client_first_token_ms
            : stats.client_first_token_ms),
          "Fin de l'enregistrement → premier mot affiché",
        ],
      ],
    ],
  ].filter(Boolean);

  return (
    <div
      style={{
        marginTop: 14,
        paddingTop: 10,
        borderTop: "1px solid rgba(255,255,255,0.06)",
        display: "flex",
        flexWrap: "wrap",
        gap: "6px 14px",
        fontFamily: "'JetBrains Mono', monospace",
        fontSize: 10.5,
      }}
    >
      {groups.map(([group, items]) => {
        const shown = items.filter((it) => it && it[1]);
        if (shown.length === 0) return null;
        return (
          <div key={group} style={{ display: "flex", flexWrap: "wrap", gap: 6, alignItems: "center" }}>
            <span style={{ color: "rgba(251, 146, 60, 0.6)", letterSpacing: 1, textTransform: "uppercase" }}>
              {group}
            </span>
            {shown.map(([label, value, title]) => (
              <span
                key={label}
                title={title}
                style={{
                  background: "rgba(255,255,255,0.04)",
                  border: "1px solid rgba(255,255,255,0.07)",
                  borderRadius: 5,
                  padding: "2px 6px",
                  color: "rgba(237, 233, 228, 0.55)",
                  cursor: "help",
                }}
              >
                {label} <span style={{ color: "rgba(237, 233, 228, 0.9)" }}>{value}</span>
              </span>
            ))}
          </div>
        );
      })}
    </div>
  );
}

// A transcript entry is { id, text } (transcribe mode) or
// { id, question, answer } (answer mode).
function TranscriptCard({ text: item, index, number, stats, voiceName }) {
  const isQA = item.answer !== undefined;
  const text = isQA
    ? (item.question ? `Question : ${item.question}\nRéponse : ${item.answer}` : item.answer)
    : item.text;
  return (
    <div
      style={{
        background: "rgba(30, 30, 36, 0.7)",
        border: "1px solid rgba(251, 146, 60, 0.15)",
        borderRadius: 14,
        padding: "18px 22px",
        marginBottom: 12,
        backdropFilter: "blur(8px)",
        animation: "fadeSlideIn 0.5s ease both",
        animationDelay: `${index * 0.08}s`,
      }}
    >
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          marginBottom: 8,
          alignItems: "center",
        }}
      >
        <span
          style={{
            fontFamily: "'JetBrains Mono', monospace",
            fontSize: 11,
            color: "rgba(251, 146, 60, 0.7)",
            letterSpacing: 1.5,
            textTransform: "uppercase",
          }}
        >
          {isQA ? "Échange" : "Transcript"} #{number}{item.turn ? ` · tour ${item.turn}` : ""}
        </span>
        <button
          onClick={() => navigator.clipboard?.writeText(text)}
          style={{
            background: "rgba(251, 146, 60, 0.1)",
            border: "1px solid rgba(251, 146, 60, 0.2)",
            borderRadius: 6,
            color: "rgb(251, 146, 60)",
            padding: "3px 10px",
            fontSize: 11,
            cursor: "pointer",
            fontFamily: "'JetBrains Mono', monospace",
          }}
        >
          Copy
        </button>
      </div>
      {isQA && item.question && <QuestionBlock question={item.question} speakerName={item.speakerName} />}
      {isQA && <SearchLines searches={item.searches} proposed={item.proposedSearch} />}
      <p
        style={{
          margin: 0,
          fontFamily: "'Source Serif 4', Georgia, serif",
          fontSize: 16,
          lineHeight: 1.7,
          color: "rgba(237, 233, 228, 0.92)",
        }}
      >
        {isQA ? item.answer : text}
      </p>
      <StatsBar stats={stats} voiceName={voiceName} />
    </div>
  );
}

// The user's spoken question, shown above Gemma's answer.
// Web searches the relay model ran for this answer ("Recherche : ...").
// proposed: the search Gemma asked the user to confirm (« oui » / « non »).
function SearchLines({ searches, proposed }) {
  if ((!searches || searches.length === 0) && !proposed) return null;
  return (
    <div style={{ marginBottom: 12 }}>
      {proposed && (
        <div
          title="Gemma n'a pas cette information : réponds « oui » à voix haute pour lancer la recherche, « non » pour arrêter"
          style={{
            fontFamily: "'JetBrains Mono', monospace",
            fontSize: 11,
            color: "rgba(251, 191, 36, 0.9)",
            marginBottom: 2,
          }}
        >
          🔎 Recherche proposée : {proposed} — réponds « oui » ou « non »
        </div>
      )}
      {(searches || []).map((q, i) => (
        <div
          key={i}
          title="Recherche web faite par le modèle avancé pour cette réponse"
          style={{
            fontFamily: "'JetBrains Mono', monospace",
            fontSize: 11,
            color: "rgba(167, 139, 250, 0.85)",
            marginBottom: 2,
          }}
        >
          🔎 Recherche : {q}
        </div>
      ))}
    </div>
  );
}

// speakerName: the recognised speaker, shown instead of "Ta question".
function QuestionBlock({ question, speakerName }) {
  return (
    <div
      style={{
        borderLeft: "2px solid rgba(56, 189, 248, 0.5)",
        padding: "2px 0 2px 12px",
        marginBottom: 12,
      }}
    >
      <div
        style={{
          fontFamily: "'JetBrains Mono', monospace",
          fontSize: 10,
          letterSpacing: 1.5,
          textTransform: "uppercase",
          color: "rgba(56, 189, 248, 0.7)",
          marginBottom: 4,
        }}
      >
        {speakerName ? `Question de ${speakerName}` : "Ta question"}
      </div>
      <p
        style={{
          margin: 0,
          fontFamily: "'Source Serif 4', Georgia, serif",
          fontStyle: "italic",
          fontSize: 15,
          lineHeight: 1.6,
          color: "rgba(237, 233, 228, 0.7)",
        }}
      >
        {question}
      </p>
    </div>
  );
}

// "Voix reconnues" (settings): the voices the assistant recognises, to call people by name.
// Lists, renames and deletes profiles, and enrols a new one from three recorded sentences
// (POST /speakers; the server computes the voice print and never sends it back).
function SpeakerSettings() {
  const [state, setState] = useState({ available: true, status: null, speakers: [] });
  const [loaded, setLoaded] = useState(false);
  const [enrolling, setEnrolling] = useState(false);
  const [name, setName] = useState("");
  const [blobs, setBlobs] = useState([null, null, null]);
  const [recording, setRecording] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const recorderRef = useRef(null);
  const streamRef = useRef(null);
  const cancelledRef = useRef(false);
  const stepRef = useRef(0);

  const refresh = useCallback(async () => {
    try {
      const res = await fetch(SPEAKERS_ENDPOINT);
      if (res.ok) setState(await res.json());
    } catch {
      setState((s) => ({ ...s, available: false, status: "Serveur injoignable" }));
    }
    setLoaded(true);
  }, []);
  useEffect(() => { refresh(); }, [refresh]);

  const step = blobs.findIndex((b) => b === null); // the sentence to read next, -1 when all are recorded

  const stopTracks = () => {
    if (streamRef.current) streamRef.current.getTracks().forEach((t) => t.stop());
    streamRef.current = null;
  };

  const reset = () => {
    cancelledRef.current = true;
    if (recorderRef.current && recorderRef.current.state !== "inactive") recorderRef.current.stop();
    stopTracks();
    setRecording(false);
    setEnrolling(false);
    setName("");
    setBlobs([null, null, null]);
    setMessage("");
    setBusy(false);
  };

  const submit = async (all) => {
    setBusy(true);
    setMessage("");
    const form = new FormData();
    form.append("name", name);
    all.forEach((b, i) => form.append(`audio${i + 1}`, b, `voice${i + 1}.webm`));
    try {
      const res = await fetch(SPEAKERS_ENDPOINT, { method: "POST", body: form });
      const body = await res.json().catch(() => ({}));
      if (res.ok) {
        await refresh();
        reset();
        return;
      }
      if (body.error === "too_short") {
        // Only the recordings with too little speech are asked for again.
        const again = body.recordings || [];
        setBlobs(all.map((b, i) => (again.includes(i + 1) ? null : b)));
        setMessage(`Enregistrement trop court (2 s de voix au minimum) : recommence la phrase ${again.join(" et ")}.`);
      } else {
        // A name problem is fixed in place; the three recordings are kept.
        setBlobs(all.map((b, i) => (i === 2 ? null : b)));
        setMessage((body.message || `Erreur ${res.status}`) + " Corrige puis enregistre de nouveau la dernière phrase.");
      }
    } catch (e) {
      setMessage(`Serveur injoignable : ${e.message}`);
      setBlobs(all.map((b, i) => (i === 2 ? null : b)));
    }
    setBusy(false);
  };

  const startRecording = async () => {
    if (name.trim() === "") { setMessage("Entre d'abord le prénom."); return; }
    setMessage("");
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      streamRef.current = stream;
      const recorder = new MediaRecorder(stream);
      const chunks = [];
      stepRef.current = step;
      cancelledRef.current = false;
      recorder.ondataavailable = (e) => { if (e.data.size > 0) chunks.push(e.data); };
      recorder.onstop = () => {
        stopTracks();
        setRecording(false);
        if (cancelledRef.current) return;
        const next = blobs.map((b, i) => (i === stepRef.current ? new Blob(chunks, { type: "audio/webm" }) : b));
        setBlobs(next);
        if (next.every((b) => b !== null)) submit(next);
      };
      recorderRef.current = recorder;
      recorder.start();
      setRecording(true);
    } catch {
      setMessage("Accès au micro refusé. Autorise le micro pour enregistrer ta voix.");
    }
  };
  const stopRecording = () => {
    if (recorderRef.current && recorderRef.current.state !== "inactive") recorderRef.current.stop();
  };

  const rename = async (s) => {
    const next = window.prompt("Nouveau prénom", s.name);
    if (next === null || next.trim() === s.name) return;
    const res = await fetch(`${SPEAKERS_ENDPOINT}/${s.id}`, {
      method: "PATCH",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ name: next }),
    });
    if (!res.ok) setMessage((await res.json().catch(() => ({}))).message || `Erreur ${res.status}`);
    await refresh();
  };
  const remove = async (s) => {
    if (!window.confirm(`Supprimer la voix de « ${s.name} » ? Son empreinte vocale sera effacée.`)) return;
    const res = await fetch(`${SPEAKERS_ENDPOINT}/${s.id}`, { method: "DELETE" });
    if (!res.ok) setMessage((await res.json().catch(() => ({}))).message || `Erreur ${res.status}`);
    await refresh();
  };

  const mono = { fontFamily: "'JetBrains Mono', monospace" };
  const small = {
    ...mono,
    background: "rgba(255, 255, 255, 0.04)",
    border: "1px solid rgba(255, 255, 255, 0.12)",
    borderRadius: 8,
    color: "rgba(237, 233, 228, 0.75)",
    padding: "4px 12px",
    fontSize: 11,
    cursor: "pointer",
  };
  return (
    <div style={{ marginTop: 20, paddingTop: 16, borderTop: "1px solid rgba(255,255,255,0.06)" }}>
      <div style={{ ...mono, fontSize: 11, color: "rgba(237, 233, 228, 0.45)", letterSpacing: 1.2, textTransform: "uppercase", marginBottom: 10 }}>
        Voix reconnues
      </div>
      {loaded && !state.available && (
        <p style={{ margin: "0 0 10px", fontSize: 12, color: "rgba(239, 68, 68, 0.85)" }}>
          Reconnaissance des voix indisponible : {state.status}
        </p>
      )}
      {loaded && state.available && state.status && (
        <p style={{ margin: "0 0 10px", fontSize: 12, color: "rgba(239, 68, 68, 0.85)" }}>
          Voix enregistrées inutilisables : {state.status}
        </p>
      )}
      {loaded && state.speakers.length === 0 && (
        <p style={{ margin: "0 0 10px", fontSize: 12, color: "rgba(237,233,228,0.35)" }}>Aucune voix enregistrée.</p>
      )}
      {state.speakers.map((s) => (
        <div key={s.id} style={{ display: "flex", alignItems: "center", gap: 8, marginBottom: 6 }}>
          <span style={{ flex: 1, fontSize: 14 }}>{s.name}</span>
          <button style={small} onClick={() => rename(s)}>Renommer</button>
          <button style={small} onClick={() => remove(s)}>Supprimer</button>
        </div>
      ))}
      {!enrolling && state.available && (
        <button style={{ ...small, marginTop: 6 }} onClick={() => setEnrolling(true)}>Ajouter une voix</button>
      )}
      {enrolling && (
        <div style={{ marginTop: 10, background: "rgba(255,255,255,0.03)", border: "1px solid rgba(255,255,255,0.08)", borderRadius: 10, padding: 14 }}>
          <div style={{ fontSize: 12, color: "rgba(237,233,228,0.5)", marginBottom: 4 }}>Prénom</div>
          <input
            type="text"
            value={name}
            maxLength={40}
            disabled={busy || recording}
            onChange={(e) => setName(e.target.value)}
            style={{ width: "100%", boxSizing: "border-box", background: "rgba(0,0,0,0.3)", border: "1px solid rgba(255,255,255,0.08)", borderRadius: 8, padding: "8px 12px", color: "#ede9e4", ...mono, fontSize: 13, marginBottom: 12 }}
          />
          <div style={{ ...mono, fontSize: 10, letterSpacing: 1.5, textTransform: "uppercase", color: "rgba(56, 189, 248, 0.7)", marginBottom: 4 }}>
            Lis cette phrase à voix haute · {Math.min(Math.max(step, 0) + 1, 3)}/3
          </div>
          <div style={{ fontSize: 17, lineHeight: 1.5, marginBottom: 12 }}>{ENROLL_SENTENCES[Math.max(step, 0)]}</div>
          {message && <p style={{ margin: "0 0 10px", fontSize: 12, color: "rgba(251, 146, 60, 0.9)" }}>{message}</p>}
          <div style={{ display: "flex", gap: 8 }}>
            {!recording ? (
              <button style={small} disabled={busy || step < 0} onClick={startRecording}>Enregistrer</button>
            ) : (
              <button style={small} onClick={stopRecording}>Arrêter</button>
            )}
            <button style={small} onClick={reset}>Annuler</button>
          </div>
          <p style={{ margin: "10px 0 0", fontSize: 11, color: "rgba(237,233,228,0.35)" }}>
            Environ 3 secondes par phrase, dans le même environnement que d'habitude (même micro, même distance).
          </p>
        </div>
      )}
    </div>
  );
}

export default function Gemma4VoiceTranscriber() {
  const [isRecording, setIsRecording] = useState(false);
  const [isProcessing, setIsProcessing] = useState(false);
  const [isSpeaking, setIsSpeaking] = useState(false); // voice playing or about to
  const [liveText, setLiveText] = useState("");
  const [streamingText, setStreamingText] = useState("");
  const [streamingQuestion, setStreamingQuestion] = useState("");
  const [streamingSearches, setStreamingSearches] = useState([]); // queries the relay model searched
  const [streamingProposed, setStreamingProposed] = useState(""); // search Gemma asks to confirm
  // Token of the search Gemma proposed in the last answer: sent with the next
  // recording, which is the user's spoken reply.
  const pendingSearchRef = useRef("");
  const [transcripts, setTranscripts] = useState([]);
  const [error, setError] = useState(null);
  const [endpoint, setEndpoint] = useState("/transcribe");
  const [showSettings, setShowSettings] = useState(false);
  const [duration, setDuration] = useState(0);
  const [liveEnabled, setLiveEnabled] = useState(true);
  // "transcribe": return what was said. "answer": Gemma answers the spoken question.
  const [mode, setMode] = useState("transcribe");
  const [speakAnswers, setSpeakAnswers] = useState(true);
  // Ask Gemma for sound tags (laughs, sighs...) in spoken answers. Remembered.
  const [expressive, setExpressive] = useState(
    () => localStorage.getItem(EXPRESSIVE_STORAGE_KEY) !== "0", // on by default
  );
  useEffect(() => {
    localStorage.setItem(EXPRESSIVE_STORAGE_KEY, expressive ? "1" : "0");
  }, [expressive]);

  // Relay: Gemma writes the opening, a stronger model the rest. Remembered.
  const [handsFree, setHandsFree] = useState(() => localStorage.getItem(HANDS_FREE_STORAGE_KEY) === "1");
  useEffect(() => {
    localStorage.setItem(HANDS_FREE_STORAGE_KEY, handsFree ? "1" : "0");
  }, [handsFree]);
  // The checkbox only picks the mode; the microphone opens when the user
  // presses Écouter (never on its own when the page loads).
  const [listening, setListening] = useState(false);
  const [vadState, setVadState] = useState("off"); // off | listening | speech
  const [vadMeter, setVadMeter] = useState(null); // { level, floor, threshold } in dBFS
  const voiceDetected = handsFree && vadState === "speech"; // the voice is being sent for transcription
  // Hands-free, waiting for speech: blue (calm), not red, which reads as an
  // error or a recording in progress. Red stays for push-to-talk recording.
  const waitingForVoice = handsFree && listening && !voiceDetected && !isRecording;
  const [relay, setRelay] = useState(() => localStorage.getItem(RELAY_STORAGE_KEY) !== "0");
  useEffect(() => {
    localStorage.setItem(RELAY_STORAGE_KEY, relay ? "1" : "0");
  }, [relay]);
  // Web search for the relay model (on by default). Remembered.
  const [webSearch, setWebSearch] = useState(() => localStorage.getItem(WEB_SEARCH_STORAGE_KEY) !== "0");
  useEffect(() => {
    localStorage.setItem(WEB_SEARCH_STORAGE_KEY, webSearch ? "1" : "0");
  }, [webSearch]);
  // Conversation option (off by default, remembered): answers keep the earlier turns of
  // this page (memory only: a reload ends the conversation). gen changes when it is
  // started over, so an answer in flight is not recorded into the new conversation.
  // "Reconnaître les voix" (on by default, remembered): the server recognises who speaks and the assistant
  // calls them by name. previousSpeakerRef: speaker of the last completed answer, so a known speaker is
  // greeted only when it changes (empty at page load and after "Nouvelle conversation").
  const [recognizeOn, setRecognizeOn] = useState(() => localStorage.getItem(RECOGNIZE_STORAGE_KEY) !== "0");
  const previousSpeakerRef = useRef("");
  useEffect(() => {
    localStorage.setItem(RECOGNIZE_STORAGE_KEY, recognizeOn ? "1" : "0");
  }, [recognizeOn]);
  const [conversationOn, setConversationOn] = useState(() => localStorage.getItem(CONVERSATION_STORAGE_KEY) === "1");
  const conversationRef = useRef({ turns: [], gen: 0 });
  const conversationOnRef = useRef(conversationOn);
  conversationOnRef.current = conversationOn;
  const [turnCount, setTurnCount] = useState(0);
  const endConversation = useCallback(() => {
    const c = conversationRef.current;
    if (c.turns.length) setTranscripts((prev) => [{ id: `sep-${Date.now()}`, type: "separator" }, ...prev]);
    c.turns = [];
    c.gen += 1;
    previousSpeakerRef.current = ""; // the next known speaker is greeted again
    setTurnCount(0);
  }, []);
  useEffect(() => {
    localStorage.setItem(CONVERSATION_STORAGE_KEY, conversationOn ? "1" : "0");
    if (!conversationOn) endConversation(); // turning it off ends the conversation
  }, [conversationOn, endConversation]);

  // How the answer is cut for Voice Studio (see TTS_CHUNKING). Remembered.
  const [ttsChunking, setTtsChunking] = useState(() => {
    const saved = localStorage.getItem(CHUNKING_STORAGE_KEY);
    return TTS_CHUNKING.some(([id]) => id === saved) ? saved : "sentences";
  });
  const ttsChunkingRef = useRef(ttsChunking);
  useEffect(() => {
    ttsChunkingRef.current = ttsChunking;
    localStorage.setItem(CHUNKING_STORAGE_KEY, ttsChunking);
  }, [ttsChunking]);

  // Timing stats per message, keyed by entry id. TTS stats keep arriving
  // after the entry is added, while the answer is being read aloud.
  const [statsById, setStatsById] = useState({});
  const updateStats = useCallback((id, fn) => {
    setStatsById((prev) => ({ ...prev, [id]: fn(prev[id] || {}) }));
  }, []);
  const updateTts = useCallback(
    (id, fn) => updateStats(id, (s) => ({ ...s, tts: fn(s.tts || { count: 0, synthMs: [] }) })),
    [updateStats],
  );
  const stopTimeRef = useRef(0); // performance.now() when the user stopped recording

  // Voice Studio voice used to read answers. The list comes from the server's
  // /voices endpoint; the choice is remembered in localStorage.
  const [voices, setVoices] = useState([]);
  const [voicesError, setVoicesError] = useState(null);
  const [voice, setVoice] = useState(() => localStorage.getItem(VOICE_STORAGE_KEY) || "");
  const voiceRef = useRef(voice);
  useEffect(() => {
    voiceRef.current = voice;
    if (voice) localStorage.setItem(VOICE_STORAGE_KEY, voice);
  }, [voice]);

  const loadVoices = useCallback(async () => {
    setVoicesError(null);
    try {
      const res = await fetch(VOICES_ENDPOINT);
      const data = await res.json().catch(() => ({}));
      if (!res.ok) throw new Error(data.error || `HTTP ${res.status}`);
      const list = data.voices || [];
      setVoices(list);
      // No saved choice yet, or one the server no longer allows: use its default.
      setVoice((current) =>
        current && (list.length === 0 || list.some((v) => v.id === current))
          ? current
          : data.default || "default",
      );
    } catch (e) {
      setVoicesError(`Voix indisponibles : ${e.message}`);
      setVoice((current) => current || "default");
    }
  }, []);
  useEffect(() => {
    loadVoices();
  }, [loadVoices]);

  // Read text aloud with Voice Studio (via the server's /speak endpoint),
  // chunk by chunk while the answer streams in.
  // - Voice Studio runs one generation and queues one more, so at most
  //   TTS_MAX_IN_FLIGHT requests are sent at once. Sentences that arrive
  //   while both slots are busy are merged into one request: fewer, longer
  //   chunks sound more natural than many short ones.
  // - Playback goes through the Web Audio API: each chunk is trimmed of its
  //   leading/trailing silence and scheduled right after the previous one,
  //   with no gap from starting a new <audio> element.
  const spokenUpToRef = useRef(0);
  const ttsQueueRef = useRef(Promise.resolve()); // keeps scheduling in order
  const ttsGenRef = useRef(0); // bumped by stopSpeaking() to drop queued audio
  const ttsAbortRef = useRef(new AbortController());
  const ttsCtxRef = useRef(null);
  const ttsSourcesRef = useRef(new Set());
  const ttsEndRef = useRef({ time: 0, msgId: null }); // where scheduled audio ends
  const ttsInFlightRef = useRef(0);
  const ttsPendingRef = useRef([]); // [{ text, msg }] not requested yet
  const pumpTtsRef = useRef(() => {});
  const ttsOutstandingRef = useRef(0); // chunks requested but not yet scheduled
  const currentMsgRef = useRef(null); // id of the answer being received
  const mutedMsgRef = useRef(null); // answer whose voice the user stopped

  // Whether anything is playing, being synthesized or waiting to be.
  const refreshSpeaking = useCallback(() => {
    setIsSpeaking(
      ttsSourcesRef.current.size > 0 || ttsPendingRef.current.length > 0 || ttsOutstandingRef.current > 0,
    );
  }, []);

  const getTtsContext = useCallback(() => {
    if (!ttsCtxRef.current) {
      ttsCtxRef.current = new (window.AudioContext || window.webkitAudioContext)();
    }
    if (ttsCtxRef.current.state === "suspended") ttsCtxRef.current.resume();
    return ttsCtxRef.current;
  }, []);

  const stopSpeaking = useCallback(() => {
    ttsGenRef.current += 1;
    ttsAbortRef.current.abort();
    ttsAbortRef.current = new AbortController();
    ttsPendingRef.current = [];
    for (const source of ttsSourcesRef.current) {
      try {
        source.stop();
      } catch {}
    }
    ttsSourcesRef.current.clear();
    ttsEndRef.current = { time: 0, msgId: null };
    ttsQueueRef.current = Promise.resolve();
    ttsOutstandingRef.current = 0;
    setIsSpeaking(false);
  }, []);

  // Stop button: silence the voice and drop the rest of the current answer
  // (its text keeps streaming on screen).
  const stopVoice = useCallback(() => {
    mutedMsgRef.current = currentMsgRef.current;
    stopSpeaking();
  }, [stopSpeaking]);

  // Load the TTS model (and this voice) on the GPU before the first answer:
  // the first synthesis after a model load takes several seconds.
  useEffect(() => {
    if (mode !== "answer" || !speakAnswers || !voice) return;
    fetch(TTS_ENDPOINT, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ text: "Bonjour.", voice }),
    }).catch(() => {});
  }, [mode, speakAnswers, voice]);

  // Fetch the WAV for one chunk. msg: { id, tStop } of the message, for stats.
  const synthesize = useCallback(async (text, msg, signal) => {
    const tRequest = performance.now();
    const res = await fetch(TTS_ENDPOINT, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ text, voice: voiceRef.current || undefined }),
      signal,
    });
    if (!res.ok) {
      let message = `HTTP ${res.status}`;
      try {
        message = (await res.json()).error || message;
      } catch {}
      throw new Error(message);
    }
    const data = await res.arrayBuffer();
    const synthMs = performance.now() - tRequest;
    if (msg) updateTts(msg.id, (t) => ({ ...t, count: t.count + 1, synthMs: [...t.synthMs, synthMs] }));
    return data;
  }, [updateTts]);

  // Schedule one chunk's audio right after what is already scheduled.
  const playChunk = useCallback(async (audioPromise, text, msg, gen) => {
    let data;
    try {
      data = await audioPromise;
    } catch (e) {
      if (gen === ttsGenRef.current && e.name !== "AbortError") setError(`TTS: ${e.message}`);
      return;
    }
    if (gen !== ttsGenRef.current) return;
    const ctx = getTtsContext();
    let buffer;
    try {
      buffer = trimSilence(ctx, await ctx.decodeAudioData(data));
    } catch (e) {
      setError(`TTS: ${e.message}`);
      return;
    }
    if (gen !== ttsGenRef.current) return;

    const now = ctx.currentTime;
    const earliest = now + TTS_START_DELAY_S;
    const prev = ttsEndRef.current;
    const startAt = Math.max(earliest, prev.time);
    const source = ctx.createBufferSource();
    source.buffer = buffer;
    const gain = ctx.createGain();
    const level = loudnessGain(buffer);
    const end = startAt + buffer.duration;
    gain.gain.setValueAtTime(0, startAt);
    gain.gain.linearRampToValueAtTime(level, startAt + TTS_FADE_IN_S);
    gain.gain.setValueAtTime(level, Math.max(startAt + TTS_FADE_IN_S, end - TTS_FADE_OUT_S));
    gain.gain.linearRampToValueAtTime(0, end);
    source.connect(gain).connect(ctx.destination);
    source.onended = () => {
      ttsSourcesRef.current.delete(source);
      refreshSpeaking();
    };
    ttsSourcesRef.current.add(source);
    source.start(startAt);
    const pause = /[,;:]$/.test(text) ? TTS_CLAUSE_PAUSE_S : TTS_SENTENCE_PAUSE_S;
    ttsEndRef.current = { time: startAt + buffer.duration + pause, msgId: msg?.id ?? null };

    if (msg) {
      const firstSoundMs = performance.now() + (startAt - now) * 1000 - msg.tStop;
      // The player ran dry and waited for this chunk.
      const stallMs = prev.msgId === msg.id && earliest > prev.time ? (earliest - prev.time) * 1000 : 0;
      updateTts(msg.id, (t) => ({
        ...t,
        audioMs: (t.audioMs || 0) + buffer.duration * 1000,
        ...(t.firstAudioMs == null ? { firstAudioMs: firstSoundMs } : { stallMs: (t.stallMs || 0) + stallMs }),
      }));
    }
  }, [getTtsContext, updateTts, refreshSpeaking]);

  // Send waiting text to Voice Studio while a slot is free, merging what
  // has piled up into a single request.
  const pumpTts = useCallback(() => {
    const pending = ttsPendingRef.current;
    while (ttsInFlightRef.current < TTS_MAX_IN_FLIGHT && pending.length) {
      const { msg } = pending[0];
      let text = pending.shift().text;
      while (
        pending.length &&
        pending[0].msg === msg &&
        text.length + 1 + pending[0].text.length <= TTS_MAX_CHUNK_CHARS
      ) {
        text += " " + pending.shift().text;
      }
      const gen = ttsGenRef.current;
      ttsInFlightRef.current += 1;
      const audio = synthesize(text, msg, ttsAbortRef.current.signal).finally(() => {
        ttsInFlightRef.current -= 1;
        pumpTtsRef.current();
      });
      audio.catch(() => {}); // handled in playChunk
      ttsOutstandingRef.current += 1;
      ttsQueueRef.current = ttsQueueRef.current
        .then(() => playChunk(audio, text, msg, gen))
        .finally(() => {
          if (gen === ttsGenRef.current) ttsOutstandingRef.current -= 1;
          refreshSpeaking();
        });
    }
  }, [synthesize, playChunk, refreshSpeaking]);
  pumpTtsRef.current = pumpTts;

  const enqueueSpeech = useCallback((text, msg) => {
    if (msg && msg.id === mutedMsgRef.current) return; // the user stopped this answer
    getTtsContext(); // create/resume the audio context early
    ttsPendingRef.current.push({ text, msg });
    setIsSpeaking(true);
    pumpTts();
  }, [getTtsContext, pumpTts]);

  // Cut the streamed answer into chunks to synthesize, per ttsChunking:
  // - "block": the whole answer once it is complete.
  // - "first": the first sentence as soon as it is written, then the rest
  //   of the answer in one chunk once it is complete.
  // - "sentences": the first chunk stops at the first clause (comma, etc.)
  //   so the first sound comes as early as possible, then one per sentence.
  const speakNewSentences = useCallback((full, final, msg) => {
    let pending = full.slice(spokenUpToRef.current);
    const emit = (length) => {
      const text = pending.slice(0, length).trim();
      spokenUpToRef.current += length;
      pending = pending.slice(length);
      if (text) enqueueSpeech(text, msg);
    };
    const wordCount = (s) => s.trim().split(/\s+/).filter(Boolean).length;

    const chunking = ttsChunkingRef.current;
    if (chunking === "first" && spokenUpToRef.current === 0) {
      const m = /[.!?…](?=\s)/.exec(pending);
      if (m) emit(m.index + 1);
    }

    // Rest in one request once the answer is complete. Voice Studio accepts
    // up to 4096 characters: a longer text is cut at the last sentence end
    // that fits.
    if (chunking === "block" || chunking === "first") {
      if (!final) return;
      while (pending.length > ONE_SHOT_MAX_CHARS) {
        const head = pending.slice(0, ONE_SHOT_MAX_CHARS);
        const cut = Math.max(...[...head.matchAll(/[.!?…](?=\s)/g)].map((m) => m.index + 1), 0);
        emit(cut || ONE_SHOT_MAX_CHARS);
      }
      emit(pending.length);
      return;
    }

    if (spokenUpToRef.current === 0) {
      let emitted = false;
      for (const m of pending.matchAll(/[,;:.!?…](?=\s)/g)) {
        if (wordCount(pending.slice(0, m.index + 1)) >= FIRST_CHUNK_MIN_WORDS) {
          emit(m.index + 1);
          emitted = true;
          break;
        }
      }
      // No punctuation yet in a long opening: cut after a few words anyway.
      if (!emitted && !final) {
        const words = [...pending.matchAll(/\S+/g)];
        if (words.length > FIRST_CHUNK_MAX_WORDS) {
          const last = words[FIRST_CHUNK_MAX_WORDS - 1];
          emit(last.index + last[0].length);
        }
      }
    }
    let m;
    while ((m = /[.!?…](?=\s)/.exec(pending))) emit(m.index + 1);
    if (final) emit(pending.length);
  }, [enqueueSpeech]);

  const mediaRecorderRef = useRef(null);
  const chunksRef = useRef([]);
  const streamRef = useRef(null);
  const analyserRef = useRef(null);
  const timerRef = useRef(null);
  const liveIntervalRef = useRef(null);
  const liveAbortRef = useRef(null);
  const liveInFlightRef = useRef(false);
  const captureCtxRef = useRef(null);

  // Send accumulated audio for live transcription
  const sendLiveChunk = useCallback(async () => {
    if (liveInFlightRef.current || chunksRef.current.length === 0) return;

    // Abort any previous request
    if (liveAbortRef.current) liveAbortRef.current.abort();
    const controller = new AbortController();
    liveAbortRef.current = controller;
    liveInFlightRef.current = true;

    const blob = new Blob([...chunksRef.current], { type: "audio/webm" });
    try {
      const text = await transcribeWithGemma4(
        blob,
        endpoint,
        (partial) => setLiveText(partial),
        controller.signal,
      );
      if (text) setLiveText(text);
    } catch (e) {
      // Ignore errors during live — final transcription will catch up
    } finally {
      liveInFlightRef.current = false;
    }
  }, [endpoint]);

  // Send a recorded question and play/show the answer.
  // input: the recording (Blob); Gemma transcribes it.
  const answerAbortRef = useRef(null);
  const processAudio = useCallback(async (input) => {
    const msg = { id: `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`, tStop: stopTimeRef.current };
    setIsProcessing(true);
    setStreamingText("");
    setStreamingQuestion("");
    setStreamingSearches([]);
    setStreamingProposed("");
    const confirmSearch = pendingSearchRef.current;
    pendingSearchRef.current = ""; // a reply is used once
    let proposedSearch = "";
    const speak = mode === "answer" && speakAnswers;
    spokenUpToRef.current = 0;
    let question = "";
    let answerFrom = null;
    const history = mode === "answer" && conversationOn ? [...conversationRef.current.turns] : null;
    const gen = conversationRef.current.gen;
    let speaker = null;
    const searches = [];
    currentMsgRef.current = msg.id;
    answerAbortRef.current?.abort(); // a newer question replaces the old one
    const controller = new AbortController();
    answerAbortRef.current = controller;
    const stopToRequestMs = performance.now() - msg.tStop;
    if (speak) updateTts(msg.id, (t) => ({ ...t, voice: voiceRef.current }));
    try {
      const onToken = (partial) => {
        setStreamingText(stripSoundTags(partial));
        if (speak) speakNewSentences(partial, false, msg);
      };
      const onQuestion = (q) => {
        question = q;
        setStreamingQuestion(q);
      };
      const onStats = (s) => {
        answerFrom = s.answer_from || answerFrom;
        updateStats(msg.id, (prev) => ({ ...prev, ...s, stop_to_request_ms: stopToRequestMs }));
      };
      const onSearch = (q) => {
        searches.push(q);
        setStreamingSearches([...searches]);
      };
      const onSpeaker = (s) => {
        speaker = s;
      };
      const onConfirm = ({ token, query }) => {
        pendingSearchRef.current = token || "";
        proposedSearch = query || "";
        setStreamingProposed(proposedSearch);
      };
      const text = await transcribeWithGemma4(
        input,
        endpoint,
        onToken,
        controller.signal,
        mode,
        onQuestion,
        onStats,
        speak && expressive,
        mode === "answer" && relay,
        webSearch,
        onSearch,
        confirmSearch,
        onConfirm,
        history,
        mode === "answer" && recognizeOn,
        previousSpeakerRef.current,
        onSpeaker,
      );
      if (text && speak) speakNewSentences(text, true, msg);
      if (text) {
        const shown = stripSoundTags(text);
        // Conversation: remember the turn unless the conversation was started over (or the
        // option turned off) meanwhile, or the answer was made from the audio.
        let turn;
        const c = conversationRef.current;
        if (history && conversationOnRef.current && gen === c.gen && question && answerFrom === "text") {
          c.turns.push({ user: question, assistant: shown });
          turn = c.turns.length;
          setTurnCount(turn);
        }
        // Who spoke last (greeting only when it changes); not updated if the conversation was started over meanwhile.
        if (mode === "answer" && gen === c.gen) previousSpeakerRef.current = nextPreviousSpeaker(previousSpeakerRef.current, speaker);
        const entry = mode === "answer"
          ? { id: msg.id, question, searches, proposedSearch, answer: shown, turn, speakerName: speaker?.id ? speaker.name : null }
          : { id: msg.id, text };
        setTranscripts((prev) => [entry, ...prev]);
      }
      setStreamingText("");
      setStreamingQuestion("");
      setStreamingSearches([]);
      setStreamingProposed("");
      setLiveText("");
    } catch (e) {
      if (e.name === "AbortError") return; // replaced by a newer question
      setError(e.message);
      setStreamingText("");
      setStreamingQuestion("");
      setStreamingSearches([]);
      setStreamingProposed("");
    } finally {
      if (currentMsgRef.current === msg.id) setIsProcessing(false);
    }
  }, [endpoint, mode, speakAnswers, expressive, relay, webSearch, conversationOn, recognizeOn, speakNewSentences, updateStats, updateTts]);
  const processAudioRef = useRef(processAudio);
  processAudioRef.current = processAudio;

  // Hands-free mode: keep the microphone open and watch its level. Speech
  // stops the voice (and any answer still coming); a pause sends what was
  // said. The browser's echo cancellation removes most of the assistant's
  // own voice; the threshold is raised while it talks for what is left
  // (headphones avoid the problem entirely).
  const isSpeakingRef = useRef(false);
  isSpeakingRef.current = isSpeaking;
  const vadAnalyserRef = useRef(null);
  useEffect(() => {
    if (!handsFree || !listening) return;
    let stopped = false;
    let stream, ctx;
    (async () => {
      try {
        stream = await navigator.mediaDevices.getUserMedia({
          audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true },
        });
      } catch {
        setError("Microphone access denied. Please allow microphone permissions.");
        setListening(false);
        return;
      }
      if (stopped) {
        stream.getTracks().forEach((t) => t.stop());
        return;
      }
      const capture = createCaptureContext(stream);
      ctx = capture.ctx;
      const source = capture.source;
      const analyser = ctx.createAnalyser();
      analyser.fftSize = 256;
      source.connect(analyser);
      vadAnalyserRef.current = analyser;
      // ScriptProcessor only runs when connected to the output: through a muted gain.
      const proc = ctx.createScriptProcessor(1024, 1, 1);
      const mute = ctx.createGain();
      mute.gain.value = 0;
      source.connect(proc);
      proc.connect(mute).connect(ctx.destination);

      let floorDb = null; // background noise level (dBFS), set from the first frames
      let warmupMs = 0;
      let levelDb = -90; // short-term smoothed level
      let speechPeakDb = -90; // loudest smoothed level of the speech in progress
      let preroll = [];
      let prerollMs = 0;
      let frames = [];
      let loudMs = 0;
      let speechMs = 0;
      let silenceMs = 0;
      let prerollAtStartMs = 0; // part of speechMs that is pre-roll, not voice
      let inSpeech = false;
      let lastMeterAt = 0;
      setVadState("listening");

      proc.onaudioprocess = (e) => {
        const data = Float32Array.from(e.inputBuffer.getChannelData(0));
        const frameMs = (data.length / ctx.sampleRate) * 1000;
        let sum = 0;
        for (let i = 0; i < data.length; i++) sum += data[i] * data[i];
        const db = 10 * Math.log10(sum / data.length + 1e-12);
        levelDb = levelDb * 0.6 + db * 0.4;

        // Noise floor: down quickly (~0.3 s) on quieter frames, so it sits at the
        // noise's average rather than its dips (irregular noise then stays
        // under the start threshold); up
        // slowly when everything stays louder. Frozen upward during speech,
        // so a long sentence never raises it to the voice's level.
        const fDb = Math.max(db, VAD_FLOOR_MIN_DB);
        if (floorDb === null) floorDb = fDb;
        else if (fDb < floorDb) floorDb += (fDb - floorDb) * 0.15;
        else if (!inSpeech) floorDb += Math.min(fDb - floorDb, (VAD_FLOOR_RISE_DB_PER_S * frameMs) / 1000);

        const startThreshold =
          Math.max(VAD_MIN_START_DB, floorDb + VAD_START_ABOVE_FLOOR_DB) +
          (isSpeakingRef.current ? VAD_ECHO_EXTRA_DB : 0);
        // Quiet = near the noise floor, or far below the speaker's own level
        // (catches a floor that was misjudged).
        const endThreshold = Math.max(
          VAD_MIN_START_DB,
          floorDb + VAD_END_ABOVE_FLOOR_DB,
          speechPeakDb - VAD_END_BELOW_SPEECH_DB, // -90 - 20 outside speech: no effect
        );
        const now = performance.now();
        if (now - lastMeterAt > 250) {
          lastMeterAt = now;
          setVadMeter({ level: levelDb, floor: floorDb, threshold: inSpeech ? endThreshold : startThreshold });
        }

        if (!inSpeech) {
          preroll.push(data);
          prerollMs += frameMs;
          while (prerollMs > VAD_PREROLL_MS && preroll.length > 1) {
            prerollMs -= frameMs;
            preroll.shift();
          }
          if (warmupMs < VAD_WARMUP_MS) {
            warmupMs += frameMs; // still learning the room
            return;
          }
          loudMs = db > startThreshold ? loudMs + frameMs : 0;
          if (loudMs >= VAD_START_MS) {
            inSpeech = true;
            frames = preroll;
            speechMs = prerollMs;
            prerollAtStartMs = prerollMs;
            silenceMs = 0;
            preroll = [];
            prerollMs = 0;
            loudMs = 0;
            speechPeakDb = levelDb;
            stopVoice();
            setVadState("speech");
          }
          return;
        }

        frames.push(data);
        speechMs += frameMs;
        speechPeakDb = Math.max(speechPeakDb, levelDb);
        silenceMs = db < endThreshold ? silenceMs + frameMs : 0;
        if (silenceMs >= VAD_END_SILENCE_MS || speechMs >= VAD_MAX_SPEECH_MS) {
          inSpeech = false;
          setVadState("listening");
          // Voice only: the detection time counts, the pre-roll before it doesn't.
          const spokenMs = speechMs - prerollAtStartMs - silenceMs + VAD_START_MS;
          if (spokenMs >= VAD_MIN_SPEECH_MS) {
            // Latency counts from the real end of speech, including the pause wait.
            stopTimeRef.current = performance.now() - silenceMs;
            processAudioRef.current(framesToWav(frames, ctx.sampleRate));
          }
          frames = [];
          speechPeakDb = -90;
        }
      };
    })();
    return () => {
      stopped = true;
      vadAnalyserRef.current = null;
      setVadState("off");
      setVadMeter(null);
      if (stream) stream.getTracks().forEach((t) => t.stop());
      if (ctx) ctx.close();
    };
  }, [handsFree, listening, stopVoice]);

  const startRecording = useCallback(async () => {
    setError(null);
    setLiveText("");
    stopSpeaking();
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      streamRef.current = stream;

      // Set up analyser for visualization
      const { ctx: audioCtx, source } = createCaptureContext(stream);
      captureCtxRef.current = audioCtx;
      const analyser = audioCtx.createAnalyser();
      analyser.fftSize = 256;
      source.connect(analyser);
      analyserRef.current = analyser;

      const mediaRecorder = new MediaRecorder(stream);
      mediaRecorderRef.current = mediaRecorder;
      chunksRef.current = [];

      mediaRecorder.ondataavailable = (e) => {
        if (e.data.size > 0) chunksRef.current.push(e.data);
      };

      mediaRecorder.onstop = async () => {
        // Stop live transcription
        clearInterval(liveIntervalRef.current);
        if (liveAbortRef.current) liveAbortRef.current.abort();
        liveInFlightRef.current = false;

        if (cancelRecordingRef.current) {
          cancelRecordingRef.current = false; // the stop button discards the recording
          return;
        }
        processAudioRef.current(new Blob(chunksRef.current, { type: "audio/webm" }));
      };

      mediaRecorder.start(250);
      setIsRecording(true);
      setDuration(0);
      timerRef.current = setInterval(() => setDuration((d) => d + 1), 1000);

      // Start live transcription interval (transcribe mode only: answering
      // a half-finished question every few seconds makes no sense).
      if (liveEnabled && mode === "transcribe") {
        liveIntervalRef.current = setInterval(() => sendLiveChunk(), LIVE_INTERVAL_MS);
      }
    } catch (e) {
      setError("Microphone access denied. Please allow microphone permissions.");
    }
  }, [liveEnabled, sendLiveChunk, mode, stopSpeaking]);
  const stopRecording = useCallback(() => {
    stopTimeRef.current = performance.now();
    clearInterval(timerRef.current);
    clearInterval(liveIntervalRef.current);
    if (liveAbortRef.current) liveAbortRef.current.abort();
    if (mediaRecorderRef.current && mediaRecorderRef.current.state !== "inactive") {
      mediaRecorderRef.current.stop();
    }
    if (streamRef.current) {
      streamRef.current.getTracks().forEach((t) => t.stop());
    }
    if (captureCtxRef.current) {
      captureCtxRef.current.close();
      captureCtxRef.current = null;
    }
    analyserRef.current = null;
    setIsRecording(false);
  }, []);

  // Stop button (and Escape): stop everything going on. The voice goes
  // quiet, the answer being generated is dropped, a recording in progress is
  // discarded (not sent) and hands-free listening is turned off.
  const cancelRecordingRef = useRef(false);
  const stopAll = useCallback(() => {
    stopVoice();
    if (isRecording) {
      cancelRecordingRef.current = true;
      stopRecording();
    }
    if (answerAbortRef.current) {
      answerAbortRef.current.abort();
      answerAbortRef.current = null;
      currentMsgRef.current = null;
      setIsProcessing(false);
      setStreamingText("");
      setStreamingQuestion("");
    }
    setListening(false);
  }, [stopVoice, isRecording, stopRecording]);
  const somethingToStop = isSpeaking || isProcessing || isRecording || listening;

  useEffect(() => {
    const onKey = (e) => {
      if (e.key === "Escape") stopAll();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [stopAll]);

  const formatTime = (s) =>
    `${String(Math.floor(s / 60)).padStart(2, "0")}:${String(s % 60).padStart(2, "0")}`;

  return (
    <div
      style={{
        minHeight: "100vh",
        background: "linear-gradient(160deg, #0f0f13 0%, #1a1a24 40%, #12121a 100%)",
        color: "#ede9e4",
        fontFamily: "'Source Serif 4', Georgia, serif",
        display: "flex",
        flexDirection: "column",
        alignItems: "center",
        padding: "40px 20px 60px",
      }}
    >
      <style>{`
        @import url('https://fonts.googleapis.com/css2?family=JetBrains+Mono:wght@300;400;500&family=Source+Serif+4:ital,opsz,wght@0,8..60,300;0,8..60,400;0,8..60,600;1,8..60,400&family=Outfit:wght@300;500;700;900&display=swap');

        @keyframes fadeSlideIn {
          from { opacity: 0; transform: translateY(12px); }
          to { opacity: 1; transform: translateY(0); }
        }
        @keyframes pulseGlow {
          0%, 100% { box-shadow: 0 0 30px rgba(239, 68, 68, 0.25), 0 0 60px rgba(239, 68, 68, 0.1); }
          50% { box-shadow: 0 0 40px rgba(239, 68, 68, 0.4), 0 0 80px rgba(239, 68, 68, 0.15); }
        }
        @keyframes pulseGlowGreen {
          0%, 100% { box-shadow: 0 0 30px rgba(34, 197, 94, 0.3), 0 0 60px rgba(34, 197, 94, 0.12); }
          50% { box-shadow: 0 0 44px rgba(34, 197, 94, 0.5), 0 0 88px rgba(34, 197, 94, 0.2); }
        }
        @keyframes spin {
          to { transform: rotate(360deg); }
        }
        @keyframes shimmer {
          0% { background-position: -200% 0; }
          100% { background-position: 200% 0; }
        }
      `}</style>

      {/* Header */}
      <div style={{ textAlign: "center", marginBottom: 48, maxWidth: 600 }}>
        <div
          style={{
            fontFamily: "'JetBrains Mono', monospace",
            fontSize: 11,
            letterSpacing: 4,
            textTransform: "uppercase",
            color: "rgba(251, 146, 60, 0.6)",
            marginBottom: 14,
          }}
        >
          Powered by Gemma 4
        </div>
        <h1
          style={{
            fontFamily: "'Outfit', sans-serif",
            fontSize: 44,
            fontWeight: 900,
            margin: "0 0 12px",
            background: "linear-gradient(135deg, #fb923c 0%, #e879f9 50%, #38bdf8 100%)",
            WebkitBackgroundClip: "text",
            WebkitTextFillColor: "transparent",
            lineHeight: 1.1,
          }}
        >
          Personal Assistant Voicechat
        </h1>
        <p
          style={{
            fontSize: 16,
            color: "rgba(237, 233, 228, 0.5)",
            margin: 0,
            lineHeight: 1.6,
          }}
        >
          Record speech and transcribe it using Gemma 4's native audio
          understanding. Works with E2B and E4B models.
        </p>
      </div>

      {/* Mode selector: transcribe vs. answer */}
      <div style={{ display: "flex", flexDirection: "column", alignItems: "center", gap: 10, marginBottom: 20 }}>
        <div
          style={{
            display: "flex",
            background: "rgba(255,255,255,0.04)",
            border: "1px solid rgba(255,255,255,0.08)",
            borderRadius: 10,
            padding: 4,
          }}
        >
          {[
            ["transcribe", "Transcrire"],
            ["answer", "Répondre"],
          ].map(([value, label]) => (
            <button
              key={value}
              onClick={() => setMode(value)}
              disabled={isRecording || isProcessing}
              style={{
                border: "none",
                borderRadius: 7,
                padding: "8px 18px",
                fontFamily: "'JetBrains Mono', monospace",
                fontSize: 12,
                letterSpacing: 0.5,
                cursor: isRecording || isProcessing ? "not-allowed" : "pointer",
                background: mode === value ? "rgb(251, 146, 60)" : "transparent",
                color: mode === value ? "#0f0f13" : "rgba(237, 233, 228, 0.6)",
                fontWeight: mode === value ? 600 : 400,
              }}
            >
              {label}
            </button>
          ))}
        </div>
        <label
          title="Le micro reste ouvert : quand tu parles, la voix s'arrête et l'enregistrement commence ; quand tu fais une pause, ta question est envoyée. Avec des haut-parleurs, l'annulation d'écho du navigateur évite que la voix de l'assistant se déclenche elle-même ; un casque est plus sûr."
          style={{
            fontFamily: "'JetBrains Mono', monospace",
            fontSize: 11,
            color: "rgba(237, 233, 228, 0.55)",
            display: "flex",
            alignItems: "center",
            gap: 8,
            cursor: "pointer",
          }}
        >
          <input
            type="checkbox"
            checked={handsFree}
            onChange={(e) => {
              if (e.target.checked && isRecording) stopRecording();
              setHandsFree(e.target.checked);
              if (!e.target.checked) setListening(false);
            }}
          />
          Mains libres (détection de la voix)
        </label>
        {mode === "answer" && (
          <label
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.55)",
              display: "flex",
              alignItems: "center",
              gap: 8,
              cursor: "pointer",
            }}
          >
            <input
              type="checkbox"
              checked={speakAnswers}
              onChange={(e) => {
                setSpeakAnswers(e.target.checked);
                if (!e.target.checked) stopSpeaking();
              }}
            />
            Lire la réponse à voix haute
          </label>
        )}
        {mode === "answer" && (
          <label
            title="Gemma écrit le début de la réponse (premier mot très rapide). Pendant qu'il est lu, un modèle plus intelligent (CONTINUE_MODEL dans .env) écrit la suite. Une réponse courte reste entièrement à Gemma."
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.55)",
              display: "flex",
              alignItems: "center",
              gap: 8,
              cursor: "pointer",
            }}
          >
            <input type="checkbox" checked={relay} onChange={(e) => setRelay(e.target.checked)} />
            Relais modèle avancé
          </label>
        )}
        {mode === "answer" && relay && (
          <label
            title="Le modèle avancé peut chercher sur le web quand la question demande une information récente (actualités, météo, prix…). Il décide seul ; une recherche ajoute 1 à 3 s. Nécessite WEB_SEARCH_TOOL dans .env."
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.55)",
              display: "flex",
              alignItems: "center",
              gap: 8,
              cursor: "pointer",
            }}
          >
            <input type="checkbox" checked={webSearch} onChange={(e) => setWebSearch(e.target.checked)} />
            Recherche web
          </label>
        )}
        {mode === "answer" && (
          <label
            title="L'assistant se souvient des questions et réponses précédentes de cette page, comme ChatGPT, Gemini ou Claude : tu peux poser des questions de suivi (« Et pourquoi ? »). Décoché : chaque question est traitée seule."
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.55)",
              display: "flex",
              alignItems: "center",
              gap: 8,
              cursor: "pointer",
            }}
          >
            <input type="checkbox" checked={conversationOn} onChange={(e) => setConversationOn(e.target.checked)} />
            Conversation
          </label>
        )}
        {mode === "answer" && (
          <label
            title="L'assistant reconnaît ta voix (parmi celles enregistrées dans les réglages, « Voix reconnues ») et t'appelle par ton prénom : en début de conversation et quand la personne change. Une voix inconnue reçoit quand même une réponse, sans prénom. Les empreintes vocales restent sur le serveur."
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.55)",
              display: "flex",
              alignItems: "center",
              gap: 8,
              cursor: "pointer",
            }}
          >
            <input type="checkbox" checked={recognizeOn} onChange={(e) => setRecognizeOn(e.target.checked)} />
            Reconnaître les voix
          </label>
        )}
        {mode === "answer" && conversationOn && turnCount > 0 && (
          <button
            onClick={endConversation}
            title="Oublier la conversation : la prochaine question repart de zéro."
            style={{
              background: "rgba(255, 255, 255, 0.04)",
              border: "1px solid rgba(255, 255, 255, 0.12)",
              borderRadius: 8,
              color: "rgba(237, 233, 228, 0.75)",
              padding: "4px 12px",
              fontSize: 11,
              cursor: "pointer",
              fontFamily: "'JetBrains Mono', monospace",
            }}
          >
            Nouvelle conversation
          </button>
        )}
        {mode === "answer" && speakAnswers && (
          <label
            title="Gemma ajoute dans sa réponse des balises que Voice Studio transforme en sons : rire, soupir, surprise, hésitation. Elles sont masquées dans le texte affiché."
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.55)",
              display: "flex",
              alignItems: "center",
              gap: 8,
              cursor: "pointer",
            }}
          >
            <input type="checkbox" checked={expressive} onChange={(e) => setExpressive(e.target.checked)} />
            Expressions (rires, soupirs…)
          </label>
        )}
        {mode === "answer" && speakAnswers && (
          <label
            title={TTS_CHUNKING.find(([id]) => id === ttsChunking)?.[2]}
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.55)",
              display: "flex",
              alignItems: "center",
              gap: 8,
            }}
          >
            Découpage
            <select
              value={ttsChunking}
              onChange={(e) => setTtsChunking(e.target.value)}
              style={{
                background: "rgba(255,255,255,0.06)",
                color: "#ede9e4",
                border: "1px solid rgba(255,255,255,0.12)",
                borderRadius: 6,
                padding: "5px 8px",
                fontFamily: "'JetBrains Mono', monospace",
                fontSize: 11,
              }}
            >
              {TTS_CHUNKING.map(([id, label, help]) => (
                <option key={id} value={id} title={help} style={{ background: "#1a1a24" }}>
                  {label}
                </option>
              ))}
            </select>
          </label>
        )}
        {/* Few allowed voices (VOICE_STUDIO_VOICES on the server): radio buttons. */}
        {mode === "answer" && speakAnswers && voices.length > 0 && voices.length <= MAX_RADIO_VOICES && (
          <div
            role="radiogroup"
            aria-label="Voix"
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.55)",
              display: "flex",
              alignItems: "center",
              gap: 14,
            }}
          >
            Voix
            {voices.map((v) => (
              <label key={v.id} style={{ display: "flex", alignItems: "center", gap: 6, cursor: "pointer" }}>
                <input
                  type="radio"
                  name="voice"
                  value={v.id}
                  checked={voice === v.id}
                  onChange={() => setVoice(v.id)}
                />
                {v.name}
              </label>
            ))}
          </div>
        )}
        {mode === "answer" && speakAnswers && !(voices.length > 0 && voices.length <= MAX_RADIO_VOICES) && (
          <label
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.55)",
              display: "flex",
              alignItems: "center",
              gap: 8,
            }}
          >
            Voix
            <select
              value={voice}
              onChange={(e) => setVoice(e.target.value)}
              disabled={voicesError !== null && voices.length === 0}
              style={{
                background: "rgba(255,255,255,0.06)",
                color: "#ede9e4",
                border: "1px solid rgba(255,255,255,0.12)",
                borderRadius: 6,
                padding: "5px 8px",
                fontFamily: "'JetBrains Mono', monospace",
                fontSize: 11,
                maxWidth: 260,
              }}
            >
              {!voices.some((v) => v.id === voice) && (
                <option value={voice} style={{ background: "#1a1a24" }}>
                  {voices.length === 0 && voicesError === null ? "Chargement…" : voice}
                </option>
              )}
              {[
                ["profile", "Profils Voice Studio"],
                ["openai_alias", "Alias OpenAI"],
              ].map(([type, label]) => {
                const group = voices.filter((v) =>
                  type === "profile" ? v.type === "profile" : v.type !== "profile",
                );
                if (group.length === 0) return null;
                return (
                  <optgroup key={type} label={label} style={{ background: "#1a1a24" }}>
                    {group.map((v) => (
                      <option key={v.id} value={v.id} style={{ background: "#1a1a24" }}>
                        {v.name}
                        {v.language ? ` (${v.language})` : ""}
                      </option>
                    ))}
                  </optgroup>
                );
              })}
            </select>
            <button
              onClick={loadVoices}
              title="Recharger la liste des voix"
              style={{
                background: "transparent",
                border: "none",
                color: "rgba(237, 233, 228, 0.55)",
                cursor: "pointer",
                fontSize: 13,
              }}
            >
              ↻
            </button>
          </label>
        )}
        {mode === "answer" && speakAnswers && voicesError && (
          <div
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 10,
              color: "rgba(248, 113, 113, 0.8)",
              maxWidth: 420,
              textAlign: "center",
            }}
          >
            {voicesError}
          </div>
        )}
      </div>

      {/* Settings toggle */}
      <button
        onClick={() => setShowSettings(!showSettings)}
        style={{
          background: "rgba(255,255,255,0.04)",
          border: "1px solid rgba(255,255,255,0.08)",
          borderRadius: 8,
          color: "rgba(237, 233, 228, 0.5)",
          padding: "8px 16px",
          fontSize: 12,
          fontFamily: "'JetBrains Mono', monospace",
          cursor: "pointer",
          marginBottom: showSettings ? 12 : 32,
          letterSpacing: 0.5,
        }}
      >
        {showSettings ? "▾ Hide" : "▸ Server"} Settings
      </button>

      {showSettings && (
        <div
          style={{
            background: "rgba(30, 30, 36, 0.6)",
            border: "1px solid rgba(255,255,255,0.06)",
            borderRadius: 12,
            padding: 20,
            marginBottom: 32,
            maxWidth: 480,
            width: "100%",
            animation: "fadeSlideIn 0.3s ease",
          }}
        >
          <label
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(237, 233, 228, 0.45)",
              letterSpacing: 1.2,
              textTransform: "uppercase",
              display: "block",
              marginBottom: 8,
            }}
          >
            API Endpoint (leave blank for demo mode)
          </label>
          <input
            type="text"
            value={endpoint}
            onChange={(e) => setEndpoint(e.target.value)}
            placeholder="http://localhost:8080/v1/audio/transcriptions"
            style={{
              width: "100%",
              background: "rgba(0,0,0,0.3)",
              border: "1px solid rgba(255,255,255,0.08)",
              borderRadius: 8,
              padding: "10px 14px",
              color: "#ede9e4",
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 13,
              outline: "none",
              boxSizing: "border-box",
            }}
          />
          <p
            style={{
              margin: "10px 0 0",
              fontSize: 12,
              color: "rgba(237,233,228,0.35)",
              lineHeight: 1.5,
            }}
          >
            Point to a running Gemma 4 server. See the setup guide below.
          </p>

          <div style={{ marginTop: 16, display: "flex", alignItems: "center", gap: 10 }}>
            <button
              onClick={() => setLiveEnabled(!liveEnabled)}
              style={{
                width: 40,
                height: 22,
                borderRadius: 11,
                border: "none",
                background: liveEnabled ? "rgb(251, 146, 60)" : "rgba(255,255,255,0.12)",
                cursor: "pointer",
                position: "relative",
                transition: "background 0.2s",
              }}
            >
              <div
                style={{
                  width: 16,
                  height: 16,
                  borderRadius: "50%",
                  background: "#fff",
                  position: "absolute",
                  top: 3,
                  left: liveEnabled ? 21 : 3,
                  transition: "left 0.2s",
                }}
              />
            </button>
            <span
              style={{
                fontFamily: "'JetBrains Mono', monospace",
                fontSize: 11,
                color: "rgba(237, 233, 228, 0.55)",
                letterSpacing: 0.5,
              }}
            >
              Live transcription (every {LIVE_INTERVAL_MS / 1000}s while recording)
            </span>
          </div>
          <SpeakerSettings />
        </div>
      )}

      {/* Sound bar, with the record / listen button on its right */}
      <div style={{ display: "flex", alignItems: "center", gap: 20, maxWidth: 660, width: "100%", marginBottom: 20 }}>
        {/* Visualizer */}
        <div
          style={{
            background: "rgba(20, 20, 26, 0.8)",
            border: `1px solid ${isRecording ? "rgba(239, 68, 68, 0.3)" : "rgba(255,255,255,0.06)"}`,
            borderRadius: 20,
            padding: "28px 32px",
            flex: 1,
            minWidth: 0,
            transition: "border-color 0.4s ease",
            boxSizing: "border-box",
          }}
        >
          <WaveformVisualizer
            analyser={isRecording ? analyserRef.current : vadAnalyserRef.current}
            isRecording={isRecording || vadState !== "off"}
          />

          {isRecording && (
            <div
              style={{
                textAlign: "center",
                marginTop: 12,
                fontFamily: "'JetBrains Mono', monospace",
                fontSize: 22,
                fontWeight: 500,
                color: "rgba(239, 68, 68, 0.9)",
                letterSpacing: 2,
              }}
            >
              {formatTime(duration)}
            </div>
          )}
        </div>
        {/* Enregistrer: records (and sends when pressed again). In hands-free
            mode it reads Écouter and opens the microphone for listening
            (pressed again: stops listening). */}
        <button
          onClick={
            handsFree
              ? () => setListening((l) => !l)
              : isRecording ? stopRecording : startRecording
          }
          disabled={isProcessing && !handsFree}
          title={
            handsFree
              ? listening ? "Arrêter l'écoute" : "Écouter : commencer l'écoute mains libres"
              : isRecording ? "Arrêter et envoyer" : "Enregistrer"
          }
          style={{
            width: 88,
            height: 88,
            borderRadius: "50%",
            // Hands-free: green while a voice is detected (it is being sent for transcription).
            border: voiceDetected
              ? "3px solid rgba(34, 197, 94, 0.85)"
              : waitingForVoice
                ? "3px solid rgba(56, 189, 248, 0.6)"
                : isRecording || listening ? "3px solid rgba(239, 68, 68, 0.6)" : "3px solid rgba(251, 146, 60, 0.3)",
            background: voiceDetected
              ? "radial-gradient(circle, rgba(34, 197, 94, 0.3) 0%, rgba(34, 197, 94, 0.1) 70%)"
              : waitingForVoice
                ? "radial-gradient(circle, rgba(56, 189, 248, 0.18) 0%, rgba(56, 189, 248, 0.05) 70%)"
                : isRecording || listening
                ? "radial-gradient(circle, rgba(239, 68, 68, 0.25) 0%, rgba(239, 68, 68, 0.08) 70%)"
                : "radial-gradient(circle, rgba(251, 146, 60, 0.15) 0%, rgba(251, 146, 60, 0.03) 70%)",
            cursor: isProcessing && !handsFree ? "wait" : "pointer",
            display: "flex",
            flexDirection: "column",
            gap: 4,
            alignItems: "center",
            justifyContent: "center",
            flexShrink: 0,
            transition: "all 0.3s ease",
            animation: voiceDetected
              ? "pulseGlowGreen 1.2s ease-in-out infinite"
              : isRecording ? "pulseGlow 2s ease-in-out infinite" : "none",
            opacity: isProcessing && !handsFree ? 0.4 : 1,
          }}
        >
          {isRecording || listening ? (
            <>
              <div
                style={{
                  width: 24,
                  height: 24,
                  borderRadius: 6,
                  background: voiceDetected ? "rgb(34, 197, 94)" : waitingForVoice ? "rgb(56, 189, 248)" : "rgb(239, 68, 68)",
                  transition: "background 0.2s ease",
                }}
              />
              <span
                style={{
                  fontFamily: "'JetBrains Mono', monospace",
                  fontSize: 10,
                  letterSpacing: 1,
                  textTransform: "uppercase",
                  color: voiceDetected
                    ? "rgba(74, 222, 128, 0.95)"
                    : waitingForVoice ? "rgba(125, 211, 252, 0.95)" : "rgba(248, 113, 113, 0.95)",
                }}
              >
                Arrêter
              </span>
            </>
          ) : (
            <>
              <div
                style={{
                  width: 28,
                  height: 28,
                  borderRadius: "50%",
                  background: "linear-gradient(135deg, #fb923c, #e879f9)",
                }}
              />
              <span
                style={{
                  fontFamily: "'JetBrains Mono', monospace",
                  fontSize: 10,
                  letterSpacing: 1,
                  textTransform: "uppercase",
                  color: "rgba(237, 233, 228, 0.75)",
                }}
              >
                {handsFree ? "Écouter" : "Enregistrer"}
              </span>
            </>
          )}
        </button>
      </div>

      {/* Stop everything: voice, answer, recording, hands-free listening */}
      <button
        onClick={stopAll}
        disabled={!somethingToStop}
        title="Arrêter la voix, la réponse en cours, l'enregistrement et l'écoute mains libres (Échap)"
        style={{
          display: "flex",
          alignItems: "center",
          gap: 8,
          padding: "8px 18px",
          marginBottom: 16,
          borderRadius: 999,
          border: somethingToStop ? "1px solid rgba(239, 68, 68, 0.5)" : "1px solid rgba(237, 233, 228, 0.12)",
          background: somethingToStop ? "rgba(239, 68, 68, 0.12)" : "transparent",
          color: somethingToStop ? "rgb(248, 113, 113)" : "rgba(237, 233, 228, 0.3)",
          transition: "all 0.2s ease",
          fontFamily: "'JetBrains Mono', monospace",
          fontSize: 12,
          letterSpacing: 1,
          textTransform: "uppercase",
          cursor: somethingToStop ? "pointer" : "default",
        }}
      >
        <span style={{ width: 10, height: 10, borderRadius: 2, background: somethingToStop ? "rgb(239, 68, 68)" : "rgba(237, 233, 228, 0.3)" }} />
        Arrêter
      </button>


      <div
        style={{
          fontFamily: "'JetBrains Mono', monospace",
          fontSize: 11,
          color: "rgba(237, 233, 228, 0.35)",
          letterSpacing: 1.5,
          textTransform: "uppercase",
          marginBottom: 40,
        }}
      >
        {vadState === "speech" ? (
          <span style={{ color: "rgba(74, 222, 128, 0.95)" }}>Je t'écoute…</span>
        ) : isProcessing ? (
          <span style={{ display: "flex", alignItems: "center", gap: 8 }}>
            <span
              style={{
                width: 14,
                height: 14,
                border: "2px solid rgba(251,146,60,0.3)",
                borderTopColor: "rgb(251,146,60)",
                borderRadius: "50%",
                display: "inline-block",
                animation: "spin 0.8s linear infinite",
              }}
            />
            Transcribing with Gemma 4…
          </span>
        ) : isRecording ? (
          mode === "answer"
            ? "Recording — tap to stop and get the answer"
            : liveEnabled ? "Recording — live transcription active" : "Tap to stop"
        ) : vadState === "listening" ? (
          <span style={{ color: "rgba(125, 211, 252, 0.8)" }}>Mains libres — parle quand tu veux</span>
        ) : handsFree ? (
          "Mains libres — appuie sur Écouter pour commencer l'écoute"
        ) : (
          "Appuie sur Enregistrer, puis de nouveau pour envoyer"
        )}
      </div>

      {/* Hands-free: microphone level vs. the detection threshold */}
      {handsFree && vadMeter && (
        <div
          title="Niveau du micro, bruit de fond estimé et seuil actuel (début de parole quand tu te tais, fin de phrase quand tu parles). La phrase part quand le niveau reste sous le seuil 0,9 s."
          style={{
            fontFamily: "'JetBrains Mono', monospace",
            fontSize: 10,
            color: "rgba(237, 233, 228, 0.35)",
            marginTop: -32,
            marginBottom: 32,
            display: "flex",
            alignItems: "center",
            gap: 10,
            cursor: "help",
          }}
        >
          <span style={{ width: 120, height: 6, background: "rgba(255,255,255,0.08)", borderRadius: 3, position: "relative", display: "inline-block" }}>
            {[["level", vadMeter.level, vadMeter.level > vadMeter.threshold ? "rgb(34, 197, 94)" : "rgb(56, 189, 248)"]].map(([k, v, c]) => (
              <span key={k} style={{ position: "absolute", left: 0, top: 0, bottom: 0, borderRadius: 3, background: c, width: `${Math.max(0, Math.min(100, ((v + 90) / 90) * 100))}%` }} />
            ))}
            <span style={{ position: "absolute", top: -2, bottom: -2, width: 2, background: "rgb(251, 146, 60)", left: `${Math.max(0, Math.min(100, ((vadMeter.threshold + 90) / 90) * 100))}%` }} />
          </span>
          micro {Math.round(vadMeter.level)} dB · bruit {Math.round(vadMeter.floor)} dB · seuil {Math.round(vadMeter.threshold)} dB
        </div>
      )}

      {/* Live transcription while recording */}
      {liveText && isRecording && (
        <div
          style={{
            maxWidth: 540,
            width: "100%",
            background: "rgba(30, 30, 36, 0.7)",
            border: "1px solid rgba(56, 189, 248, 0.3)",
            borderRadius: 14,
            padding: "18px 22px",
            marginBottom: 24,
            backdropFilter: "blur(8px)",
            animation: "fadeSlideIn 0.3s ease",
          }}
        >
          <div
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(56, 189, 248, 0.7)",
              letterSpacing: 1.5,
              textTransform: "uppercase",
              marginBottom: 8,
              display: "flex",
              alignItems: "center",
              gap: 8,
            }}
          >
            <span
              style={{
                width: 8,
                height: 8,
                borderRadius: "50%",
                background: "rgb(56, 189, 248)",
                display: "inline-block",
                animation: "pulseGlow 1.5s ease-in-out infinite",
              }}
            />
            Live Preview
          </div>
          <p
            style={{
              margin: 0,
              fontFamily: "'Source Serif 4', Georgia, serif",
              fontSize: 16,
              lineHeight: 1.7,
              color: "rgba(237, 233, 228, 0.75)",
              fontStyle: "italic",
            }}
          >
            {liveText}
            <span
              style={{
                display: "inline-block",
                width: 2,
                height: 18,
                background: "rgb(56, 189, 248)",
                marginLeft: 2,
                verticalAlign: "text-bottom",
                animation: "shimmer 1s step-end infinite",
              }}
            />
          </p>
        </div>
      )}

      {/* Error */}
      {error && (
        <div
          style={{
            background: "rgba(239, 68, 68, 0.1)",
            border: "1px solid rgba(239, 68, 68, 0.25)",
            borderRadius: 10,
            padding: "12px 18px",
            marginBottom: 24,
            maxWidth: 480,
            width: "100%",
            fontFamily: "'JetBrains Mono', monospace",
            fontSize: 12,
            color: "rgba(239, 68, 68, 0.85)",
          }}
        >
          {error}
        </div>
      )}

      {/* Streaming transcription in progress */}
      {isProcessing && (streamingText || streamingQuestion) && (
        <div
          style={{
            maxWidth: 540,
            width: "100%",
            background: "rgba(30, 30, 36, 0.7)",
            border: "1px solid rgba(251, 146, 60, 0.3)",
            borderRadius: 14,
            padding: "18px 22px",
            marginBottom: 24,
            backdropFilter: "blur(8px)",
          }}
        >
          <div
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              color: "rgba(251, 146, 60, 0.7)",
              letterSpacing: 1.5,
              textTransform: "uppercase",
              marginBottom: 8,
              display: "flex",
              alignItems: "center",
              gap: 8,
            }}
          >
            <span
              style={{
                width: 8,
                height: 8,
                borderRadius: "50%",
                background: "rgb(251, 146, 60)",
                display: "inline-block",
                animation: "pulseGlow 1.5s ease-in-out infinite",
              }}
            />
            Streaming…
          </div>
          {streamingQuestion && <QuestionBlock question={streamingQuestion} />}
          <SearchLines searches={streamingSearches} proposed={streamingProposed} />
          <p
            style={{
              margin: 0,
              fontFamily: "'Source Serif 4', Georgia, serif",
              fontSize: 16,
              lineHeight: 1.7,
              color: "rgba(237, 233, 228, 0.92)",
            }}
          >
            {streamingText}
            <span
              style={{
                display: "inline-block",
                width: 2,
                height: 18,
                background: "rgb(251, 146, 60)",
                marginLeft: 2,
                verticalAlign: "text-bottom",
                animation: "shimmer 1s step-end infinite",
              }}
            />
          </p>
        </div>
      )}

      {/* Transcripts */}
      {transcripts.length > 0 && (
        <div style={{ maxWidth: 540, width: "100%" }}>
          <div
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: 11,
              letterSpacing: 2,
              textTransform: "uppercase",
              color: "rgba(237, 233, 228, 0.3)",
              marginBottom: 16,
            }}
          >
            Transcriptions ({transcripts.filter((t) => t.type !== "separator").length})
          </div>
          {transcripts.map((t, i) =>
            t.type === "separator" ? (
              <div
                key={t.id}
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 12,
                  margin: "4px 0 20px",
                  fontFamily: "'JetBrains Mono', monospace",
                  fontSize: 10,
                  letterSpacing: 1.5,
                  color: "rgba(237, 233, 228, 0.5)",
                }}
              >
                <div style={{ flex: 1, borderTop: "1px solid rgba(255, 255, 255, 0.08)" }} />
                NOUVELLE CONVERSATION
                <div style={{ flex: 1, borderTop: "1px solid rgba(255, 255, 255, 0.08)" }} />
              </div>
            ) : (
              <TranscriptCard
                key={t.id}
                text={t}
                index={i}
                number={transcripts.slice(i).filter((x) => x.type !== "separator").length}
                stats={statsById[t.id]}
                voiceName={voices.find((v) => v.id === statsById[t.id]?.tts?.voice)?.name}
              />
            ),
          )}
        </div>
      )}

      {/* Setup guide */}
      <div
        style={{
          marginTop: 56,
          maxWidth: 540,
          width: "100%",
          background: "rgba(20, 20, 26, 0.5)",
          border: "1px solid rgba(255,255,255,0.05)",
          borderRadius: 16,
          padding: "28px 28px 24px",
        }}
      >
        <h3
          style={{
            fontFamily: "'Outfit', sans-serif",
            fontSize: 18,
            fontWeight: 700,
            margin: "0 0 16px",
            color: "rgba(237, 233, 228, 0.8)",
          }}
        >
          Quick Setup Guide
        </h3>
        <div
          style={{
            fontFamily: "'JetBrains Mono', monospace",
            fontSize: 12,
            lineHeight: 2,
            color: "rgba(237, 233, 228, 0.45)",
          }}
        >
          <p style={{ margin: "0 0 14px", color: "rgba(237, 233, 228, 0.55)", fontFamily: "'Source Serif 4', serif", fontSize: 14 }}>
            This app includes a FastAPI server that loads Gemma 4 E2B
            and streams transcriptions. To get started:
          </p>

          <div
            style={{
              background: "rgba(0,0,0,0.35)",
              borderRadius: 10,
              padding: "16px 18px",
              marginBottom: 14,
              overflowX: "auto",
            }}
          >
            <div style={{ color: "rgba(251,146,60,0.5)", marginBottom: 4 }}># Prerequisites</div>
            <div>brew install ffmpeg</div>
            <div style={{ marginTop: 8, color: "rgba(251,146,60,0.5)", marginBottom: 4 }}># Run the server</div>
            <div>git clone https://github.com/GuillemefrancAdmin/personalassistant_voicechat.git</div>
            <div>cd personalassistant_voicechat</div>
            <div>uv sync</div>
            <div>uv run server.py</div>
          </div>

          <p style={{ margin: "0 0 14px", color: "rgba(237, 233, 228, 0.45)", fontFamily: "'Source Serif 4', serif", fontSize: 13, lineHeight: 1.6 }}>
            The model downloads on first run. Transcription streams
            token-by-token via SSE. Enable live mode in settings to
            see partial results while recording.
          </p>

          <p style={{ margin: "0", color: "rgba(237, 233, 228, 0.35)", fontFamily: "'Source Serif 4', serif", fontSize: 13, lineHeight: 1.6 }}>
            In demo mode (no endpoint), sample transcriptions are shown to
            demonstrate the UI.
          </p>
        </div>
      </div>
    </div>
  );
}
