## 1. Faster model

- [x] 1.1 Benchmark large-v3, large-v3-turbo (float16, int8), medium and small on 20 saved spoken questions.
- [x] 1.2 Default `WHISPER_MODEL` to large-v3-turbo; deploy/whisper in `int8_float16`, container `whisper`; `warm-up.ps1`.
- [x] 1.3 « Whisper » in the option, tooltip and stats; drop « Sous-titrage FR ? »; tests.
- [x] 1.4 README, `.env.example`, deploy/README.
- [x] 1.5 Live check through the control MCP: `ask_audio` with real questions, ~0.61 s each from Whisper turbo.
