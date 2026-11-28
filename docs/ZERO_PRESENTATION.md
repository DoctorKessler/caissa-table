# Zero presentation (Phase 2, mounted in Phase 3)

> **Current playable renderer:** The stage uses the approved 3D morph-target
> model rather than the PNG sprite renderer described in the historical notes
> below. The same registry, controller and speech lifecycle select the eleven
> pose IDs. PNG renderers remain in the development comparison scene; see
> `docs/GAME_RUNTIME.md` for the current runtime and asset paths.

Status: **implemented and verified; mounted in the playable `Main.tscn` via the
Phase 3 `GameStageView`.** This document covers the reusable character scene, the
semantic pose registry, the presentation lifecycle controller, the development
stage and panel, the renderer investigation, and the production wiring. The
dialogue transaction layer that drives this presentation is documented in
`docs/ZERO_INTERACTION.md`.

The approved silhouette artwork is unchanged. No Blender file, exported PNG,
manifest camera, manifest anchor or production POV was edited. `registry.json`
adds selection metadata only.

## Assumptions and architecture

`game/godot/scenes/Main.tscn` remains a 2D `Control` (`GameRoot.cs`). Phase 3
mounts the existing blockout room inside its left column through
`GameStageView`, which displays the blockout's own `SubViewport` texture. There
is no second room and no `Main3D.tscn`; the blockout is the **existing production
chess environment** and its `SeatedTrainer` POV is the production trainer shot.

```
ZeroStage.tscn (inherits Blockout.tscn)
└─ StageView / StageContainer / Shot (SubViewport, OwnWorld3D)
   ├─ RoomBlockout, TableBlockout, BoardBlockout, PendantLamp, PovCamera
   ├─ ZeroReviewBackdrop                 optional dev-only contrast card
   └─ ZeroAnchor (Marker3D, (0, 0, -1.90))
      └─ ZeroProjection.tscn
         ├─ Sprite3DPoseRenderer        Node3D, direct child: inherits the marker
         ├─ CharacterAnimationHost      Node2D sibling controller, Renderer = ../Sprite3DPoseRenderer
         ├─ CharacterPresentationController
         └─ Sprite3DSinglePlanePoseRenderer   optional, created at runtime, hidden by default
```

The renderer must be a **sibling of the `Node2D` host**, not its child. A
`CanvasItem` breaks `Node3D` transform inheritance: with the original child
layout the renderer reported `global=(0,0,0)` and rendered at the world origin
instead of the marker. `CharacterAnimationHost` now accepts any `IPoseRenderer`
in the same scene tree and exposes `TryRebindRenderer` for the comparison path.
The isolated 2D/3D host smoke still uses a renderer child and passes.

The environment owns `ZeroAnchor`. `Blockout` creates it at the trainer spot
`(0, 0, -1.90)` and never lets the character choose its own world placement.
`ZeroProjection` is instanced under that marker, so its local origin is the
approved texture-foot anchor.

The production POV presets are unchanged:

| Preset | Position | Pitch | FOV | Use |
| --- | --- | ---: | ---: | --- |
| Seated board | `(0, 1.36, 0.02)` | −30.5° | 34° | Board observation |
| Seated trainer | `(0, 1.36, 0.02)` | +1.5° | 32° | Production trainer shot; head-to-waist by design |
| Leaned gameplay | `(0, 1.66, −0.20)` | −48° | 34° | Board play |
| Character inspection | `(0, 1.36, 0.02)` | −14° | 62° | **Development only**; production eye position, wide review lens |

The `CharacterInspection` preset is not part of production framing. It lets the
panel and the pose matrix inspect the full silhouette from the actual production
eye position. The production `SeatedTrainer` shot remains head-to-waist, as
specified in `docs/SCENE_INTEGRATION_PLAN.md`.

`ZeroReviewBackdrop` is an optional, dev-only unshaded card behind the
character, enabled with `CAISSA_ZERO_REVIEW_BACKDROP=1`. It is off by default so
the development stage shows the actual room and table. It is not part of
`ZeroProjection` or of production flow. The approved silhouette is legible
against the dark blockout wall in the production capture, but the final
environment should still confirm readability under its shipping lighting and set
treatment.

## Files and modifications

New in Phase 2:

- `game/godot/assets/poses/zero/registry.json` — semantic registry for the
  eleven approved poses.
