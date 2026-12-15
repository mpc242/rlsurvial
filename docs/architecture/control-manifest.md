# Control Manifest

> **Engine**: Unity `6000.6.0f1` (`URP 2D 17.6.0`, `Box2D`, `WebGL`)
> **Last Updated**: `2026-12-03`
> **Manifest Version**: `2026-12-03`
> **ADRs Covered**: `ADR-0001`, `ADR-0002`, `ADR-0003`, `ADR-0004`, `ADR-0005`, `ADR-0006`
> **TD-MANIFEST**: `skipped — Lean mode`
> **Status**: Active — regenerate with `/create-control-manifest update` when ADRs change

This manifest is a programmer's quick reference taken from the Accepted ADRs, the technical preferences, and the Unity `6000.6.0f1` reference docs. For the reason behind a rule, read its ADR.

---

## Foundation Layer Rules

*Applies to: Object Pooling, Input System, Box2D Physics2D isolation, WebGL build tooling, camera safe-frame*

### Required Patterns
- **Set `Physics2DSettings.asset` gravity to `(0, 0)`, define explicit layers (`Player`, `Enemy`, `Projectile`, `ArenaBounds`), and isolate `m_LayerCollisionMatrix` so `Enemy x Enemy` and `Projectile x Projectile` never generate Box2D contacts** — source: `ADR-0001`
- **Clamp `TimeManager.asset` `Maximum Allowed Timestep` to `0.05f` and clamp unscaled UI/grace timers (`Mathf.Min(Time.unscaledDeltaTime, 0.05f)`)** — source: `ADR-0001`
- **Use `Rigidbody2D.linearVelocity`, `gravityScale = 0f`, `RigidbodyConstraints2D.FreezeRotation`, `CollisionDetectionMode2D.Continuous`, and zero-friction `PhysicsMaterial2D` on both Player and `ArenaBounds`** — source: `ADR-0001`
- **Pre-warm `320` instances at `Awake()` (`120` enemies incl. `5` priority slots, `80` FIFO projectiles, `80` merge-capable XP gems, `40` FIFO VFX) using a single unified `PooledEnemy` prefab + `EnemyConfig` `ScriptableObject`** — source: `ADR-0002`
- **Reset `SpriteRenderer.sprite`, `color = Color.white`, `flipX = false`, `sharedMaterial = DefaultEnemyMaterial`, `localScale = Vector3.one`, `Collider2D.enabled`, and `Rigidbody2D.linearVelocity = Vector2.zero` inside `IPoolable.OnRelease()` / `OnAcquire()`** — source: `ADR-0002`
- **Key internal lookup tables by `EntityId` (`Object.GetEntityId()`) and clear static registries/delegates with `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`** — source: `ADR-0002`
- **Refactor `Assets/Settings/InputSystem_Actions.inputactions`: rename `"Player"` -> `"Gameplay"`, strip colliding default `1/2` bindings, enable `generateWrapperCode = 1`, keep `Gameplay` enabled while gating velocity in `PlayerMovement.LockMovement(bool)`, and zero input on `Application.focusChanged(false)`** — source: `ADR-0005`
- **Automate WebGL builds in `Assets/Scripts/Editor/WebGLBuilder.Build()` (inside `LastSpark.Editor.asmdef`) via `BuildPipeline.BuildPlayer(BuildPlayerOptions)` with `Brotli` + `decompressionFallback = true`, `threadsSupport = false`, `WebGLDebugSymbolMode.Off`, and `EditorApplication.Exit(1)` on build failure** — source: `ADR-0005`

### Forbidden Approaches
- **Never attach `Rigidbody2D` or `Collider2D` to XP Soul Gems or interior tombstone props** — causes WebGL broadphase churn and snags kinematic enemy steering — source: `ADR-0001`
- **Never call `Instantiate` or `Destroy` after `Awake()` pre-warm, use `int GetInstanceID()` / cast `EntityId`, or leave unreset static caches across skipped Domain Reload runs** — causes WebGL GC spikes and stale editor state — source: `ADR-0002`
- **Never toggle `actions.Gameplay.Disable()/Enable()` around Draft/Pause or call `UnityEngine.Input`** — causes missed unpause movement frames and violates Unity 6.6 Input System rule — source: `ADR-0005`

### Performance Guardrails
- **`ObjectPoolService` & `SpatialHashGrid2D` (`2x2` flat arrays)**: max `1.5 ms/frame`, `320` pre-warmed objects, `0 B/frame` runtime GC — source: `ADR-0001`, `ADR-0002`

---

## Core Layer Rules

*Applies to: RunStateManager, RunLifecycleController, HealthDamageService, XpDraftService, GameEventBus*

