import { useState, useRef, useCallback, useEffect } from "react";

const VISUALIZER_BARS = 32;

// Stream transcription from the server via SSE, calling onToken for each chunk.
// Returns the full transcription text when done.
// signal: optional AbortSignal to cancel the request.
async function transcribeWithGemma4(audioBlob, endpoint, onToken, signal) {
  if (endpoint && endpoint.trim()) {
    const formData = new FormData();
    formData.append("audio", audioBlob, "recording.webm");
    try {
      const res = await fetch(endpoint, {
        method: "POST",
        body: formData,
        signal,
      });
      if (!res.ok) throw new Error(`Server error: ${res.status}`);

      const reader = res.body.getReader();
      const decoder = new TextDecoder();
      let full = "";
      let buffer = "";

      while (true) {
        const { done, value } = await reader.read();
        if (done) break;
        buffer += decoder.decode(value, { stream: true });
        const lines = buffer.split("\n");
        buffer = lines.pop();
        for (const line of lines) {
          if (line.startsWith("data: ")) {
            const data = line.slice(6);
            if (data === "[DONE]") break;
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

function TranscriptCard({ text, index, total }) {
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
          Transcript #{total - index}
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
      <p
        style={{
          margin: 0,
          fontFamily: "'Source Serif 4', Georgia, serif",
          fontSize: 16,
          lineHeight: 1.7,
          color: "rgba(237, 233, 228, 0.92)",
        }}
      >
        {text}
      </p>
    </div>
  );
}

export default function Gemma4VoiceTranscriber() {
  const [isRecording, setIsRecording] = useState(false);
  const [isProcessing, setIsProcessing] = useState(false);
  const [liveText, setLiveText] = useState("");
  const [streamingText, setStreamingText] = useState("");
  const [transcripts, setTranscripts] = useState([]);
  const [error, setError] = useState(null);
  const [endpoint, setEndpoint] = useState("/transcribe");
  const [showSettings, setShowSettings] = useState(false);
  const [duration, setDuration] = useState(0);
  const [liveEnabled, setLiveEnabled] = useState(true);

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
        try {
          const text = await transcribeWithGemma4(blob, endpoint, (partial) => {
            setStreamingText(partial);
          });
          if (text) setTranscripts((prev) => [text, ...prev]);
          setStreamingText("");
          setLiveText("");
        } catch (e) {
          setError(e.message);
          setStreamingText("");
        } finally {
          setIsProcessing(false);
        }
      };

      mediaRecorder.start(250);
      setIsRecording(true);
      setDuration(0);
      timerRef.current = setInterval(() => setDuration((d) => d + 1), 1000);

      // Start live transcription interval
      if (liveEnabled) {
        liveIntervalRef.current = setInterval(() => sendLiveChunk(), LIVE_INTERVAL_MS);
      }
    } catch (e) {
      setError("Microphone access denied. Please allow microphone permissions.");
    }
  }, [endpoint, liveEnabled, sendLiveChunk]);

  const stopRecording = useCallback(() => {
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
          liveEnabled ? "Recording — live transcription active" : "Tap to stop"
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
      {isProcessing && streamingText && (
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
            <TranscriptCard key={i} text={t} index={i} total={transcripts.length} />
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
            Gemma 4 E2B and E4B natively understand speech audio. To use real
            transcription, run one of these backends:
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
            <div style={{ color: "rgba(251,146,60,0.5)", marginBottom: 4 }}># With transformers (Python)</div>
            <div>pip install -U transformers</div>
            <div style={{ marginTop: 8 }}>
              <span style={{ color: "rgba(251,146,60,0.5)" }}># Load model</span>
            </div>
            <div>from transformers import pipeline</div>
            <div>pipe = pipeline("any-to-any",</div>
            <div>&nbsp;&nbsp;model="google/gemma-4-E2B-it")</div>
          </div>

          <div
            style={{
              background: "rgba(0,0,0,0.35)",
              borderRadius: 10,
              padding: "16px 18px",
              marginBottom: 14,
              overflowX: "auto",
            }}
          >
            <div style={{ color: "rgba(251,146,60,0.5)", marginBottom: 4 }}># Transcription prompt</div>
            <div>messages = [{'{'}</div>
            <div>&nbsp;&nbsp;"role": "user",</div>
            <div>&nbsp;&nbsp;"content": [</div>
            <div>&nbsp;&nbsp;&nbsp;&nbsp;{'{"type": "audio",'}</div>
            <div>&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;{'"url": "recording.mp3"},'}</div>
            <div>&nbsp;&nbsp;&nbsp;&nbsp;{'{"type": "text",'}</div>
            <div>&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;{'"text": "Transcribe the audio."}'}</div>
            <div>&nbsp;&nbsp;]</div>
            <div>{'}]'}</div>
          </div>

          <p style={{ margin: "14px 0 0", color: "rgba(237, 233, 228, 0.35)", fontFamily: "'Source Serif 4', serif", fontSize: 13, lineHeight: 1.6 }}>
            In demo mode (no endpoint), sample transcriptions are shown to
            demonstrate the UI. Connect a real Gemma 4 server for live results.
          </p>
        </div>
      </div>
    </div>
  );
}
