# Last Spark — Master Architecture

## Document Status
- **Version:** `1.0`
- **Last Updated:** `2026-12-03`
- **Engine:** Unity `6000.6.0f1` (`URP 2D 17.6.0`, `Box2D Physics2D`, `Unity Input System`, `UI Toolkit 2.0.0`, target `WebGL` 60 FPS / `16.6 ms`)
- **Workflow Tier:** `standard` (`review_mode: lean`, `docs.density: balanced`, `automation: guided`)
- **GDDs Covered:** `object-pooling-and-runtime-lifecycle.md`, `input-and-player-movement.md`, `health-shield-and-damage-pipeline.md`, `xp-soul-gems-and-level-up-drafting.md`, `last-breath-surge-system.md`, `auto-weapon-and-synergy-combat.md`, `enemy-ai-and-wave-director.md`, `combat-hud-drafting-and-end-run-ui.md`
- **ADRs Referenced:** `adr-0001-physics2d-isolation-and-spatial-grid.md`, `adr-0002-object-pooling-and-domain-reload.md`, `adr-0003-core-orchestration-and-event-bus.md`, `adr-0004-urp-2d-srp-batcher-and-safe-frame.md`, `adr-0005-webgl-build-input-and-audio.md`, `adr-0006-core-gameplay-contracts-and-tick-order.md` *(Status: All Accepted)*
- **TD-ARCHITECTURE:** `skipped — Lean mode`
- **LP-FEASIBILITY:** `skipped — Lean mode`

---

## Engine Knowledge Gap Summary (`Unity 6000.6.0f1`)

- **HIGH RISK Domains (Verified against `docs/engine-reference/unity/VERSION.md` & `breaking-changes.md`):**
  1. **Core / Enter Play Mode (`SubsystemRegistration` & `EntityId`):** Unity 6.6 skips Domain Reload by default (`EditorSettings.asset`). All static event buses, pool registries, and orchestrators (`RunStateManager`, `RunLifecycleController`) MUST reset static state via `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`. `Object.GetEntityId()` / `EntityId` replaces integer `GetInstanceID()` (no implicit `int` cast).
  2. **Physics 2D (`Rigidbody2D.linearVelocity` & `Physics2DSettings`):** `Rigidbody2D.velocity` is deprecated/breaking in Unity 6.6; use `Rigidbody2D.linearVelocity`. Project baseline currently defaults to `-9.81` Y gravity, full `LayerCollisionMatrix`, and `0.3333s` max timestep — must be overridden for 120-entity top-down 2D WebGL performance.
  3. **URP 2D `17.6.0` (RenderGraph & SRP Batcher):** Any custom render pass MUST override `RecordRenderGraph(RenderGraph, ContextContainer)`. Per-renderer `MaterialPropertyBlock` or material cloning breaks SRP Batcher across 120 enemies (`0.08s` hit-flash must preserve batching); scene lights must stay within `Renderer2D`'s `16`-light cap (`<= 1` runtime `Light2D`).
- **MEDIUM RISK Domains:** `com.unity.inputsystem` (`InputAction`, zero legacy `UnityEngine.Input`), UI Toolkit (`com.unity.ui` `2.0.0`, `UIDocument`, `16:9` safe-frame sync), `Object.FindFirstObjectByType<T>()` (never `FindObjectOfType<T>()`).
- **LOW RISK Domains:** C# 9+ gameplay modules, `ScriptableObject` / validated JSON tuning data, standard `AudioSource` / `AudioMixer` playback.

---

## Technical Requirements Baseline

Extracted from `8/8` MVP System GDDs + `2` post-MVP extensions (`docs/architecture/tr-registry.yaml` currently `0` entries — all IDs below are `(provisional)` until `/architecture-review`):

