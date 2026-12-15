# ADR-0003: Core Orchestration (RunStateManager, RunLifecycleController), Event Bus & Feature Flags

## Status
Accepted

## Date
2026-12-03

## Last Verified
2026-12-03

## Decision Makers
User, Technical Director (`TD-PHASE-GATE`), Unity Specialist (`6000.6.0f1` verified)

## Summary
To eliminate competing `Time.timeScale = 0` writers, `Draft_Modal` vs `Dead` collisions, and scattered `ResetRun()` / `ReleaseAll()` ownership across systems, `RunStateManager` owns simulation pause/lock transitions and `RunLifecycleController` sequences run resets. Decoupled systems communicate over a zero-GC `GameEventBus` (`readonly struct` payloads reset on `SubsystemRegistration`) and gate MVP vs Vertical Slice vs Alpha behavior via immutable `RunFeatureFlags` `ScriptableObject` settings.

## Engine Compatibility

| Field | Value |
|-------|-------|
| **Engine** | Unity `6000.6.0f1` |
| **Domain** | Core |
| **Layer** | Core |
| **Knowledge Risk** | HIGH (Domain Reload skipped resets; `Update()` still executes when `Time.timeScale == 0`) |
| **References Consulted** | `docs/engine-reference/unity/VERSION.md`, `docs/engine-reference/unity/breaking-changes.md`, `docs/engine-reference/unity/deprecated-apis.md` |
| **Post-Cutoff APIs Used** | `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`, `Object.FindFirstObjectByType<T>()` (if test lookup needed) |
| **Verification Required** | PlayMode Automated: `Draft` -> `Dead` queue abort + `timeScale` restore; `Pause` vs `Draft` non-stacking + `LockMovement(false)` unpause; `ResetRun()` full state cleanup |

## ADR Dependencies

| Field | Value |
|-------|-------|
| **Depends On** | ADR-0001, ADR-0002 |
| **Enables** | ADR-0004, ADR-0005 |
| **Blocks** | All Core, Feature, and UI Presentation implementations |
| **Ordering Note** | Defines central run control and inter-system event contracts |

## Context

### Problem Statement
Cross-GDD review (`BLK-03`, `BLK-08`, `BLK-09`, `W10`) surfaced four structural hazards: (1) both `XpDraftService` and `CombatHUD` mutated `Time.timeScale = 0` independently; (2) `Dead` during an open or queued multi-level `Draft_Modal` had no abort owner; (3) `ResetRun()` vs `ReleaseAll()` had multiple claimants; and (4) MVP Week-1 survival victory (`08:00`) vs Week-2 Boss/Ghoul vs Alpha `#10` Meta-Progression require clean toggling without dead code branches.

### Constraints
- Unity `6000.6.0f1` continues invoking `MonoBehaviour.Update()` and `LateUpdate()` even when `Time.timeScale == 0f`.
- `ScriptableObject` mutations in Play Mode persist in Editor when Domain Reload is disabled.
- Zero per-frame heap allocations on event dispatches (`OnEnemyKilled`, `OnHpChanged`, `OnXpChanged`).

### Requirements
- Single authority for `Time.timeScale` (`0f` / `1f`), `LockMovement(bool)`, and modal precedence (`EndRun > Draft > Pause > Playing`).
- Ordered teardown/reset sequence for `Restart` and `Play Again`.
- Shared strongly-typed `EnemyKilledEvent(EnemyType Type, Vector2 Position, int XpValue)` payload.

## Decision

We introduce two Core orchestrators — `RunStateManager` and `RunLifecycleController` — wired via serialized references and a zero-GC static `GameEventBus` whose delegates clear on `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` and `OnDestroy()`. `RunFeatureFlags` exposes read-only `[SerializeField] private` properties for `isBossModeEnabled`, `pumpkinGhoulEnabled`, and `metaProgressionEnabled`.

### Architecture Diagram
```
                     [GameEventBus (readonly struct events)]
         ┌──────────────────────┼──────────────────────┐
         ▼                      ▼                      ▼
[HealthDamageService]    [RunStateManager]    [RunLifecycleController]
  emits OnEnemyKilled      • owns timeScale     • ResetRun() sequence:
  emits OnPlayerDied ───►  • LockMovement(bool)    1. ObjectPoolService.ReleaseAll()
                           • Aborts DraftQueue     2. Reset Health/Surge/Weapons/Wave/XP
                           • Prevents Pause/Draft  3. RunStateManager -> Playing (scale=1)
                             overlap
```

### Key Interfaces
- `RunStateManager`: enum `RunPhase { Title, Playing, Drafting, Paused, Victory, Defeat }`; `RequestDraftPause()`, `NotifyDraftFinished()`, `TogglePause()`, `TriggerVictory()`, `TriggerDefeat()`; read-only `IsPlaying` (`Phase == Playing && Time.timeScale > 0f`).
- `RunLifecycleController`: `StartNewRun()`, `RestartRun()` (sequences `ReleaseAll()` first, clears `fallback_damage_bonus = 0`, resets *Lantern Bolt* Lv1, Surge counters, timer `00:00`, Player position `(0,0)`, then enters `Playing`).
- `GameEventBus`: `public readonly struct EnemyKilledEvent { public readonly EnemyType Type; public readonly Vector2 Position; public readonly int XpValue; }` + `event Action<EnemyKilledEvent> OnEnemyKilled` (sole XP gem listener = `XpDraftService`).
- `RunFeatureFlags` (`ScriptableObject`): `bool IsBossModeEnabled`, `bool PumpkinGhoulEnabled`, `bool MetaProgressionEnabled` (read-only properties; never mutated at runtime).