### Required Patterns
- **Size shared `Physics2D.OverlapCircle(point, radius, contactFilter, results)` scratch arrays to `Collider2D[128]` and drive frame order strictly through `SimulationCoordinator` (`Steering -> single Physics2D.SyncTransforms() -> Combat/Health -> Wave/XP/Surge`)** — source: `ADR-0001`, `ADR-0006`
- **Route pre-damage `< 30% HP` Surge saves via `OnIncomingHitWhileLowHp`, enforce `ActivatePostDraftGrace(max(invulnTimer, 0.25f))`, lock heals when `Dead`, and return `DamageResult` from `IHealthDamageService`** — source: `ADR-0006`
- **Mount *Pumpkin Orbit* as an unpooled `4`-child player rig (`hit-CD >= 0.20s` scaled by Attack Speed) and track per-weapon End-Run totals solely from `DamageResult.actualDamage`** — source: `ADR-0006`
- **Never allow regular Surge kills to heal past `floor(maxHp * 0.30f)` or rely on arbitrary `MonoBehaviour.Update()` ordering instead of `SimulationCoordinator`** — source: `ADR-0006`
- **Route all `Time.timeScale` changes and `LockMovement(bool)` calls exclusively through `RunStateManager`, and check `if (!runStateManager.IsPlaying) return;` at the top of every gameplay `Update()`/`LateUpdate()`** — source: `ADR-0003`
- **Sequence `RestartRun()` -> `ObjectPoolService.ReleaseAll()` -> clear `fallback_damage_bonus` / weapon loadout / timers -> `Playing` exclusively through `RunLifecycleController`** — source: `ADR-0003`
- **Cancel pending/open multi-level Draft queues immediately inside `XpDraftService` when `GameEventBus.OnPlayerDied` fires; pass event payloads as `readonly struct` (e.g., `EnemyKilledEvent`) and assign `XpDraftService` as sole `SpawnOrMergeGem` caller** — source: `ADR-0003`, `ADR-0002`
- **Keep `RunFeatureFlags` `ScriptableObject` fields `[SerializeField] private` with read-only properties so skipped Domain Reload runs never persist runtime edits** — source: `ADR-0003`

### Forbidden Approaches
- **Never mutate `Time.timeScale` directly from UI modals, Draft controllers, or weapons, and never mutate `ScriptableObject` runtime config assets** — creates modal stacking / `timeScale = 0` leaks — source: `ADR-0003`
- **Never call `Physics2D.SyncTransforms()` inside projectile or weapon loops, or emit `OnEnemyKilled` during pool eviction / stray-enemy despawn** — causes O(N) broadphase rebuilds or false XP/Surge triggers — source: `ADR-0001`, `ADR-0002`

### Performance Guardrails
- **WebGL Total Frame Budget**: max `16.6 ms/frame` (`60 FPS`), `0` per-kill closure/class allocations on `GameEventBus` — source: `ADR-0001`, `ADR-0003`

---

## Feature Layer Rules

*Applies to: Last-Breath Surge (`#5`), Auto-Weapon Combat (`#6`), Wave Director & Enemy Steering (`#7`)*

### Required Patterns
- **Compute enemy soft separation (`<= 6` neighbors) using `SpatialHashGrid2D` (`int[] cellHeads`, `int[] nextIndex`) without Box2D rigidbodies on enemies** — source: `ADR-0001`
- **Check `RunStateManager.IsPlaying` in Surge, Weapon, and WaveDirector ticks so Boss `[!]` telegraphs, `5.0s` Surge timers, and cooldowns freeze cleanly during `Time.timeScale = 0`** — source: `ADR-0003`

### Forbidden Approaches
- **Never use O(N^2) all-pairs enemy loops (`120 x 120`) or runtime NavMesh pathfinding** — wastes WebGL CPU when `2x2` spatial hashing is deterministic — source: `ADR-0001`

---

## Presentation Layer Rules

*Applies to: URP 2D rendering, `0.08s` hit-flash, Pixel Camera, UI Toolkit HUD, Audio (`#9`)*

### Required Patterns
- **Use `spriteRenderer.sharedMaterial = M_SpriteHitFlash` (custom URP 2D HLSL shader with `"LightMode" = "Universal2D"` pass tag and `CBUFFER_START(UnityPerMaterial)`) for the `0.08s` `#FFFFFF` hit-flash, render Boss `1.0s` `[!]` telegraph via pooled dashed ring sprite, disable `m_MainLightShadowsSupported` on `UniversalRP.asset`, and apply Surge `0.04s` screen pulse post-clamp** — source: `ADR-0004`
- **Keep `<= 1` dynamic `Point Light2D` on Player plus `1` low-intensity night `Global Light 2D`, and attach `0` `Light2D` components to enemies, projectiles, and XP gems** — source: `ADR-0004`
- **Use standard orthographic `Camera` (`orthographicSize = 8.4375f` for `480x270 @ 16 PPU`, `Point` filter, no `PixelPerfectCamera`) with `16:9` `Camera.rect` and wrap all UI Toolkit `UIDocument` roots inside a centered `1280x720` `#safe-frame-16x9` container (`PanelScaleMode.ScaleWithScreenSize`, `PanelScreenMatchMode.Expand`)** — source: `ADR-0004`
- **Implement `#9 Audio` behind `IAudioService`, pooling `<= 8` 2D `AudioSource` components (`spatialBlend = 0f`), controlling mute via `AudioListener.volume`, importing short SFX as `DecompressOnLoad` mono, and unlocking WebAudio on the Title `Play` button click** — source: `ADR-0005`

