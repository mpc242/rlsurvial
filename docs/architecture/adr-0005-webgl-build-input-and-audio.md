# ADR-0005: WebGL Build Pipeline, InputSystem Actions & WebGL-Safe Audio Interface

## Status
Accepted

## Date
2026-12-03

## Last Verified
2026-12-03

## Decision Makers
User, Technical Director (`TD-PHASE-GATE`), Unity Specialist (`6000.6.0f1` verified)

## Summary
To ship reliably to PC WebGL from CLI and eliminate Input/Audio hazards identified in project settings, `Assets/Settings/InputSystem_Actions.inputactions` renames `"Player"` to `"Gameplay"`, removes colliding template `1/2` bindings, enables generated C# wrapper code, and adds `UI/Pause` + `UI/Draft1..3`; meanwhile `WebGLBuilder.Build()` automates `Brotli` + `decompressionFallback` builds and `IAudioService` pools `<= 8` WebGL-safe `AudioSource` instances without `AudioMixer` DSP graphs.

## Engine Compatibility

| Field | Value |
|-------|-------|
| **Engine** | Unity `6000.6.0f1` |
| **Domain** | Input / Audio / Build |
| **Layer** | Foundation & Presentation |
| **Knowledge Risk** | MEDIUM (`com.unity.inputsystem` C# wrapper generation, `PlayerSettings.WebGL.debugSymbolMode` replaces `.debugSymbols`, WebGL `AudioContext` & no `AudioMixer` DSP) |
| **References Consulted** | `docs/engine-reference/unity/VERSION.md`, `docs/engine-reference/unity/deprecated-apis.md`, `docs/engine-reference/unity/modules/input.md`, `docs/engine-reference/unity/modules/audio.md`, `Assets/Settings/InputSystem_Actions.inputactions`, `ProjectSettings/ProjectSettings.asset` |
| **Post-Cutoff APIs Used** | `PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off`, `BuildPipeline.BuildPlayer(BuildPlayerOptions)` |
| **Verification Required** | WebGL CLI build passes (`BuildResult.Succeeded`), PlayMode test verifies `WASD` re-poll on `LockMovement(false)` and zero `1/2/3` draft hotkey collisions |

## ADR Dependencies

| Field | Value |
|-------|-------|
| **Depends On** | ADR-0001, ADR-0003 |
| **Enables** | `/test-setup`, Week-1 WebGL Smoke Build, Vertical Slice `#9 Audio & Feedback Manager` |
| **Blocks** | Input actions setup, automated WebGL builds, Audio implementation |
| **Ordering Note** | Resolves blocking template asset mismatches before coding Input and WebGL build automation |

## Context

### Problem Statement
Inspection of the repository revealed blocking mismatches: `Assets/Settings/InputSystem_Actions.inputactions` currently defines `"Player"` instead of `"Gameplay"`, binds `<Keyboard>/1` and `<Keyboard>/2` to `"Previous"`/`"Next"` (colliding with `Draft` card hotkeys `1/2/3`), and has `generateWrapperCode: 0`; `ProjectSettings.asset` sets `webGLDecompressionFallback: 0` (`webGLCompressionFormat: 0`), breaking local `serve` playback once compression is enabled; and Unity WebGL single-threaded playback lacks full native `AudioMixer` DSP support and blocks WebAudio until a user gesture occurs.

### Constraints
- `project.yaml` CLI build target invokes `-executeMethod WebGLBuilder.Build` (`commands.build`).
- Zero legacy `UnityEngine.Input` calls; zero `AudioSource.PlayClipAtPoint` (heap allocations).
- Single-threaded WebGL audio playback with voice cap and 1-click Play button audio unlock.

### Requirements
- Clean `Gameplay/Move`, `UI/Pause`, and `UI/Draft1..3` typed C# bindings without key conflicts.
- Automated `WebGLBuilder.Build()` returning proper non-zero exit code on failure and runnable compression fallback.
- Interface-isolated `IAudioService` for MVP stubbing and Vertical Slice drop-in.

## Decision

1. **InputSystem Actions Fix & Safe Unpause Polling:** Refactor `Assets/Settings/InputSystem_Actions.inputactions`: rename `"Player"` → `"Gameplay"` (keeping only `Move` 2DVector `WASD` + Arrows, stripping unused `1/2` bindings), add `UI/Pause` (`Escape`, `P`) and `UI/Draft1..3` (`1`, `2`, `3`), and enable `generateWrapperCode: 1` for strongly-typed C# access. Keep `Gameplay` enabled during Pause/Draft while `PlayerMovement` gates movement via `LockMovement(bool)`, clears buffered direction on `LockMovement(false)` / `Application.focusChanged(false)`, and reads live `Move.ReadValue<Vector2>()` cleanly.
2. **WebGL CLI Builder & Compression:** Implement `Assets/Scripts/Editor/WebGLBuilder.Build()` (inside `LastSpark.Editor.asmdef`) using `BuildPipeline.BuildPlayer(BuildPlayerOptions)`, checking `BuildReport.summary.result == BuildResult.Succeeded` (exiting with `EditorApplication.Exit(1)` in batchmode on failure), configuring `BuildTarget.WebGL`, `PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli`, `decompressionFallback = true`, `threadsSupport = false`, and `debugSymbolMode = WebGLDebugSymbolMode.Off`. Update `EditorBuildSettings.asset` once gameplay scenes exist.
3. **WebGL-Safe `IAudioService` (`<= 8` Voice Cap):** Define `IAudioService` (`PlaySfx(SfxId, float pitchVariation)`, `SetAudioMuted(bool)`, `UnlockAudioContext()` called on Title `Play` button click). Implementations must pool `<= 8` 2D `AudioSource` components (`spatialBlend = 0f`) with priority voice stealing, control mute/volume via `AudioListener.volume` / `AudioSource.volume` (no `AudioMixer` DSP snapshots/effects on WebGL), import short SFX with `DecompressOnLoad` mono, and never call `AudioSource.PlayClipAtPoint`.

### Architecture Diagram
```
InputSystem_Actions.inputactions (Generate C# Class = 1)
  ├── Gameplay/Move (WASD + Arrows) ──► PlayerMovement (gates on LockMovement + focusChanged)
  ├── UI/Pause (Esc + P) ──────────────► RunStateManager.TogglePause()
  └── UI/Draft1..3 (1, 2, 3) ──────────► CombatHUD / XpDraftService (after 0.2s unscaled lock)

WebGLBuilder.Build() ──► BuildPipeline.BuildPlayer(BuildTarget.WebGL, Brotli + DecompressionFallback)
```

### Key Interfaces
- `IAudioService`: `void PlaySfx(SfxCueId cue, float pitchVariance = 0f); void SetMuted(bool muted); void UnlockAudioContext();`
- `WebGLBuilder`: `public static void Build()` (`[MenuItem("Build/WebGL")]` + batchmode CLI target).

### Implementation Guidelines
- **Must** rename `"Player"` -> `"Gameplay"` and delete default `<Keyboard>/1`/`<Keyboard>/2` bindings in `InputSystem_Actions.inputactions` with `generateWrapperCode = 1`.
- **Must** keep `Gameplay` map enabled while gating movement via `LockMovement(bool)` and zeroing movement when `Application.focusChanged` reports `false`.
- **Must** use `BuildPipeline.BuildPlayer(BuildPlayerOptions)` and `PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off`; **must never** use deprecated `.debugSymbols` or swallow failed `BuildReport` results without `EditorApplication.Exit(1)`.
- **Must** pool `<= 8` 2D `AudioSource` instances and drive mute via `AudioListener.volume`; **must never** call `UnityEngine.Input`, `AudioSource.PlayClipAtPoint`, or rely on native `AudioMixer` DSP effects on WebGL.

## Alternatives Considered

### Alternative 1: Enable/Disable `Gameplay` Action Map on Every Draft/Pause
- **Description**: Call `actions.Gameplay.Disable()` on open and `Enable()` on close.
- **Pros**: Hardware separation of action maps.
- **Cons**: Re-enabling an action map mid-frame can miss already-held keys until the next `InputSystem.Update()`, causing a dead movement frame on unpause.
- **Rejection Reason**: Keeping `Gameplay` active and gating `PlayerMovement` velocity gives instant unpause responsiveness.

### Alternative 2: Uncompressed WebGL Builds Without `WebGLBuilder`
- **Description**: Build manually from Editor UI using default uncompressed settings.
- **Pros**: No build script needed.
- **Cons**: Multiplies WebGL download payload (`compressionFormat: 0`), breaks CLI verification in `project.yaml`, and fails silently without exit codes.
- **Rejection Reason**: Automated CLI build verification and reasonable WebGL load times require `WebGLBuilder` + `Brotli` + `decompressionFallback`.

## Consequences

### Positive
- Eliminates existing hotkey collisions on `1/2/3`, guarantees instant movement re-poll after Draft, and enables single-command WebGL builds playable locally via static HTTP servers.

### Negative
- Requires regenerating the typed C# `InputSystem_Actions` class whenever new bindings are added.

## Risks
- *Risk:* Browser refuses WebAudio playback before first user gesture.
  *Mitigation:* Title Screen `Play` button click directly triggers `IAudioService.UnlockAudioContext()`, paired with a one-time fallback hook on first pointer/key event.

## GDD Requirements Addressed

| GDD System | Requirement | How This ADR Addresses It |
|---|---|---|
| `input-and-player-movement.md` | `Gameplay/Move`, `UI/Pause`, unpause key re-poll, zero `UnityEngine.Input` | Refactored `InputSystem_Actions.inputactions` + `LockMovement(bool)` gating |
| `combat-hud-drafting-and-end-run-ui.md` | `1/2/3` Draft hotkeys, Pause Audio toggle (`SetAudioMuted`) | Dedicated `UI/Draft1..3` bindings + `IAudioService.SetMuted` |
| `systems-index.md` (#9 Audio VS) | WebGL voice cap & AudioContext unlock | Pooled `<= 8` `AudioSource`s + `Play` click unlock |

## Performance Implications
- **CPU**: Negligible (`<= 8` 2D audio voices, event-driven Input System callbacks).
- **Memory**: Short mono SFX loaded as `DecompressOnLoad` avoids runtime decode pauses.
- **Load Time**: `Brotli` + `decompressionFallback` slashes WebGL `.wasm`/`.data` download size.

## Migration Plan
1. Update `Assets/Settings/InputSystem_Actions.inputactions` and enable `generateWrapperCode: 1`.
2. Add `Assets/Scripts/Editor/WebGLBuilder.cs` during `/test-setup` / Story 1 so smoke WebGL builds run at end of Week 1.

## Validation Criteria
- PlayMode test verifies `1/2/3` triggers `UI/Draft` without firing unrelated actions and holding `W` across `LockMovement(true)->false` re-polls cleanly.
- Batchmode CLI runs `WebGLBuilder.Build` cleanly with exit code `0` producing a runnable `Builds/WebGL` directory.

## Related
- Depends on [ADR-0001](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0001-physics2d-isolation-and-spatial-grid.md), [ADR-0003](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0003-core-orchestration-and-event-bus.md)
- GDDs: `input-and-player-movement.md`, `combat-hud-drafting-and-end-run-ui.md`