| Req ID | GDD / Source | Technical Requirement | Domain |
|---|---|---|---|
| `TR-pooling-001 (provisional)` | `object-pooling-and-runtime-lifecycle.md` | Pre-warm `320` instances (`120` enemies w/ `5` reserved, `80` projectiles FIFO, `80` XP gems merge-at-cap, `40` VFX FIFO); `0` runtime `Instantiate`/`Destroy` | Core / Performance |
| `TR-pooling-002 (provisional)` | `object-pooling-and-runtime-lifecycle.md` | `IPoolable` reset (`linearVelocity = 0`, state flags), `generationId` double-release guard, `EntityId` keys, `SubsystemRegistration` reset, `ReleaseAll()` teardown | Core |
| `TR-pooling-003 (provisional)` | `object-pooling-and-runtime-lifecycle.md` | Boss/Elite priority eviction (evict regular enemies before Elites, never emit `OnEnemyKilled`) + gem XP overflow/spill (`merged_gem_xp <= 9999`) | Core |
| `TR-movement-001 (provisional)` | `input-and-player-movement.md` | Unity Input System `Gameplay/Move` 8-dir normalized (`deadzone = 0.15`), `UI/Pause` (`Esc`/`P`), draft hotkeys `1/2/3`, zero legacy `Input` | Input |
| `TR-movement-002 (provisional)` | `input-and-player-movement.md` | `effective_move_speed` (`5.5` base, `[2.5, 11.0]`), `48x32` closed arena wall-slide, `dt <= 0.05s` clamp | Physics |
| `TR-movement-003 (provisional)` | `input-and-player-movement.md` | Sub-pixel `16:9` camera follow (`480x270`, `16 PPU`, `Point`, clamped `[-9, +9] x [-7.5625, +7.5625]`), `LockMovement(bool)` clearing buffered input | Rendering / Core |
| `TR-health-001 (provisional)` | `health-shield-and-damage-pipeline.md` | Damage pipeline: `Surge Ready` pre-damage save (`< 30%`), `25%` normal / `40%` Boss `[!]` cap, `0.45s` i-frames, `max(invuln, 0.25s)` post-draft grace | Core |
| `TR-health-002 (provisional)` | `health-shield-and-damage-pipeline.md` | Non-allocating `Physics2D.OverlapCircle(..., contactFilter, results)` queries (`0` GC), `ApplyDamage` + `DamageResult(actualDamage, killed)`, single `OnEnemyKilled` | Physics |
| `TR-health-003 (provisional)` | `health-shield-and-damage-pipeline.md` | Player HP/heal clamping (`[80, 370]`, `Dead` locks heal), pooled `0.08s` white hit-flash + damage text without breaking SRP Batcher | Rendering / Core |
| `TR-xp-draft-001 (provisional)` | `xp-soul-gems-and-level-up-drafting.md` | Sole `OnEnemyKilled` listener calling `SpawnOrMergeGem`; magnet (`2.5–6.5u`), pull accel (`8.0 -> 22.0 u/s`), `0` `Light2D` on gems | Core / Physics |
| `TR-xp-draft-002 (provisional)` | `xp-soul-gems-and-level-up-drafting.md` | `xp_to_next_level`, `4+4` max Lv3 slot filtering, 3-card non-duplicate roll, `2` active MVP Fallback cards (`+15 Essence` Alpha-gated) | Core |
| `TR-xp-draft-003 (provisional)` | `xp-soul-gems-and-level-up-drafting.md` | Sequential multi-level draft queue via `RunStateManager` (`timeScale = 0`, `LockMovement`, `0.2s` unscaled guard, abort queue on `OnPlayerDied`) | Core |
| `TR-surge-001 (provisional)` | `last-breath-surge-system.md` | Auto-trigger `< 30%` + pre-mitigation `OnIncomingHitWhileLowHp` save, `1.5s` invuln shield + `5.0s` overload (`+50% DMG / +50% AS / +15% Speed`) | Core |
| `TR-surge-002 (provisional)` | `last-breath-surge-system.md` | Comeback heals (`25% MaxHP` Elite/Boss 1x/Surge; `+1 HP` regular capped `+10` & `<= 30% MaxHP`) + `25.0s` cooldown (`12.0s` floor) | Core |
| `TR-surge-003 (provisional)` | `last-breath-surge-system.md` | Single player `Light2D` color shift (`#FFB347 -> #E63946`), rotating sawtooth colorblind ring (`1.5s`), `0.04s` micro screen pulse | Rendering |
| `TR-combat-001 (provisional)` | `auto-weapon-and-synergy-combat.md` | Smart auto-target (`10u`, `<= 5u` Elite/Boss lowest HP%), 4 data-driven weapons (`2` MVP + `2` VS) + 4 passives | Core |
| `TR-combat-002 (provisional)` | `auto-weapon-and-synergy-combat.md` | `effective_fire_interval >= 0.18s`, `weapon_base_damage`, *Pumpkin Orbit* AS scaling (`hit-CD >= 0.20s`), `Lv3 Awakening` vs `Surge Resonance`, `ApplyFallbackDamageBonus`, per-weapon damage ledger | Core |
| `TR-wave-ai-001 (provisional)` | `enemy-ai-and-wave-director.md` | `480s` 4-phase spawn (`1.6s -> 0.28s`, `batch 1 -> 3`, `0:02` 4-enemy opener, Elites `1:30/3:00/5:00`), `scaled_enemy_hp` (Boss `6784 HP`), `isBossModeEnabled` toggle (`8:00` survival vs Boss kill Victory) | Core |
| `TR-wave-ai-002 (provisional)` | `enemy-ai-and-wave-director.md` | Corner-safe `valid_spawn_pos` (`>= 12u`), stray despawn `> 24u` / Elite reposition `> 26u`, `2x2` spatial-grid kinematic steering, Boss `1.0s` `[!]` telegraph | Physics / Core |
| `TR-ui-001 (provisional)` | `combat-hud-drafting-and-end-run-ui.md` | Event-driven UI Toolkit `2.0.0`, `1280x720` `PanelSettings` centered `16:9` safe frame, `> 88%` clear center, `30%` HP notch, zero-div guards | UI |
| `TR-ui-002 (provisional)` | `combat-hud-drafting-and-end-run-ui.md` | Title, Pause (`Esc`/`P`), Draft (`1/2/3` + click, `0.2s` lock, `2–3` cards), End-Run (`totalClutchesCount`, 4-weapon breakdown, 1-click Play Again) | UI |
| `TR-audio-001 (provisional)`, `TR-meta-001 (provisional)` | `#9 Audio` (VS), `#10 Meta` (Alpha) | `IAudioService` interface (`SetAudioMuted`, WebGL voice cap, browser AudioContext unlock) + `metaProgressionEnabled` feature-flag isolation | Audio / Persistence |