- `game/godot/src/Presentation/Characters/PresentationContracts.cs` — state,
  cue and lifecycle contracts.
- `game/godot/src/Presentation/Characters/CharacterPoseRegistry.cs` — manifest +
  registry validation, tag matching, compatibility, fallback and weights.
- `game/godot/src/Presentation/Characters/CharacterPresentationController.cs` —
  lifecycle, selection, holds, audio binding and diagnostics.
- `game/godot/src/Presentation/Characters/ZeroProjection.cs` and
  `game/godot/scenes/ZeroProjection.tscn` — reusable production character.
- `game/godot/src/Presentation/Characters/Sprite3DSinglePlanePoseRenderer.cs` and
  `game/godot/src/Presentation/Characters/PoseSinglePlaneMask.gdshader` — optional
  renderer prototype.
- `game/godot/src/Presentation/Characters/ZeroPresentationDevPanel.cs` — debug
  panel.
- `game/godot/scenes/dev/ZeroStage.tscn` — inherited blockout stage.
- `game/godot/scenes/dev/ZeroPresentationSmoke.cs/.tscn` and
  `game/godot/scenes/dev/PoseRendererComparisonSmoke.cs/.tscn` — acceptance and
  comparison checks.
- `docs/ZERO_PRESENTATION.md` — this document.

Modified:

- `game/godot/src/Presentation/Characters/CharacterAnimationHost.cs` — accepts a
  same-tree renderer instead of requiring a child; adds `TryRebindRenderer`.
- `game/godot/src/Blockout.cs` — stage flags, `ZeroAnchor`, Zero mount, dev
  review card, stage/camera captures, POV helper, shot-viewport access and the
  Phase 3 referee board mirror.
- `game/godot/src/Presentation/Characters/CharacterPresentationController.cs` —
  Phase 3 `IInteractionPresentation`, gated `BindVoice` and `RestoreIdle`.
- `game/godot/export_presets.cfg` — includes `*.json` so the manifest and
  registry are available in a packaged build; `all_resources` includes the
  Phase 3 WAV fixture.
- `docs/GAME_RUNTIME.md` — production stage, panel and wiring notes.

Phase 3 adds `GameStageView.cs`, `GameRoot.Interaction.cs`, the interaction
layer under `game/godot/src/Interaction/` and `docs/ZERO_INTERACTION.md`. The
approved Blender source, exported silhouette PNGs, pose manifest, production
POV definitions and `Main.tscn` scene file were not regenerated or redesigned.

## Pose registry

`game/godot/assets/poses/zero/registry.json` (`caissa/character-pose-registry/v1`)
joins the approved manifest to selection metadata. `CharacterPoseRegistry.Load`
reads the manifest for textures, canvas, scale and anchor, then validates that
the registry and manifest describe exactly the same eleven stable ids. It
rejects duplicate or missing ids, unregistered fallback references, textures
that are not 500×700, non-positive weights, invalid hold windows, a non-idle
default and an empty idle or speaking set.

The tags are drawn from the existing manifest tags and the intent wording in
`config/zero-poses.json`. No asset or pose was invented.

| Pose | Idle | Speaking | Weight | Hold (s) | Fallback |
| --- | :---: | :---: | ---: | ---: | --- |
| `neutral_1` | yes | yes | 1.00 | 2.6–4.6 | — (default) |
| `neutral_2` | yes | yes | 0.90 | 2.6–4.6 | `neutral_1` |
| `thinking` | no | no | 1.00 | 1.5–3.0 | `neutral_1` |
| `eureka` | no | yes | 0.90 | 2.0–3.4 | `neutral_2` |
| `arms_folded` | yes | yes | 0.70 | 2.4–4.2 | `neutral_1` |
| `hands_clasped` | yes | yes | 0.70 | 2.4–4.2 | `neutral_1` |
| `talking_1` | no | yes | 1.00 | 2.4–3.8 | `neutral_1` |
| `talking_2` | no | yes | 0.90 | 2.4–3.8 | `neutral_1` |
| `talking_3` | no | yes | 0.90 | 2.4–3.6 | `neutral_1` |
| `talking_4` | no | yes | 0.70 | 2.2–3.4 | `neutral_1` |
| `talking_5` | no | yes | 0.45 | 2.2–3.2 | `neutral_1` |

