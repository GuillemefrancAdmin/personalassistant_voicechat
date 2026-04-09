import subprocess
import tempfile
from pathlib import Path

from fastapi import FastAPI, File, UploadFile
from fastapi.responses import HTMLResponse
from fastapi.middleware.cors import CORSMiddleware
from transformers import GenerationConfig, pipeline

app = FastAPI()

app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_methods=["*"],
    allow_headers=["*"],
)

pipe = pipeline("any-to-any", model="google/gemma-4-E2B-it")

STATIC_DIR = Path(__file__).parent

HTML_TEMPLATE = """<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>Gemma 4 Voice Transcriber</title>
  <script src="https://unpkg.com/react@18/umd/react.production.min.js"></script>
  <script src="https://unpkg.com/react-dom@18/umd/react-dom.production.min.js"></script>
  <script src="https://unpkg.com/@babel/standalone/babel.min.js"></script>
  <style>
    * { margin: 0; padding: 0; box-sizing: border-box; }
    body { background: #0f0f13; }
  </style>
</head>
<body>
  <div id="root"></div>
  <script type="text/babel" data-type="module">
    const { useState, useRef, useCallback, useEffect } = React;

    __JSX_CODE__

    ReactDOM.createRoot(document.getElementById("root")).render(
      React.createElement(Gemma4VoiceTranscriber)
    );
  </script>
</body>
</html>"""


@app.get("/", response_class=HTMLResponse)
def index():
    jsx_code = (STATIC_DIR / "gemma4-voice-transcriber.jsx").read_text()
    # Remove the ESM import and export default, since we use globals via UMD
    jsx_code = jsx_code.replace(
        'import { useState, useRef, useCallback, useEffect } from "react";', ""
    )
    jsx_code = jsx_code.replace("export default function", "function")
    return HTML_TEMPLATE.replace("__JSX_CODE__", jsx_code)


@app.post("/transcribe")
async def transcribe(audio: UploadFile = File(...)):
    with tempfile.NamedTemporaryFile(suffix=".webm", delete=False) as tmp:
        tmp.write(await audio.read())
        webm_path = tmp.name

    # Convert webm to wav so librosa/soundfile can read it
    wav_path = webm_path.replace(".webm", ".wav")
    subprocess.run(
        ["ffmpeg", "-y", "-i", webm_path, "-ar", "16000", "-ac", "1", wav_path],
        check=True,
        capture_output=True,
    )

    result = pipe(
        [
            {
                "role": "user",
                "content": [
                    {"type": "audio", "url": wav_path},
                    {"type": "text", "text": "Transcribe the audio."},
                ],
            }
        ],
        generation_config=GenerationConfig(max_new_tokens=500),
    )

    Path(webm_path).unlink(missing_ok=True)
    Path(wav_path).unlink(missing_ok=True)

    generated = result[0]["generated_text"]
    # The pipeline returns the full conversation as a list of message dicts.
    # Extract just the assistant's reply (last message).
    if isinstance(generated, list):
        assistant_msg = generated[-1]
        if isinstance(assistant_msg, dict):
            content = assistant_msg.get("content", "")
            # content may be a string or a list of content parts
            if isinstance(content, list):
                text = " ".join(
                    part.get("text", "") for part in content if part.get("type") == "text"
                )
            else:
                text = str(content)
        else:
            text = str(assistant_msg)
    else:
        text = str(generated)

    return {"text": text.strip()}


def main():
    import uvicorn

    uvicorn.run("server:app", host="0.0.0.0", port=8080, reload=True)


if __name__ == "__main__":
    main()
