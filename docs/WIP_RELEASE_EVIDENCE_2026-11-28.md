# Windows WIP delivery evidence — 2026-11-28

## Scope

**A Piece Between Worlds**, Windows x64 desktop work-in-progress build. Engine:
Godot 4.7.2 .NET. This is a local WIP delivery, not a final game release or a
release of the separate contest engine.

## Artifacts

- Exported executable: `build/windows/CaissaGame.exe` (210,704,928 bytes).
- SHA-256: `5b84737c7d147ef02a0a871439b0b5c7f424e5ff5bebdcde4b4094ff74a11a2b`.
- Runtime package: `build/windows/COPY_MANIFEST.json`, 33,818 hashed external
  files, including bundled chess engines, CPython rating runtime, local LLM,
  semantic-memory model, Chatterbox runtime/model, attribution and the selected
  project-owner voice recording.
- Desktop delivery: `C:\Users\cvmat\Desktop\A Piece Between Worlds WIP\`.
  The existing Desktop shortcut now targets its `CaissaGame.exe`. The previous
  default executable was preserved as `CaissaGame-PreviousDefault-2026-11-28.exe`.

## Checks

| Check | Command/input | Environment | Observed outcome | Status |
| --- | --- | --- | --- | --- |
| Python suite | `python -m pytest tests -q` | Workspace `.venv`, Windows | All tests passed | Pass |
| C# suite | `dotnet test tests/Caissa.Core.Tests/Caissa.Core.Tests.csproj --no-restore -v minimal` | .NET 8 | 393 passed, 0 failed | Pass |
| Game assembly | `dotnet build game/godot/CaissaGame.csproj --no-restore -v minimal` | .NET 8 | 0 warnings, 0 errors | Pass |
| Godot import | Godot 4.7.2 `--headless --editor --quit` | Windows x64 | Import completed; editor noted an ignored nested `project.godot` in the MCP undo cache | Pass with warning |
| Export templates | `python scripts/install_godot_templates.py --check` | Godot 4.7.2 mono templates | Pinned version present and complete | Pass |
| AI runtime assets | `python scripts/setup_ai.py --verify` | Local pinned files | llama.cpp runtimes, Qwen model and embedding model hashes matched | Pass |
| TTS service | `python scripts/start_tts.py --check` | CUDA, Chatterbox Turbo | Ready with the selected `sam` voice; service stopped after the check | Pass |
| Windows package | `python scripts/package_windows_export.py` | Windows x64 | 33,818 external files packaged and recorded in the manifest | Pass |
| Packaged runtime | `python scripts/verify_windows_export.py --build-dir build/windows --restart-smoke --json` | Isolated temp profile, Windows x64, GPU backend | Caissa UCI, Stockfish, rating write/read, real 24 kHz `sam` WAV, model-authored LLM dialogue, service restart and child-process shutdown all passed | Pass |
| Desktop copy | SHA-256 comparisons for the executable, changed lore/attribution files and manifest | Desktop WIP folder | Executable matches the verified export; updated runtime data matches the export hashes; shortcut target confirmed | Pass |
| Whitespace | `git diff --check` | Working tree | No whitespace errors; Git reports existing CRLF-to-LF normalization warnings | Pass with warning |
| Contest packer | `python -m forge.cli build` | Workspace contest toolchain | Generated `submission/main.py` is 7,634 bytes against the 4,096-byte cap | Fail; blocks contest-entry release |
| Committed-tree audit | `python -m forge.cli audit` | Checkpoint `HEAD` | Passed: committed `main.py` 3,809 bytes; tree 5,363 bytes across 3 files. Audit also reports the generated working tree differs from the committed entry. | Pass |
| Official practice trial | `python -m forge.cli test --official` | Contest kit | Not run; this starts a real practice trial and may consume contest quota | Not run |

## Gameplay review

The staged package smoke exercised the bundled services and referee integrations
without using the player's existing save directory. A full visual playthrough
and manual board-input review were not performed in this pass. The smoke selected
the GPU LLM backend; it does not establish performance on a GPU-less machine.

## Assets and rights

The package includes the user-created chess set and the project-generated
panoramic sky. The attribution notice now also identifies the separate
QBX-derived Zero morph-pose model and points to the recorded permission and
hashes in the source ledger. Zero's packaged voice is the existing project-owner
recording; no new TTS lines were generated for this delivery.

The current background is the static procedural panoramic sky. The supplied
`.ogv` loop remains a project reference and is not used or included in this
Windows export.

## Limitations and next steps

- The local WIP game passed its packaged runtime smoke. This delivery does not
  release the contest engine. Its committed-tree audit passes, but a fresh
  contest build currently exceeds the 4,096 B entry cap; no real official trial
  was run because it may consume quota.
- The prologue reset check stores a fast hash of a low-entropy password in the
  game code. Anyone who obtains the source or executable can guess it offline;
  it is a casual local lock, not a secure secret boundary.
- No full visual/gameplay pass or GPU-less target-machine test was performed.