Semantic tags:

- `neutral_1` — emotions `neutral, calm, dry`; intents `idle, listen, statement, default, calm`
- `neutral_2` — emotions `neutral, calm, quiet`; intents `idle, listen, attentive, calm, quiet`
- `thinking` — emotions `thoughtful, considering`; intents `process, consider, reflect`
- `eureka` — emotions `confident, pleased, surprised, insightful`; intents `insight, reveal, discovery`
- `arms_folded` — emotions `skeptical, annoyed, frustrated, guarded`; intents `evaluate, challenge, doubt, dry, smug`
- `hands_clasped` — emotions `concerned, patient, restrained, quiet`; intents `reassure, concern, wait, quiet`
- `talking_1` — emotions `neutral, confident`; intents `speak, explain, present, calm`
- `talking_2` — emotions `pleased, confident, warm`; intents `speak, explain, invite, question`
- `talking_3` — emotions `confident, measured`; intents `speak, emphasis, coach, measured`
- `talking_4` — emotions `surprised, heated, animated`; intents `speak, emphasis, surprise, heated`
- `talking_5` — emotions `amused, smug, wry`; intents `speak, shrug, humor, punctuation, dry`

The registry's emotion tags include the validated `DialogueLine.Expression`
vocabulary (`neutral`, `confident`, `annoyed`, `surprised`, `pleased`,
`frustrated`) and intent tags include the validated `Delivery` vocabulary
(`calm`, `smug`, `dry`, `heated`, `quiet`). The controller accepts both a cue
and, for Zero's registry-backed `SpeechBeatPlan`, a registered pose id.

### Selection

`CharacterPresentationController` owns selection. It never duplicates the
host's presentation and fade queue; it calls
`CharacterAnimationHost.SetPresentation` with a per-pose group id.

1. Filter to state-compatible poses: Idle/Listening require `idle`, Speaking
   requires `speaking`; Processing always presents the thinking pose (and
   retains its cue for the following speaking entry). Settling does not request
   a new pose.
2. Try exact emotion + intent, then emotion only, then intent only, then the
   state default (`listen` for Listening, `process` for Processing, the
   compatible set otherwise).
3. Exclude the immediately previous pose when at least two candidates remain.
4. Pick by authored weight using a seeded `RandomNumberGenerator`
   (`selection_seed = 23063`). A fixed seed and call sequence reproduce the same
   sequence; this is deterministic, not clock- or network-driven.
5. Sample a hold uniformly in `[hold_min_seconds, hold_max_seconds]`. Idle,
   Listening and Speaking cycle when the hold expires. Processing holds the
   thinking pose while the external request is in flight, which may exceed the
   pose's max hold; the application state owns that duration.
6. Unknown poses and tags never reach a texture. They use the authored one-step
   `fallback_pose` (for example `eureka` → `neutral_2`), then the package default
   `neutral_1`, then the first registered pose; the reason is recorded in
   `LastResolution`.

`DefaultPoseId` starts the scene and is the final fallback. `InspectPose` is a
development-only direct path; it bypasses state compatibility but still
validates the id against the registry.

## Authored voice pack

`lore/zero/opening.json`, `opening.md`, `commentary.md`, `reactions.json` and
`personality.md` are the authored Zero voice pack. The opening stores semantic
emotion/intent pairs rather than pose ids; every beat resolves to one of the
existing eleven approved speaking poses (see `lore/zero/voice-pack.md`). The
hesitation beat uses `arms_folded` because `thinking` is registered but not
speaking-compatible. No pose, texture, animation state or camera preset was
added. Phase 4.5 wires the opening into the existing playback lifecycle; 31
unapproved Chatterbox candidates exist under `candidates/`, and only approved
clips can take precedence over live synthesis. See `docs/PHASE4_5_REPORT.md` for
the generated durations and the outstanding human audition.

## Presentation lifecycle

`CharacterPresentationController` implements `IPresentationLifecycle`:

