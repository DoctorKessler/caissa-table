# Character voices

Chatterbox Turbo clones from a short reference clip. The service looks for
`<voice id>.wav` here. Zero's selected voice ID comes from
`lore/zero/voice-manifest.json` and is recorded in the generated
`tts/TTS_MANIFEST.json`.

- 6–10 seconds, one speaker, clean, no music, mono, 24 kHz or higher.
- `sam.wav` is an original recording by the project owner. Its SHA-256 is
  recorded in `docs/SOURCE_LEDGER.md`; the Windows package includes only the
  selected voice file.
- Record or license every other clip explicitly before adding it to a release.
- Missing files are not an error: the model falls back to its default voice.
- Other `*.wav` files stay gitignored until their rights are recorded. Keep the
  clip's SHA-256 in `docs/SOURCE_LEDGER.md`.

To add one during development:

```bash
cp my-clip.wav services/tts/voices/collector.wav
curl -s http://127.0.0.1:8765/voices
```
