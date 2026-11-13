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
async function transcribeWithGemma4(audioBlob, endpoint, onToken, signal, mode = "transcribe", onQuestion, onStats, expressive = false, relay = false) {
  if (endpoint && endpoint.trim()) {
    const formData = new FormData();
    formData.append("audio", audioBlob, "recording.webm");
    formData.append("mode", mode);
    if (expressive) formData.append("expressive", "true");
    if (relay) formData.append("relay", "true");
    const tStart = performance.now();
    let clientFirstTokenMs = null;
    try {
      const res = await fetch(endpoint, {
        method: "POST",
        body: formData,
        signal,
      });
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
const VOICE_STORAGE_KEY = "gemma4-transcribe.voice";
const CHUNKING_STORAGE_KEY = "gemma4-transcribe.ttsChunking";
const EXPRESSIVE_STORAGE_KEY = "gemma4-transcribe.expressive";
const RELAY_STORAGE_KEY = "gemma4-transcribe.relay";
// Voice Studio (OmniVoice) inline sound tags. They go to the TTS as is, and
// are hidden from the text shown on screen.
const SOUND_TAG_RE = /\s*\[(?:laughter|sigh|confirmation-[a-z]+|question-[a-z]+|surprise-[a-z]+|dissatisfaction-[a-z]+)\]/g;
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
const TTS_CLAUSE_PAUSE_S = 0.3; // pause after a chunk ending on , ; :
const TTS_SENTENCE_PAUSE_S = 0.5; // pause after a chunk ending a sentence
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
const FIRST_CHUNK_MIN_WORDS = 5; // first chunk ends at the first clause of 5+ words
const FIRST_CHUNK_MAX_WORDS = 12; // ...or after 12 words if there is no punctuation

// Cut leading/trailing silence from a decoded chunk, keeping a short margin,
// so consecutive chunks join without dead air.
function trimSilence(ctx, buffer, threshold = 0.01, marginS = 0.03) {
  const data = buffer.getChannelData(0);
  let a = 0;
  let b = data.length;
  while (a < b && Math.abs(data[a]) < threshold) a++;
  while (b > a && Math.abs(data[b - 1]) < threshold) b--;
  const margin = Math.round(marginS * buffer.sampleRate);
  a = Math.max(0, a - margin);
  b = Math.min(data.length, b + margin);
  if (b <= a || (a === 0 && b === data.length)) return buffer;
  const out = ctx.createBuffer(buffer.numberOfChannels, b - a, buffer.sampleRate);
  for (let c = 0; c < buffer.numberOfChannels; c++) {
    out.copyToChannel(buffer.getChannelData(c).subarray(a, b), c);
  }
  return out;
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
function StatsBar({ stats, voiceName }) {
  if (!stats) return null;
  const tts = stats.tts;
  const isAnswer = stats.mode === "answer";
  const sttMs = isAnswer ? stats.question_ms : stats.generate_ms;
  const groups = [
    [
      "Entrée",
      [
        ["Audio", fmtMs(stats.audio_ms), "Durée de l'enregistrement"],
        ["Upload", fmtBytes(stats.upload_bytes), "Taille du webm envoyé au serveur"],
        ["Conversion", fmtMs(stats.convert_ms), "ffmpeg : webm → WAV 16 kHz"],
      ],
    ],
    [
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
function TranscriptCard({ text: item, index, total, stats, voiceName }) {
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
          {isQA ? "Échange" : "Transcript"} #{total - index}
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
      {isQA && item.question && <QuestionBlock question={item.question} />}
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
function QuestionBlock({ question }) {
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
        Ta question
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

export default function Gemma4VoiceTranscriber() {
  const [isRecording, setIsRecording] = useState(false);
  const [isProcessing, setIsProcessing] = useState(false);
  const [liveText, setLiveText] = useState("");
  const [streamingText, setStreamingText] = useState("");
  const [streamingQuestion, setStreamingQuestion] = useState("");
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
  const [relay, setRelay] = useState(() => localStorage.getItem(RELAY_STORAGE_KEY) === "1");
  useEffect(() => {
    localStorage.setItem(RELAY_STORAGE_KEY, relay ? "1" : "0");
  }, [relay]);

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
      setVoices(data.voices || []);
      // No saved choice yet: use the server's default voice.
      setVoice((current) => current || data.default || "default");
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
  }, []);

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
    gain.gain.value = loudnessGain(buffer);
    source.connect(gain).connect(ctx.destination);
    source.onended = () => ttsSourcesRef.current.delete(source);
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
  }, [getTtsContext, updateTts]);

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
      ttsQueueRef.current = ttsQueueRef.current.then(() => playChunk(audio, text, msg, gen));
    }
  }, [synthesize, playChunk]);
  pumpTtsRef.current = pumpTts;

  const enqueueSpeech = useCallback((text, msg) => {
    getTtsContext(); // create/resume the audio context early
    ttsPendingRef.current.push({ text, msg });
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

  const startRecording = useCallback(async () => {
    setError(null);
    setLiveText("");
    stopSpeaking();
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      streamRef.current = stream;

      // Set up analyser for visualization
      const audioCtx = new (window.AudioContext || window.webkitAudioContext)();
      const source = audioCtx.createMediaStreamSource(stream);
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

        const blob = new Blob(chunksRef.current, { type: "audio/webm" });
        setIsProcessing(true);
        setStreamingText("");
        setStreamingQuestion("");
        const speak = mode === "answer" && speakAnswers;
        spokenUpToRef.current = 0;
        let question = "";
        const msg = { id: `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`, tStop: stopTimeRef.current };
        const stopToRequestMs = performance.now() - msg.tStop;
        if (speak) updateTts(msg.id, (t) => ({ ...t, voice: voiceRef.current }));
        try {
          const text = await transcribeWithGemma4(
            blob,
            endpoint,
            (partial) => {
              setStreamingText(stripSoundTags(partial));
              if (speak) speakNewSentences(partial, false, msg);
            },
            undefined,
            mode,
            (q) => {
              question = q;
              setStreamingQuestion(q);
            },
            (s) => updateStats(msg.id, (prev) => ({ ...prev, ...s, stop_to_request_ms: stopToRequestMs })),
            speak && expressive,
            mode === "answer" && relay,
          );
          if (text && speak) speakNewSentences(text, true, msg);
          if (text) {
            const shown = stripSoundTags(text);
            const entry = mode === "answer" ? { id: msg.id, question, answer: shown } : { id: msg.id, text };
            setTranscripts((prev) => [entry, ...prev]);
          }
          setStreamingText("");
          setStreamingQuestion("");
          setLiveText("");
        } catch (e) {
          setError(e.message);
          setStreamingText("");
          setStreamingQuestion("");
        } finally {
          setIsProcessing(false);
        }
      };

      mediaRecorder.start(250);
      setIsRecording(true);
      setDuration(0);
      timerRef.current = setInterval(() => setDuration((d) => d + 1), 1000);

      // Start live transcription interval (transcribe mode only: answering
      // a half-finished question every few seconds makes no sense)
      if (liveEnabled && mode === "transcribe") {
        liveIntervalRef.current = setInterval(() => sendLiveChunk(), LIVE_INTERVAL_MS);
      }
    } catch (e) {
      setError("Microphone access denied. Please allow microphone permissions.");
    }
  }, [endpoint, liveEnabled, sendLiveChunk, mode, speakAnswers, expressive, relay, speakNewSentences, stopSpeaking, updateStats, updateTts]);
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
    analyserRef.current = null;
    setIsRecording(false);
  }, []);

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
          Voice Transcriber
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
        {mode === "answer" && speakAnswers && (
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
        </div>
      )}

      {/* Visualizer */}
      <div
        style={{
          background: "rgba(20, 20, 26, 0.8)",
          border: `1px solid ${isRecording ? "rgba(239, 68, 68, 0.3)" : "rgba(255,255,255,0.06)"}`,
          borderRadius: 20,
          padding: "28px 32px",
          marginBottom: 28,
          maxWidth: 540,
          width: "100%",
          transition: "border-color 0.4s ease",
          boxSizing: "border-box",
        }}
      >
        <WaveformVisualizer analyser={analyserRef.current} isRecording={isRecording} />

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

      {/* Record button */}
      <button
        onClick={isRecording ? stopRecording : startRecording}
        disabled={isProcessing}
        style={{
          width: 88,
          height: 88,
          borderRadius: "50%",
          border: isRecording ? "3px solid rgba(239, 68, 68, 0.6)" : "3px solid rgba(251, 146, 60, 0.3)",
          background: isRecording
            ? "radial-gradient(circle, rgba(239, 68, 68, 0.25) 0%, rgba(239, 68, 68, 0.08) 70%)"
            : "radial-gradient(circle, rgba(251, 146, 60, 0.15) 0%, rgba(251, 146, 60, 0.03) 70%)",
          cursor: isProcessing ? "wait" : "pointer",
          display: "flex",
          alignItems: "center",
          justifyContent: "center",
          marginBottom: 12,
          transition: "all 0.3s ease",
          animation: isRecording ? "pulseGlow 2s ease-in-out infinite" : "none",
          opacity: isProcessing ? 0.4 : 1,
        }}
      >
        {isRecording ? (
          <div
            style={{
              width: 28,
              height: 28,
              borderRadius: 6,
              background: "rgb(239, 68, 68)",
            }}
          />
        ) : (
          <div
            style={{
              width: 36,
              height: 36,
              borderRadius: "50%",
              background: "linear-gradient(135deg, #fb923c, #e879f9)",
            }}
          />
        )}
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
        {isProcessing ? (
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
        ) : (
          "Tap to record"
        )}
      </div>

      {/* Live transcription while recording */}
      {isRecording && liveText && (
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
            Transcriptions ({transcripts.length})
          </div>
          {transcripts.map((t, i) => (
            <TranscriptCard
              key={t.id}
              text={t}
              index={i}
              total={transcripts.length}
              stats={statsById[t.id]}
              voiceName={voices.find((v) => v.id === statsById[t.id]?.tts?.voice)?.name}
            />
          ))}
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
            <div>git clone https://github.com/hanneshapke/gemma4-transcribe.git</div>
            <div>cd gemma4-transcribe</div>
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