| State | Entry | Behavior | Exit |
| --- | --- | --- | --- |
| Idle | `ResetToIdle`, initialization | Weighted idle holds | Listening/Processing/Speaking |
| Listening | `BeginListening(cue)` | Listener-compatible holds | Processing/Speaking |
| Processing | `BeginProcessing(cue)` | Holds the approved thinking pose | Speaking/Listening/Idle |
| Speaking | `BeginSpeaking(cue, poseId?)` | Speaking-compatible holds while audio plays | Settling |
| Settling | `EndSpeaking`, `NotifyAudioFinished`, bound audio `Finished`, interrupt | Holds the last pose for `SettleSeconds` (0.35) | Idle |

Audio is authoritative for Speaking. `BindVoice(AudioStreamPlayer)` subscribes
only to `Finished`; when the stream ends the controller enters Settling and then
Idle. It never starts, stops or reads audio. A text-only line must call
`EndSpeaking()`; a source with an audible lifetime but no bound player can call
`NotifyAudioFinished()` at its end. `EndSpeaking(interrupted: true)` is safe from
any speaking state. Rapid interrupts cannot leave the renderer busy or translucent:
the host bounds the fade backlog and the smoke asserts one fully opaque layer
after settling.

The LLM boundary is intentionally narrow:

- `PresentationCue` carries two semantic strings only.
- `BeginSpeaking` may receive Zero's `SpeechBeatPlan.Beats[0].PoseId`; it must
  be registered and speaking-compatible or it is replaced.
- No API accepts a texture, node path, timer, node reference, renderer property
  or arbitrary script.
- `InspectPose` and the dev panel are debug surfaces and are not reachable from
  the dialogue client.

## Scenes, controls and captures

`res://scenes/ZeroProjection.tscn` is the reusable production character. Its
exports are the manifest path and registry path; `UseSinglePlaneAtStart` is off
by default.

`res://scenes/dev/ZeroStage.tscn` inherits `Blockout.tscn` and sets
`CaptureOnReady = false`, `DisplayStage = true`, `MountZero = true`,
`InitialPov = SeatedTrainer`. It is a development scene. `Blockout` creates the
`ZeroAnchor` marker, replaces the static trainer, mounts `ZeroProjection`, and
adds the dev panel only when `OS.IsDebugBuild()` is true.

Run it:

```bash
Godot_v4.7.2-stable_mono_win64_console.exe --path game/godot \
  --resolution 1280x820 res://scenes/dev/ZeroStage.tscn
```

The panel provides:

- lifecycle buttons for Idle, Listening, Processing, Speaking, Settling and
  Interrupt;
- pause/resume hold cycling;
- emotion and intent option buttons populated only from the registry, with
  Apply/Clear;
- a transition-duration slider;
- two-sprite/single-plane renderer selection;
- production trainer / full-body inspection camera selection;
- direct buttons for all eleven registered poses;
- a simulated dialogue cycle and a 1.1 s generated tone that drives a real
  `AudioStreamPlayer`, so Speaking → Settling is audio-driven;
- live state, pose, cue, hold, resolution, request, fade, busy, layer opacity,
  renderer mode, registry count and camera diagnostics.

The panel is not referenced by `Main.tscn`, and both its creation and its own
`_Ready` are gated on `OS.IsDebugBuild()`. A release build has no panel node.

Capture helpers:

```bash
# Production trainer POV, 780x650
CAISSA_ZERO_STAGE_CAPTURE=1 Godot... --resolution 1280x820 \
  res://scenes/dev/ZeroStage.tscn

# 3x4 contact sheet, eleven poses, production-eye inspection lens
CAISSA_ZERO_POSE_MATRIX=1 Godot... --resolution 1280x820 \
  res://scenes/dev/ZeroStage.tscn

# Whole stage window including the dev panel, 1280x820
CAISSA_ZERO_STAGE_UI_CAPTURE=1 Godot... --resolution 1280x820 \
  res://scenes/dev/ZeroStage.tscn
```

Artifacts: `artifacts/zero_production_stage.png`,
`artifacts/zero_pose_matrix.png`, `artifacts/zero_stage_ui.png`.

The isolated regression scene remains
`res://scenes/dev/Sprite3DPosePreview.tscn`; it still uses the manifest
orthographic camera and its own dev room reconstruction, and was not changed.

## Renderer investigation

The established `Sprite3DPoseRenderer` draws two `Sprite3D` layers and fades
both alphas simultaneously. At mid-fade both black silhouettes are partially
transparent, so the room shows through the body and overlapping limbs can draw
over each other. The incoming layer is raised one render-priority step and moved
to the last child index; the host queues at most one latest request.

