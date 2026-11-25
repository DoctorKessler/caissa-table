# Character voices

Chatterbox Turbo clones from a short reference clip. The service looks for
`<voice id>.wav` here, matching the `persona.voice` field in
`config/game-bots.json` (`collector`, `sergeant`, `bull`, `spider`, `surgeon`).

- 6–10 seconds, one speaker, clean, no music, mono, 24 kHz or higher.
- Record or license every clip explicitly. Voice actor rights are part of the
  opponent package; do not ship a clip you cannot document.
- Missing files are not an error: the model falls back to its default voice.
- `*.wav` is gitignored until the rights are recorded. Keep the signed release
  and the clip's SHA256 in `docs/SOURCE_LEDGER.md`.

To add one during development:

```bash
cp my-clip.wav services/tts/voices/collector.wav
curl -s http://127.0.0.1:8765/voices
```
