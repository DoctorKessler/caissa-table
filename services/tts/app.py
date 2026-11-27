"""Chatterbox Turbo speech service for Caissa's Table.

The game calls this over loopback HTTP and receives 16-bit PCM WAV. The model is
loaded lazily in a background thread so ``/health`` answers while weights load.

    services/tts/.venv-shipping/Scripts/python.exe services/tts/app.py
    services/tts/.venv-shipping/Scripts/python.exe services/tts/app.py --check

Contracts
    GET  /health  -> {"ready": bool, "device": str, "error": str|null, ...}
    GET  /voices  -> {"voices": ["collector", ...]}
    POST /speak   -> audio/wav; body {"text": str, "voice": str|null}

Failure modes
    503  model still loading or failed to load (body names the error)
    400  empty/oversized text or an unsafe voice name
    422  malformed JSON body

Set ``TTS_MOCK=1`` to synthesize a short tone instead of loading the model. Mock
mode exists for tests and machines without a GPU; it is never used for shipping.
"""

from __future__ import annotations

import io
import json
import math
import os
import re
import struct
import sys
import threading
import uuid
import wave
from contextlib import asynccontextmanager
from pathlib import Path

from fastapi import FastAPI, HTTPException, Response
from pydantic import BaseModel, Field

SERVICE_DIR = Path(__file__).resolve().parent
ROOT = SERVICE_DIR.parents[1]
VOICE_DIR = Path(os.environ.get("TTS_VOICE_DIR", SERVICE_DIR / "voices"))
OUTPUT_DIR = Path(os.environ.get("TTS_OUTPUT_DIR", ROOT / "data" / "audio"))
DEVICE = os.environ.get("TTS_DEVICE", "cuda")
MOCK = os.environ.get("TTS_MOCK", "0") == "1"
SAVE_OUTPUT = os.environ.get("TTS_SAVE_OUTPUT", "1") == "1"
MODEL_DIR = os.environ.get("TTS_MODEL_DIR")
MAX_CHARS = 400

# Keep Chatterbox weights inside the workspace (models/ is gitignored) instead of
# scattering multi-GB downloads through the user profile.
os.environ.setdefault("HF_HOME", str(ROOT / "models" / "hf"))

ALLOWED_TAGS = {"[laugh]", "[chuckle]", "[sigh]", "[gasp]", "[cough]", "[sniff]"}
TAG_RE = re.compile(r"\[[^\]]*\]")
VOICE_RE = re.compile(r"^[a-z0-9][a-z0-9_-]{0,31}$")

_model = None
_ready = False
_error: str | None = None
_lock = threading.Lock()


def _load() -> None:
    """Load the Turbo model once. Errors are reported through /health."""
    global _model, _ready, _error
    try:
        import torch
        import numpy as np
        import chatterbox.tts_turbo as chatterbox_turbo
        from chatterbox.tts_turbo import ChatterboxTurboTTS

        if DEVICE == "cuda" and not torch.cuda.is_available():
            raise RuntimeError("TTS_DEVICE=cuda but torch.cuda.is_available() is false")
        if MODEL_DIR:
            model_directory = Path(MODEL_DIR)
            if not model_directory.is_dir():
                raise FileNotFoundError(f"TTS_MODEL_DIR does not exist: {model_directory}")
            _model = ChatterboxTurboTTS.from_local(model_directory, device=DEVICE)
        else:
            _model = ChatterboxTurboTTS.from_pretrained(device=DEVICE)

        # Chatterbox TTS 0.1.7's librosa resampler can return float64 reference
        # audio, while its voice encoder and S3 mel frontend use float32 weights.
        # Normalize the resampled reference before either model consumes it.
        librosa_resample = chatterbox_turbo.librosa.resample

        def resample_float32(*args, **kwargs):
            return np.asarray(librosa_resample(*args, **kwargs), dtype=np.float32)

        chatterbox_turbo.librosa.resample = resample_float32

        # Also normalize arrays passed directly to the tokenizer's audio helper.
        tokenizer = _model.s3gen.tokenizer
        tokenizer._mel_filters = tokenizer._mel_filters.to(dtype=torch.float32)
        tokenizer.window = tokenizer.window.to(dtype=torch.float32)
        prepare_audio = tokenizer._prepare_audio

        def prepare_audio_float32(wavs):
            return [wav.to(dtype=torch.float32) for wav in prepare_audio(wavs)]

        tokenizer._prepare_audio = prepare_audio_float32
        _ready = True
        print(f"[tts] Chatterbox Turbo ready on {DEVICE}", flush=True)
    except Exception as exc:  # noqa: BLE001 - reported to the caller
        _error = f"{type(exc).__name__}: {exc}"
        print(f"[tts] load failed: {_error}", flush=True)


@asynccontextmanager
async def lifespan(_: FastAPI):
    if MOCK:
        global _ready
        _ready = True
        print("[tts] mock mode: no model loaded", flush=True)
    else:
        threading.Thread(target=_load, daemon=True, name="chatterbox-load").start()
    yield


app = FastAPI(title="Caissa Chatterbox Turbo", version="0.1.0", lifespan=lifespan)


