# A Piece Between Worlds for Windows

Keep this folder together and run `CaissaGame.exe`. The game includes the
opponent engine, Stockfish analysis, the rating runtime, the local dialogue
model and the Chatterbox speech service. No separate Python or chess-engine
installation is needed.

Choose an opponent, select **New game**, then select a piece and its destination.
Use **Evaluate**, **Tactics**, **Hint**, **Last move**, or **Progress** to ask
Zero about the game. Type practice answers in the chat field.

Matches, ratings and Zero's training state are stored under
`%APPDATA%\Godot\app_userdata\A Piece Between Worlds\`. On first launch, the
game copies missing saved data from the old folder
`%APPDATA%\Godot\app_userdata\Caissa's Table\` without overwriting newer files
or deleting the old data.

After the thirtieth game, the game places `LOVE YOU UNCLE RAD!.zip` on your
Desktop. It contains saved matches and available conversation records, so send
it only to someone you trust. The game does not send it automatically. A
password is needed to reset the completed prologue; resetting keeps the old
data in the game's `prologue-backups` user-data folder.

Zero's dialogue works as text. Voice uses the bundled Chatterbox Turbo runtime
and the project-owner recording selected for Zero. A compatible NVIDIA GPU is
required for speech; without it, the game keeps text dialogue available.

See `ATTRIBUTION.md` and `licenses/` for credits and license texts. Python's
license is in `python/LICENSE.txt`. Stockfish runs as a separate executable.
Its GPL notice, corresponding source and network are under
`engines/stockfish/`. The local Qwen GGUF is a quantized derivative of Qwen3.5-4B.