### Forbidden Approaches
- **Never use `MaterialPropertyBlock` or `SpriteRenderer.material` cloning per sprite** — breaks URP 17.6 SRP Batcher across 120 enemies and leaks material memory — source: `ADR-0004`
- **Never add custom `ScriptableRenderPass` using deprecated `Execute(...)` (must use `RecordRenderGraph`), attach `PixelPerfectCamera` (fights smooth follow), or call `AudioSource.PlayClipAtPoint` / native `AudioMixer` DSP effects on WebGL** — source: `ADR-0004`, `ADR-0005`

### Performance Guardrails
- **URP 2D Rendering & Lighting**: max `4.0 ms/frame`, max `<= 1` `Point Light2D` + `1` `Global Light 2D` (`< 16` `Renderer2D` limit), max `<= 8` `AudioSource` voices — source: `ADR-0004`, `ADR-0005`

---

## Global Rules (All Layers)

### Naming Conventions
| Element | Convention | Example | Source |
|---|---|---|---|
| Classes | `PascalCase` | `RunStateManager` | `naming.classes` (`project.yaml`) |
| Variables | `camelCase` | `surgeCooldownTimer` | `naming.variables` (`project.yaml`) |
| Constants | `PascalCase` | `MaxActiveEnemies` | `naming.constants` (`project.yaml`) |
| Signals / Events | `PascalCase` | `OnEnemyKilled` | `naming.signals` (`project.yaml`) |
| Files | `PascalCase` | `ObjectPoolService.cs` | `naming.files` (`project.yaml`) |
| Scenes | `PascalCase` | `GraveyardArena.unity` | `naming.scenes` (`project.yaml`) |

### Performance Budgets
| Target | Value | Source |
|---|---|---|
| Framerate | `60 FPS` | `performance.target_fps` (`project.yaml`) |
| Frame budget | `16.6 ms` | `performance.frame_budget_ms` (`project.yaml`) |
| Pre-warmed Pool Ceiling | `320` instances (`0` runtime alloc) | `ADR-0002` |
| Texture / Draw-Call Guard | `2` `SpriteAtlas` (`<= 512x512`, `Point`, SRP Batcher) | `art-bible.md` §8, `ADR-0004` |

### Approved Libraries / Addons
- Unity Input System (`com.unity.inputsystem`) — input handling (`technical-preferences.md`, `ADR-0005`)
- UI Toolkit (`com.unity.ui` `2.0.0`, `UIDocument`) — screen-space menus & HUD (`technical-preferences.md`, `ADR-0004`)
- URP 2D (`com.unity.render-pipelines.universal` `17.6.0`) + Unity Test Framework (`1.8.0`) — rendering & NUnit tests (`project.yaml`, `VERSION.md`)

### Forbidden APIs (Unity `6000.6.0f1` — Scoped to 2D URP WebGL)
- `Object.GetInstanceID()` / raw `int` ID -> use `Object.GetEntityId()` / `EntityId` (`deprecated-apis.md`, `ADR-0002`)
- `Object.FindObjectOfType<T>()` / `FindObjectsOfType<T>()` -> use `FindFirstObjectByType<T>()` / `FindObjectsByType<T>(FindObjectsSortMode.None)` (`deprecated-apis.md`)
- `Rigidbody2D.velocity` -> use `Rigidbody2D.linearVelocity` (`deprecated-apis.md`, `ADR-0001`)
- `ScriptableRenderPass.Execute(...)` / `RenderTargetHandle` -> use `RecordRenderGraph(RenderGraph, ContextContainer)` / `RTHandle` (`deprecated-apis.md`, `ADR-0004`)
- `UnityEngine.Input.GetKey*` -> use `com.unity.inputsystem` (`deprecated-apis.md`, `ADR-0005`)
- `Resources.Load<T>()` / `GameObject.SendMessage(...)` / `OnGUI` / Legacy `Animation` -> use serialized configs, typed C# methods/events, UI Toolkit, `Animator` (`deprecated-apis.md`, `technical-preferences.md`)
- `PlayerSettings.WebGL.debugSymbols` -> use `PlayerSettings.WebGL.debugSymbolMode` (`ADR-0005`)
- *(Note: 3D Physics, Cinemachine, Addressables dynamic streaming, DOTS ECS `ISystem`, and Netcode RPC rows in `deprecated-apis.md` do not apply to this 2D non-DOTS offline WebGL scope.)*

### Cross-Cutting Constraints
- **Doc comments (`/// <summary>`)** required on all public C# APIs (`AGENTS.md`, `technical-preferences.md`).
- **Data-driven tuning**: Gameplay numbers live in `ScriptableObject` assets or validated JSON (`Assets/**/Data/*.json`), never magic numbers (`AGENTS.md`, `ADR-0003`).
- **Keep `Editor/` under its own `.asmdef`** (`LastSpark.Editor.asmdef`) so `UnityEditor` references never break WebGL builds (`test-setup`).

Verdict: COMPLETE — control manifest written