class SpeechRequest(BaseModel):
    text: str = Field(min_length=1, max_length=MAX_CHARS)
    voice: str | None = None


def _clean(text: str) -> str:
    """Keep only approved paralinguistic tags and normalise whitespace."""
    text = TAG_RE.sub(
        lambda match: match.group(0).lower() if match.group(0).lower() in ALLOWED_TAGS else "",
        text,
    )
    return re.sub(r"\s+", " ", text).strip()


def _voice_path(voice: str | None) -> Path | None:
    if not voice:
        return None
    if not VOICE_RE.match(voice):
        raise HTTPException(status_code=400, detail="voice must match [a-z0-9_-]{1,32}")
    candidate = VOICE_DIR / f"{voice}.wav"
    return candidate if candidate.is_file() else None


def _mock_wav(text: str) -> bytes:
    """A short tone so the game's audio path can be tested without weights."""
    rate = 24_000
    seconds = min(0.6, 0.12 + (len(text) / 120.0))
    frames = int(rate * seconds)
    buffer = io.BytesIO()
    with wave.open(buffer, "wb") as handle:
        handle.setnchannels(1)
        handle.setsampwidth(2)
        handle.setframerate(rate)
        samples = bytearray()
        for index in range(frames):
            envelope = min(1.0, index / 400.0) * min(1.0, (frames - index) / 800.0)
            value = int(3200 * envelope * math.sin(2 * math.pi * 220 * index / rate))
            samples += struct.pack("<h", value)
        handle.writeframes(bytes(samples))
    return buffer.getvalue()


def _synthesize(text: str, voice_path: Path | None) -> tuple[bytes, int]:
    import numpy as np
    import soundfile as sf

    with _lock:
        wav = _model.generate(
            text,
            audio_prompt_path=str(voice_path) if voice_path else None,
        )

    array = wav.squeeze(0).detach().cpu().numpy()
    buffer = io.BytesIO()
    # PCM_16 is what game/godot/src/WavPcm.cs expects. Chatterbox's Perth
    # watermark stays in the samples; do not strip or resample it away.
    sf.write(buffer, array, _model.sr, format="WAV", subtype="PCM_16")
    return buffer.getvalue(), int(_model.sr)


@app.get("/health")
def health() -> dict:
    return {
        "ready": _ready,
        "model": "chatterbox-turbo",
        "device": DEVICE,
        "mock": MOCK,
        "error": _error,
        "voices": sorted(path.stem for path in VOICE_DIR.glob("*.wav")),
        "max_chars": MAX_CHARS,
    }


@app.get("/voices")
def voices() -> dict:
    return {"voices": sorted(path.stem for path in VOICE_DIR.glob("*.wav"))}


@app.post("/speak")
def speak(request: SpeechRequest) -> Response:
    text = _clean(request.text)
    if not text:
        raise HTTPException(status_code=400, detail="text is empty after cleaning")

    voice_path = _voice_path(request.voice)

    if MOCK:
        wav_bytes = _mock_wav(text)
        sample_rate = 24_000
    else:
        if _error is not None:
            raise HTTPException(status_code=503, detail=f"model failed to load: {_error}")
        if not _ready or _model is None:
            raise HTTPException(status_code=503, detail="model is still loading")
        try:
            wav_bytes, sample_rate = _synthesize(text, voice_path)
        except Exception as exc:  # noqa: BLE001 - surface synthesis failure
            raise HTTPException(status_code=500, detail=f"synthesis failed: {exc}") from exc

    headers = {
        "X-Sample-Rate": str(sample_rate),
        "X-Voice": request.voice or "default",
    }
    if SAVE_OUTPUT:
        OUTPUT_DIR.mkdir(parents=True, exist_ok=True)
        name = f"{uuid.uuid4().hex}.wav"
        output_path = OUTPUT_DIR / name
        output_path.write_bytes(wav_bytes)
        headers["X-Audio-Path"] = str(output_path)

    return Response(
        content=wav_bytes,
        media_type="audio/wav",
        headers=headers,
    )


def _check() -> int:
    """Load the real model, synthesize one line and report JSON."""
    _load()
    if not _ready or _model is None:
        print(json.dumps({"ok": False, "error": _error}))
        return 1

    wav_bytes, rate = _synthesize(
        "Caissa's Table is ready. [chuckle] Try not to lose anything valuable.",
        _voice_path(None),
    )
    OUTPUT_DIR.mkdir(parents=True, exist_ok=True)
    target = OUTPUT_DIR / "tts-check.wav"
    target.write_bytes(wav_bytes)
    print(json.dumps({
        "ok": True,
        "device": DEVICE,
        "sample_rate": rate,
        "bytes": len(wav_bytes),
        "path": str(target),
    }))
    return 0


if __name__ == "__main__":
    if "--check" in sys.argv:
        raise SystemExit(_check())

    import uvicorn

    uvicorn.run(
        app,
        host=os.environ.get("TTS_HOST", "127.0.0.1"),
        port=int(os.environ.get("TTS_PORT", "8765")),
        log_level="info",
    )
