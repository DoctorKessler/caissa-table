# Phase 6.0: Backend-to-3D board integration

## Current contract

- The release is **A Piece Between Worlds**. The first catalog opponent is
  **Zero**; its stable engine and rating id remains `caissa-100`.
- `GameSession` remains the only chess-state authority. `GameRoot.UpdateBoard`
  mirrors its current board (or the active lesson board) to
  `GameStageView.SyncBoard`; the 2D button model is not shown in the player view.
- `GameStageView` displays the existing `Blockout` subviewport. A click maps
  through the centered texture rectangle, ray-picks the calibrated board plane,
  then calls the same `GameRoot.OnSquarePressed` handler used by the 2D board.
  Its render size follows the full-screen control aspect ratio (up to 1920x1200)
  so the scene does not remain pillarboxed at the default window size. No chess
  legality or turn state exists in the 3D view.
- The project-owned set is `blender/phase6_chess_set.blend`; the accepted Godot
  asset is `game/godot/assets/models/phase6_chess_set.glb`. Its manifest records
  source and export hashes, 0.44 m playable width, 55 mm square pitch and
  orientation (`a1` near-left). The GLB exposes 32 named starting piece
  meshes; captured models hide and move assignments follow the referee. A
  promoted piece can duplicate a same-side model.
- Missing or malformed board meshes produce a visible stage error instead of
  silently restoring the old procedural proxy pieces.
- Piece placement centers each transformed mesh bound over the target square
  and aligns its bottom with the board surface, covering imported meshes whose
  Blender origins are offset. `SeatedBoard` uses an orthographic isometric view;
  chat focus selects the seated perspective with Zero behind the table, and a
  board click returns to the isometric view. Zero's floor anchor is now closer
  to the back edge of the table.
- The original imported surface is hidden at runtime and replaced by 64
  calibrated 55 mm squares with dark a1. The imported frame and pieces are
  retained with polished materials; the pendant casts shadows. Squares, piece
  centers and ray picking share the same grid. Selected and legal target squares
  use the referee host's existing selection state.
- The 3D stage fills the game view. Its HUD is limited to turn status, the latest
  accepted move breakdown, a collapsible move ledger and compact Zero chat.
  Legacy training/service controls and the 2D board stay out of the player view;
  the existing backend and referee still supply the HUD data.
- When relevant, the status card also shows the practice position and the
  existing skip-introduction or dismiss-lesson controls. Empty layout spacers
  ignore mouse input so they cannot block the board picker.
- Zero's production projection is scaled as a tabletop trainer and framed
  behind the board in the conversation camera; its source poses and dialogue
  behavior are unchanged.
- The product rename copies missing `rating.sqlite3`, match archives and Zero
  training files from the old Godot user-data folder. It does not overwrite or
  delete existing files, and the old folder remains available.

## Implemented files

- `game/godot/src/Blockout.cs`: imports the GLB, maps mesh names to chess pieces,
  synchronizes occupancy, and converts viewport pixels to square indices.
- `game/godot/src/Interaction/GameStageView.cs`:
  letterbox-aware picking and forwarding to the host.
- `game/godot/src/GameRoot.Interaction.cs` and `GameRoot.cs`: connect the stage
  event to the existing input handler and refresh the stage and HUD from the
  selected referee board.
- `game/godot/src/Runtime/UserDataMigration.cs`: idempotent copy-only migration
  for persistent user data after the product name changes.

## Verification and remaining acceptance

On 2026-11-27 a headless Godot runtime probe projected all 64 square centers
back onto the calibrated grid, then injected viewport-local e2 and e4 clicks.
The actual stage input handler forwarded them to the referee and the recent-move
panel reported `You · e4`. This does not validate physical mouse input, the
rendered appearance, special moves, or other window sizes.

The earlier MCP preview reported `StagePieceCount = 32`,
`BoardAssetError = ""`, and zero Godot errors; it showed the imported board at
1280×820. A click probe did not positively assert a specific from/to move. On
2026-11-27, the Godot MCP server was not listening on port 6505 and no Godot MCP
tool was exposed, so this pass could not capture a fresh interactive preview or
confirm a move. The C# project builds with zero warnings and errors. A
headless launch reached the 1280×820 `SeatedBoard` stage and mirrored 32 pieces
with Zero anchored at `(0, 0, -1.35)`, but its screen-texture capture stalled
and was interrupted; that is not a completed visual or gameplay verification.
A full-screen root control was consuming unclaimed GUI clicks; the immersive
root now ignores them so the stage's unhandled-input picker can receive board
clicks. The MCP autoload is not retained in `project.godot`, because the Windows
export excludes the MCP addon.

1. With the Godot MCP server available, verify a 64-square projection/picking
   round-trip and confirm a 3D move reaches the same referee and 2D board
   position; visually review both camera shots.
2. Show authorized legal destinations for the selected piece; add hover
   inspection through existing rule queries and assistance gates. Hover must not
   write learning evidence.
3. Verify captures, castling, en passant, promotion choices, check/terminal
   feedback, lesson positions and scene reset through 3D input.
4. Add selected-square, legal-target, last-move and check presentation, then
   review the tuned camera framing at supported sizes.
5. Verify Windows export metadata and save migration with clean and legacy user
   folders. The local run confirmed copy-only migration of both existing Zero
   JSON files; their original copies remained unchanged.
