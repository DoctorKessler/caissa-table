# Chatterbox Turbo service

Local text-to-speech for Caissa's Table. Chatterbox Turbo (350M, MIT) runs in a
dedicated Python 3.11 environment and returns 16-bit PCM WAV over loopback HTTP.

## Install (already done on this machine)

```bash
uv venv --python 3.11 services/tts/.venv
uv pip install --python services/tts/.venv/Scripts/python.exe \
  --extra-index-url https://download.pytorch.org/whl/cu124 \
  -r services/tts/requirements.txt
```

`requirements.txt` pins `torch==2.6.0+cu124`; the CPU wheel from PyPI will load
but is far slower. The first synthesis downloads weights into `models/hf`
(`HF_HOME` is set by `app.py`, and `models/` is gitignored).

## Run and verify

```bash
# Real model, wait for readiness, then exit 0/1
python scripts/start_tts.py --check

# One-shot model load + synthesis, writes data/audio/tts-check.wav
services/tts/.venv/Scripts/python.exe services/tts/app.py --check

# HTTP checks
curl -s http://127.0.0.1:8765/health
curl -s -X POST http://127.0.0.1:8765/speak \
  -H "Content-Type: application/json" \
  -d '{"text":"Well played. [chuckle]","voice":"collector"}' \
  --output data/audio/sample.wav
```

`TTS_MOCK=1` (or `python scripts/start_tts.py --mock`) returns a short tone and
does not load weights. Use it only to test the game's audio path.

## Endpoints

- `GET /health` → `ready`, `device`, `mock`, `error`, `voices`, `max_chars`.
- `GET /voices` → available `<name>.wav` references.
- `POST /speak` → `audio/wav`; body `{"text": "...", "voice": "collector"}`.
  503 while loading, 400 for empty/oversized text or an unsafe voice name.

Allowed paralinguistic tags: `[laugh] [chuckle] [sigh] [gasp] [cough] [sniff]`.
Everything else is stripped before synthesis. Chatterbox's Perth watermark is
left intact.

## Voice references

Put 6–10 second clean clips at `voices/<voice>.wav`, matching
`config/game-bots.json`. Missing files fall back to the model's default voice.
Clips are gitignored until rights are documented; see `voices/README.md`.