---

## System Layer Map

```
┌──────────────────────────────────────────────────────────────────────┐
│ 5. PERSISTENCE ADAPTER (Alpha #10 — Gated by RunFeatureFlags)       │
│    • MetaProgressionSaveAdapter (#10 LocalStorage JSON — Cut Buffer) │
├──────────────────────────────────────────────────────────────────────┤
│ 4. PRESENTATION LAYER                                                │
│    • CombatHUDView & Modal Screens (#8 UI Toolkit, 16:9 safe frame)  │
│    • AudioFeedbackService (#9 Vertical Slice — IAudioService adapter)│
├──────────────────────────────────────────────────────────────────────┤
│ 3. FEATURE LAYER                                                     │
│    • LastBreathSurgeController (#5)                                  │
│    • AutoWeaponManager (#6)                                          │
│    • WaveDirector & EnemySteering2D (#7 — 2x2 Spatial Grid)          │
├──────────────────────────────────────────────────────────────────────┤
│ 2. CORE LAYER                                                        │
│    • SimulationCoordinator (Single frame order -> SyncTransforms())  │
│    • RunStateManager (Single authority: timeScale, LockMovement,     │
│      Pause/Draft/EndRun transitions, Dead draft-queue abort)         │
│    • RunLifecycleController (Single authority: ResetRun/ReleaseAll)  │
│    • HealthDamageService (#3)      • XpDraftService (#4)             │
├──────────────────────────────────────────────────────────────────────┤
│ 1. FOUNDATION LAYER                                                  │
│    • ObjectPoolService (#1 — 320 pre-warmed, IPoolable, EntityId)    │
│    • PlayerMovement & PixelCamera (#2 — Input System, Box2D arena)   │
│    • GameEventBus (Static state reset via SubsystemRegistration)     │
│    • GameConfig & RunFeatureFlags (ScriptableObject / WebGLBuilder)  │
├──────────────────────────────────────────────────────────────────────┤
│ 0. PLATFORM LAYER (Unity 6000.6.0f1 APIs — No GDD systems)           │
│    • URP 2D 17.6 | Box2D Physics2D | InputSystem | UI Toolkit 2.0    │
└──────────────────────────────────────────────────────────────────────┘
```

### Data Flow & API Boundaries (`ADR-0003`, `ADR-0006`)

