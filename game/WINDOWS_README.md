# Caissa's Table for Windows

Keep this folder together and run `CaissaGame.exe`. The game includes the
opponent engine, Stockfish analysis, the rating runtime, the local dialogue
model and the Chatterbox speech service. No separate Python or chess-engine
installation is needed.

Choose an opponent, select **New game**, then select a piece and its destination.
Use **Evaluate**, **Tactics**, **Hint**, **Last move**, or **Progress** to ask
Zero about the game. Type practice answers in the chat field.

Matches and ratings are stored under
`%APPDATA%\Godot\app_userdata\Caissa's Table\`. The game creates the rating
database after the first rating operation.

Zero's dialogue works as text. Voice uses the bundled Chatterbox Turbo runtime
and the project-owner recording selected for Zero. A compatible NVIDIA GPU is
required for speech; without it, the game keeps text dialogue available.

See `ATTRIBUTION.md` and `licenses/` for credits and license texts. Python's
license is in `python/LICENSE.txt`. Stockfish runs as a separate executable.
Its GPL notice, corresponding source and network are under
`engines/stockfish/`. The local Qwen GGUF is a quantized derivative of Qwen3.5-4B.
