# Chatterbox Turbo service

A Piece Between Worlds bundles this loopback-only speech service with a Windows export.
The package includes the locked Python 3.13.12 runtime, Chatterbox dependencies,
the pinned Turbo model snapshot and the selected project-owner voice recording.
The game starts the service automatically, waits for model readiness, and stops
the Python child when it exits. Speech remains optional: if the service cannot
load, Zero's text dialogue remains available.

The game sends the phonetic spelling `Cody` to this service when displayed
dialogue says `Coty`; subtitles and stored conversation keep the original name.
This applies to newly synthesized speech, not existing prerecorded clips. The
model may still vary in delivery, so the result needs a listening check.

## Build the Windows runtime

From the repository root, install the pinned environment with `uv`:

```powershell
uv sync --project services/tts --python 3.13.12 --locked --no-install-project
```

`pyproject.toml` pins direct dependencies; `requirements.lock.txt` pins the
complete dependency graph and hashes. The release packager refuses to continue
if the interpreter version or installed distributions differ from that lock.
The runtime uses PyTorch 2.6.0 with CUDA 12.4. A compatible NVIDIA GPU is
required for voice; on a machine without one, the service reports an error and
the game uses text-only dialogue.

The offline model is pinned to Hugging Face revision
`749d1c1a46eb10492095d68fbcf55691ccf137cd`. `scripts/windows_tts_runtime.py`
copies only the required snapshot files into the package. The service runs with
the manifest's explicit local snapshot directory and with `HF_HUB_OFFLINE=1`
and `TRANSFORMERS_OFFLINE=1`, so the shipped game does not perform Hub lookup
or download model files. The service normalizes Chatterbox 0.1.7's resampled
reference audio to float32 before voice conditioning; this keeps the recorded
voice input compatible with the bundled model's voice encoder and S3 tokenizer.

## Run during development

```powershell
python scripts/start_tts.py --check
python scripts/start_tts.py --mock --port 8766
```

The mock option returns a short tone without loading the model. It is for audio
path development and is never enabled by the package. Set `CAISSA_TTS_URL` to
use an already-running local service instead of the bundled one.

## Endpoints

- `GET /health` reports `ready`, `device`, `mock`, `error`, available `voices`
  and the text limit.
- `GET /voices` returns the available voice IDs.
- `POST /speak` accepts `{"text":"...","voice":"sam"}` and returns a
  mono 24 kHz PCM16 WAV. The game validates the WAV before playback.
- 503 means loading or model failure; 400 means empty/oversized text or an
  unsafe voice ID; 422 means malformed JSON.

Allowed paralinguistic tags are `[laugh] [chuckle] [sigh] [gasp] [cough]
[sniff]`; other tags are removed. Chatterbox's Perth watermark remains intact.
The packaged game consumes WAV bytes without writing a WAV per line. The
development service saves synthesis output by default; set
`TTS_SAVE_OUTPUT=0` to disable those diagnostic files.

## Voice references

The shipping voice ID comes from `lore/zero/voice-manifest.json`. The bundled
`voices/sam.wav` is an original project-owner recording and is listed with its
SHA-256 in `docs/SOURCE_LEDGER.md`. Other voice clips are excluded by default;
record or license each additional clip and document its provenance before
packaging it.