- **Deterministic Frame Tick Pipeline (`SimulationCoordinator`):** `EnemySteering2D.Tick(dt)` (`SpatialHashGrid2D`) → **single** `Physics2D.SyncTransforms()` → `AutoWeaponManager.Tick(dt)` & `HealthDamageService.ProcessContacts()` (`OverlapCircle[128]`) → `WaveDirector.Tick(dt)` / `XpDraftService.TickGems(dt)` / `LastBreathSurgeController.Tick(dt)` (all gated on `RunStateManager.IsPlaying`).
- **Core Combat & Comeback Boundary (`Health ↔ Surge ↔ Drafting ↔ AutoWeapon`):**
  - `HealthDamageService` (`IHealthDamageService`) emits `OnIncomingHitWhileLowHp` pre-mitigation when `SurgeState == Ready && HP < 30%`, delegates `ActivateSurgeShield(1.5f)` & `ApplyHeal` (`<= 30%` cap on regular kills), exposes `ActivatePostDraftGrace(max(invuln, 0.25f))`, locks heals on `Dead`, and emits unified `OnEnemyKilled(EnemyKilledEvent)` (sole XP drop listener = `XpDraftService`).
  - `AutoWeaponManager` (`IAutoWeaponService`) queries `DamageResult` from `Health` for its per-weapon damage ledger (`GetWeaponDamageBreakdown()`), supplies eligible `4+4` Lv1–3 upgrades to `XpDraftService`, applies `ApplyUpgradeChoice` / `ApplyFallbackDamageBonus(+0.08f)`, and scales unpooled *Pumpkin Orbit* hit-CD (`>= 0.20s`).
  - Presentation (`#8` UI Toolkit, `#9` `IAudioService`) subscribes strictly read-only to `GameEventBus` and routes pause/draft/restart actions through `RunStateManager` & `RunLifecycleController`.

### Layer Rationale & Engine Awareness Check (`docs.density: balanced`)

- **Foundation Layer (`#1`, `#2`, Event Bus, Feature Flags):** Owns engine-facing primitives (`Unity Input System`, `Box2D` bounds, `320`-instance `ObjectPoolService`) and zero-allocation infrastructure. Placed at the bottom so Core and Feature systems depend strictly downward on stable abstractions. Touchpoints in **HIGH RISK** Unity 6.6 domains (`SubsystemRegistration`, `EntityId`, `Rigidbody2D.linearVelocity`) are isolated inside this layer.
- **Core Layer (`#3`, `#4`, `RunStateManager`, `RunLifecycleController`):** Centralizing `Time.timeScale`, `LockMovement`, and `OnPlayerDied` draft-queue cancellation inside `RunStateManager` and `ResetRun() -> ReleaseAll()` inside `RunLifecycleController` prevents competing pause/reset owners (`BLK-09`, `W10`) across UI, Drafting, and Combat while keeping `#3 Health` and `#4 XP Soul Gems` decoupled via typed events (`OnEnemyKilled`, `ApplyHeal`, `ActivatePostDraftGrace`).
- **Feature Layer (`#5`, `#6`, `#7`):** Pure gameplay rules (`Last-Breath Surge`, `4+4` weapon/passive synergies, `2x2` spatial-grid wave steering) communicating exclusively through Core/Foundation contracts and stat modifiers, leaving no runtime circular waits.
- **Presentation Layer (`#8`, `#9`):** UI Toolkit (`UIDocument`) binds read-only to events inside a `16:9` safe-frame root (`> 88%` open arena center), and `#9 Audio` sits behind `IAudioService` so Vertical Slice sound cues plug in without refactoring Core/Feature code. Alpha `#10 Meta-Progression` sits behind `RunFeatureFlags.metaProgressionEnabled` as an isolated Persistence adapter outside MVP.

---

## Required ADRs

**Must have before coding starts (Foundation & Core):**
1. **`ADR-001` — Physics2D Isolation, 2x2 Spatial Grid Steering & WebGL Timestep (`Physics`)**
   Covers zeroed `Physics2D` gravity `(0, 0)`, isolated `LayerCollisionMatrix`, non-allocating `Physics2D.OverlapCircle`, pure `2x2` spatial-grid steering vs kinematic colliders for 120 enemies, visual-only interior arena props, and `Maximum Allowed Timestep <= 0.05–0.10s`.