The optional `Sprite3DSinglePlanePoseRenderer` uses one quad and
`PoseSinglePlaneMask.gdshader`. The shader samples the two approved alpha masks
and chooses one source per pixel with an ordered screen-space threshold. Solid
regions stay fully opaque; only the source masks' antialiased edges contribute
partial alpha. There is no second transparent draw and no cross-layer sorting.
The quad has the same canvas size, 280 px/m scale and `(anchor_y − height/2)`
offset as the sprite path, so switching renderers cannot move the character.

`res://scenes/dev/PoseRendererComparisonSmoke.tscn` fades two disjoint synthetic
64×64 masks for one second, samples the interior of both masks at 0.5 s and
writes `artifacts/pose_renderer_comparison.png` (left: two-sprite, right:
single-plane).

| Renderer at mid-fade | Interior covered px | Translucent px | Fraction | Min alpha |
| --- | ---: | ---: | ---: | ---: |
| Two-sprite cross-fade | 1,922 | 1,922 | 1.000 | 0.490 |
| Single-plane mask | 963 | 0 | 0.000 | 1.000 |

The single-plane "covered" count is lower because at 50% dissolve each pixel
chooses one source; every selected pixel is alpha 1.0. The comparison therefore
confirms the suspected transparency in the established renderer and confirms
that the prototype removes it.

**Decision: keep the two-sprite renderer as the production default.** The
comparison demonstrates the improvement but does not yet justify replacing a
mature path: Sprite3D provides full billboard and alpha-cut behavior, the
single-plane shader is new and has only synthetic-mask coverage, and the
production camera is fixed while future camera work may not be. The single-plane
path is a dev-selectable prototype and a documented candidate for a later
comparison against real art and camera motion. No approved renderer or artwork
was changed.

## Production integration points

1. **Scene placement.** Instance `res://scenes/ZeroProjection.tscn` under the
   environment-owned `Marker3D` (the blockout uses `ZeroAnchor` at
   `(0, 0, -1.90)`). Do not move the renderer or host into a `CanvasItem`
   subtree; `Node2D` breaks the 3D transform chain.
2. **Audio.** Bind the production voice player once:
   `controller.BindVoice(audioPlayer)`. When TTS playback starts, call
   `controller.BeginSpeaking(new PresentationCue(line.Expression,
   line.Delivery), line.PoseId)`. `AudioStreamPlayer.Finished` drives Settling
   and Idle. A text-only line must call `controller.EndSpeaking()`; a simulated
   or external audio source can call `controller.NotifyAudioFinished()`.
3. **Dialogue events.** Call `BeginListening` when the player opens/starts a
   dialogue turn, `BeginProcessing` when the request is sent, and
   `BeginSpeaking` when the validated reply/audio starts. `RequestCue` may be
   called with a model-authored emotion/intent while a state is active; it never
   changes the state.
4. **Zero pose ids.** `ZeroChatReply.Plan.Beats[0].PoseId` and
   `DialogueLine.PoseId` are already registry-checked by `Caissa.Core`. The
   same id can be passed to `BeginSpeaking`; the Godot registry re-validates it
   and rejects a non-speaking pose.
5. **Main window.** `Main.tscn` mounts `GameStageView` in its left column. The
   view loads the existing blockout with `CaptureOnReady=false`,
   `DisplayStage=false`, `MountZero=true`, `MirrorBoard=true` and
   `InitialPov=SeatedTrainer`, then displays the blockout's own `SubViewport`
   texture. The `CharacterPresentationController` is bound to the interaction
   coordinator's dedicated voice player; the legacy `GameRoot._voice` path was
   removed so there is one audio authority. The playable flow never constructs a
   second 3D world or a second character. The dialogue contract is in
   `docs/ZERO_INTERACTION.md`.

The export preset includes `*.json` and `all_resources`, so the manifest,
registry and Phase 3 WAV fixture are available at runtime. The Windows export
itself was not rebuilt in this phase.

## Verification