### Implementation Guidelines
- **Must** check `if (!runStateManager.IsPlaying) return;` at the top of every gameplay `Update()`/`LateUpdate()` method (`Time.timeScale = 0` only stops `FixedUpdate`, not `Update`).
- **Must** route every `Time.timeScale` change and `PlayerMovement.LockMovement(bool)` call exclusively through `RunStateManager`.
- **Must** cancel any pending multi-level draft queue cleanly inside `XpDraftService` when `GameEventBus.OnPlayerDied` fires, transitioning straight to `Defeat`.
- **Must** pass event payloads by `readonly struct` (never allocating `class` event args or closures per enemy kill/hit) and reset static event delegates via `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`.
- **Must never** mutate `ScriptableObject` runtime fields (keep config fields `private` with read-only properties) or use legacy `FindObjectOfType<T>()`.

## Alternatives Considered

### Alternative 1: Decentralized Scene-Wide Singletons Calling `Time.timeScale` Directly
- **Description**: Let `XpDraftService`, `PauseMenu`, and `EndRunController` each toggle `Time.timeScale` and `LockMovement`.
- **Pros**: Fewer coordinator classes initially.
- **Cons**: Race conditions when dying during Draft, Pause stacking over Draft, and stuck `LockMovement(true)` after `Restart`.
- **Rejection Reason**: Directly fails `BLK-09` and `W10` edge cases.

### Alternative 2: `ScriptableObject` Event Channels per Event
- **Description**: Create separate `.asset` files for every gameplay event (`OnEnemyKilled.asset`, `OnHpChanged.asset`, etc.).
- **Pros**: Inspector wireable.
- **Cons**: Slows 2-week solo setup with 15+ boilerplate asset files and risks lingering listeners across skipped Domain Reload runs if forgotten.
- **Rejection Reason**: Higher ceremony overhead than a clean typed `GameEventBus` for a 2-week solo project.

## Consequences

### Positive
- Deterministic pause, movement lock, death-vs-draft preemption, and zero-leak 1-click Play Again resets.
- Clean feature gating lets MVP Week-1 play end-to-end (`isBossModeEnabled = false`) while Week-2 Vertical Slice flips Boss & Audio on cleanly via config.

### Negative
- Gameplay systems take a thin dependency on `RunStateManager.IsPlaying` instead of relying purely on `Time.deltaTime == 0`.

## Risks
- *Risk:* Developer forgets `IsPlaying` guard in a new `Update()` script, causing movement/shooting during Pause/Draft.
  *Mitigation:* Document the `RunStateManager.IsPlaying` guard as a mandatory rule in `/create-control-manifest` and verify in PlayMode Draft pause tests.

## GDD Requirements Addressed

| GDD System | Requirement | How This ADR Addresses It |
|---|---|---|
| `xp-soul-gems-and-level-up-drafting.md` | Single `OnEnemyKilled` XP owner, `Dead` aborts Draft queue, Alpha `+15 Essence` flag | `EnemyKilledEvent`, `RunStateManager`, `RunFeatureFlags.MetaProgressionEnabled` |
| `combat-hud-drafting-and-end-run-ui.md` | Non-stacking `Pause`/`Draft`/`EndRun`, `Play Again` `ResetRun()` | `RunStateManager` state precedence + `RunLifecycleController` |
| `enemy-ai-and-wave-director.md` | MVP Week-1 `08:00` survival Victory vs Week-2 Boss Victory | `RunFeatureFlags.IsBossModeEnabled` |
| `auto-weapon-and-synergy-combat.md` | Reset Fallback `+8% DMG` + loadout on `Play Again` | `RunLifecycleController.RestartRun()` |

## Performance Implications
- **CPU**: `readonly struct` stack copies + C# multicast delegate invoke (`0` heap alloc).
- **Memory**: Static delegate references only (cleared at `SubsystemRegistration` & `OnDestroy`).
- **Load Time**: Zero impact.

## Migration Plan
1. Create `RunFeatureFlags`, `GameEventBus`, `RunStateManager`, and `RunLifecycleController` in `Core/Orchestration`.
2. Add MVP `RunFeatureFlags` asset (`isBossModeEnabled = false` for Week 1) under `Assets/`.

## Validation Criteria
- PlayMode test triggers `OnPlayerDied` while 2 queued level-up drafts remain -> verifies `Draft_Modal` closes, `EndRun_Screen` opens, `Time.timeScale` resets cleanly on Play Again, and `0` drafts leak into the next run.

## Related
- Depends on [ADR-0001](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0001-physics2d-isolation-and-spatial-grid.md), [ADR-0002](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0002-object-pooling-and-domain-reload.md)
- Enables [ADR-0004](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0004-urp-2d-srp-batcher-and-safe-frame.md), [ADR-0005](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0005-webgl-build-input-and-audio.md)