2. **`ADR-002` — Pre-Warm Object Pooling (`320` Slots), `PooledEnemy` Config Topology & Domain Reload Reset (`Core`)**
   Covers unified `PooledEnemy` prefab driven by `EnemyConfig` `ScriptableObject`, `EntityId` indexing, `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` resets, priority regular-before-Elite eviction, and `merged_gem_xp` overflow policy.
3. **`ADR-003` — Core Orchestration (`RunStateManager`, `RunLifecycleController`), Event Bus & Feature Flags (`Core`)**
   Covers single ownership of `Time.timeScale` / `LockMovement`, `OnPlayerDied` draft-queue abort, deterministic `ResetRun() -> ReleaseAll()` sequencing, unified `OnEnemyKilled` payload, and `RunFeatureFlags` (`isBossModeEnabled`, `pumpkinGhoulEnabled`, `metaProgressionEnabled`).
4. **`ADR-004` — URP 2D SRP-Batcher Hit-Flash, Light2D Budget (`<= 1`) & Pixel Camera / 16:9 UI Toolkit Safe Frame (`Rendering` / `UI`)**
   Covers SRP-Batcher-safe hit-flash (`0.08s` white flash via vertex color / shared flash material swap, banning `MaterialPropertyBlock`), `<= 1` active `Light2D` budget (`0` lights on enemies/projectiles/gems), `480x270` (`16 PPU`, `Point`) sub-pixel camera follow, and centered `16:9` `PanelSettings` HUD root.

**Should have before WebGL Build / Vertical Slice:**
5. **`ADR-005` — WebGL Build Pipeline, InputSystem Actions & WebGL-Safe Audio Interface (`Input` / `Audio` / `Build`)**
   Covers `Assets/Scripts/Editor/WebGLBuilder.Build`, WebGL compression (`Brotli` + decompression fallback), `InputSystem_Actions.inputactions` (`Gameplay/Move`, `UI/Pause`, `Draft 1/2/3`), and `IAudioService` voice-cap + browser AudioContext unlock strategy.
6. **`ADR-006` — Core & Feature Gameplay Contracts, Frame Tick Order & Upgrade Schemas (`Core`)**
   Covers `SimulationCoordinator` tick order (`Steering -> SyncTransforms -> Combat/Damage`), `IHealthDamageService` (`OnIncomingHitWhileLowHp` pre-damage save, `0.25s` post-draft grace, `DamageResult`), `IAutoWeaponService` (unpooled *Pumpkin Orbit* AS scaling, `ApplyFallbackDamageBonus`, `GetWeaponDamageBreakdown`), and `WeaponConfig` / `PassiveConfig` / `SurgeConfig` + `VerticalSliceWeaponsEnabled` flags.

---

## Architecture Principles

1. **Zero Runtime Allocation in Combat Loops (`60 FPS` WebGL Guard):** Every enemy, projectile, XP gem, and VFX comes from pre-warmed pools (`320` fixed ceiling) using NonAlloc `Physics2D` and static arrays — no `Instantiate`, `Destroy`, LINQ, or per-frame heap allocations during active waves.
2. **Single Authority Over Simulation Time & Run Lifecycle:** Only `RunStateManager` mutates `Time.timeScale` and `LockMovement`, and only `RunLifecycleController` sequences `ResetRun()` and `ReleaseAll()`, eliminating modal stacking and Play Again leaks.
3. **Engine-Verified Unity 6.6 Compliance:** All engine integrations enforce Unity `6000.6.0f1` patterns (`EntityId`, `Rigidbody2D.linearVelocity`, `SubsystemRegistration` static resets, SRP-Batcher-preserving materials, Input System, UI Toolkit 2.0).
4. **Data-Driven Tuning & Tiered Feature Flags:** Enemy stats, wave curves, weapon scaling, and MVP vs Vertical Slice vs Alpha toggles (`isBossModeEnabled`, `metaProgressionEnabled`) live in typed `ScriptableObject` / validated JSON configs under `Assets/`.

---

## Open Questions

- Exact WebGL `AudioContext` unlock gesture handling (`Play` button click hook vs first key press) and SFX voice-cap ceiling (`6` vs `8` simultaneous channels) — resolve during `ADR-005` and Vertical Slice `#9 Audio` design.
- Final choice between Sprite Shader Graph vertex-color flash vs shared `FlashMaterial` swap for `0.08s` enemy hit-flash — lock inside `ADR-004`.