- `dotnet build game/godot/CaissaGame.csproj --nologo` — **0 warnings, 0 errors**.
- `res://scenes/dev/ZeroPresentationSmoke.tscn` (headless) — **PASS**:
  registry/manifest set, 500×700, 280 px/m, anchor 616, 12 host groups, initial
  Idle/default, Listening→idle-compatible, one-step fallback (`eureka`→
  `neutral_2`, missing→`neutral_1`), Processing→thinking, emotion+intent→
  `arms_folded`, incompatible and unregistered speaking ids rejected, unknown
  tags stay registered, 24 consecutive idle selections never repeat the
  previous pose, rapid/interrupted speech and audio completion settle to Idle
  with one opaque layer, every approved pose inspects, unknown inspection falls
  back, and both renderer switches preserve the pose.
- `res://scenes/dev/CharacterAnimationHostSmoke.tscn` (headless) — **PASS**
  after the same-tree renderer validation change.
- `res://scenes/dev/Sprite3DPosePreview.tscn` (headless) — **exit 0**; the
  isolated preview still loads and reports the manifest anchor.
- `res://scenes/dev/ZeroStage.tscn` (headless) — **exit 0**; the projection is
  at `(0, 0, -1.9)`, the crossfade renderer is at `(0, 0, -1.9)`, and its
  settled layer is at `(0, 0.95, -1.9)` with the 500×700 texture.
- `PoseRendererComparisonSmoke` (windowed) — **PASS**; table above.
- Captures inspected: production trainer POV (`780×650`, head/torso anchored at
  the trainer spot, room wall), the 11-pose matrix (all poses, full silhouette,
  room/table), the stage UI (`1280×820`, panel diagnostics and controls), and
  the renderer comparison. The opt-in review card was also inspected separately;
  it is not the default view.
- `git diff --check` — exit 0 with only the repository's pre-existing CRLF
  warnings.

### Phase 3 production-mount checks

- `InteractionSmoke` (headless) — **PASS**; includes a real `Blockout` mount, Zero
  under the anchor, 32 starting proxy pieces and 31 after a referee capture.
- `Main.tscn` (headless, scripted/silent) — stage at the `SeatedTrainer` POV,
  Zero at `(0, 0, -1.9)`, 32 mirrored pieces, session-start and player-move
  lines completed through Speaking and Idle.
- `Main.tscn` with real Qwen3.5-4B and Chatterbox Turbo — a gameplay line after
  `e2e4` returned `from_model=True`, `pose=talking_1`, `gen_ms=1529`,
  `voice_ms=2059`, `play_ms=3199` and finished `phase=Completed`; the real audio
  player therefore owned a non-zero speaking lifetime.
- The full interaction record, including the silent/prerecorded sequence and
  the warm-up fallback caveat, is in `docs/ZERO_INTERACTION.md`.

## Unresolved and limitations

- **Production mount is wired but not visually asserted.** `Main.tscn` now
  mounts the blockout and Zero at the production anchor; its logs and the stage
  smoke verify coordinates, texture and referee mirroring. No screenshot or
  full-window interaction pass was added in Phase 3.
- **Production trainer framing is head-to-waist.** Full-body pose review uses
  the development inspection lens at the production eye position; production
  POVs were not retuned.
- **Silhouette contrast in the room.** The approved figure is pure black and the
  blockout wall is very dark. It is legible in the production capture and matrix,
  and the opt-in review card is available for higher contrast, but final shipping
  lighting and set treatment should confirm readability.
- **Single-plane parity.** The prototype has no full Sprite3D billboard/alpha-cut
  behavior and was measured with synthetic masks only. It is not the default.
- **Audio timing.** The dev panel still uses a generated tone. Phase 3 adds
  the real prerecorded WAV path and a real Chatterbox run: `play_ms=3199` for a
  gameplay line and `play_ms=6169` for a longer free-form line, both gated by
  `AudioStreamPlayer.Finished`. The prerecorded fixture is a timing signal, not
  a voice performance.
- **Tuning.** Weights and hold windows are authored Phase 2 values, not
  playtested; `Processing` intentionally holds beyond its max while a request is
  outstanding.
- **Foot visibility.** The production table occludes the feet in the player
  POV. The anchor is verified numerically (marker at the feet, renderer layer
  offset `+0.95 m`, manifest row 616) rather than by an unobstructed foot shot.
- **Export.** The JSON include filter and `all_resources` cover the runtime
  data and WAV, but no Windows export or packaged-build run was performed in
  this phase.
- Changes are uncommitted; no commit, push or deployment was made.
