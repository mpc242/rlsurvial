# ADR-0002: Pre-Warm Object Pooling (320 Slots), PooledEnemy Config & Domain Reload Reset

## Status
Accepted

## Date
2026-12-03

## Last Verified
2026-12-03

## Decision Makers
User, Technical Director (`TD-PHASE-GATE`), Unity Specialist (`6000.6.0f1` verified)

## Summary
To prevent frame-time GC spikes on WebGL, `ObjectPoolService` pre-warms exactly `320` instances at arena load (`120` data-driven `PooledEnemy` units, `80` FIFO projectiles, `80` merge-capable XP gems, `40` FIFO VFX) using `IPoolable`, `generationId` double-release guards, and `EntityId` keys. Static pool registries and caches reset via `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` to stay safe under Unity 6.6's skipped Domain Reload setting.

## Engine Compatibility

| Field | Value |
|-------|-------|
| **Engine** | Unity `6000.6.0f1` |
| **Domain** | Core |
| **Layer** | Foundation |
| **Knowledge Risk** | HIGH (`EntityId` replaces `GetInstanceID()`, Domain Reload skipped by default in `EditorSettings.asset`) |
| **References Consulted** | `docs/engine-reference/unity/VERSION.md`, `docs/engine-reference/unity/breaking-changes.md`, `docs/engine-reference/unity/deprecated-apis.md` |
| **Post-Cutoff APIs Used** | `Object.GetEntityId()`, `EntityId`, `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` |
| **Verification Required** | EditMode Automated: `320` pre-warm count, `generationId` double-release no-op, Boss regular-before-Elite eviction at `120/120`, `merged_gem_xp` `9999` spill; PlayMode: fast Play Mode enter/exit leak check |

## ADR Dependencies

| Field | Value |
|-------|-------|
| **Depends On** | ADR-0001 |
| **Enables** | ADR-0003, ADR-0004 |
| **Blocks** | Health/Damage, XP/Drafting, Auto-Weapon, Enemy AI/Wave Director implementation |
| **Ordering Note** | Core memory lifecycle foundation; must be Accepted alongside ADR-0001 before gameplay modules |

## Context

### Problem Statement
Spawning and destroying dozens of enemies, projectiles, XP gems, and damage popups per second in WebGL triggers garbage collection stalls (`> 16.6 ms`). Additionally, using fixed separate per-enemy-type pools (e.g., 50 Bats / 50 Skeletons / 15 Pumpkin Ghouls) causes artificial pool starvation when phase mixes shift across the 8-minute run, and `EditorSettings.asset` skips Domain Reload on Play (`m_EnterPlayModeOptions: 1`), leaking static state across editor sessions.

### Constraints
- Exact pre-warm ceiling: `120` enemies (`5` reserved for Elite/Boss -> `115` regular cap) + `80` projectiles + `80` XP gems + `40` VFX = `320` instances.
- Zero runtime `Instantiate`/`Destroy` during active gameplay.
- Full clean reset between `Victory`/`Defeat` and `Play Again` (`ReleaseAll()`).

### Requirements
- Parameterized enemy instances supporting *Bat*, *Skeleton*, *Pumpkin Ghoul*, *Elite Pumpkin Lord*, and Boss *Lord of Shadows* from one shared pool.
- Double-release protection (`generationId`) and non-blocking `EntityId` lookup.
- Complete visual, collider, material, and velocity cleanup on reuse (`OnAcquire`/`OnRelease`).

## Decision

We implement a single unified `PooledEnemy` prefab parameterized by `EnemyConfig` `ScriptableObject` assets inside a fixed-capacity `ObjectPoolService` pre-warmed in `Awake()` (`320` total objects). Every pooled item implements `IPoolable` (`OnAcquire()`, `OnRelease()`, `generationId`), keys internal lookup tables by `EntityId` (`Object.GetEntityId()`), and resets static pool/registry helpers under `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`.

### Architecture Diagram
```
ObjectPoolService.Awake() ──► Prewarm 320 (0 runtime Instantiate)
  ├── EnemyPool [120] (Unified PooledEnemy + EnemyConfig SO)
  │     ├── Regular slots [0..114] -> null on cap (no retry spin)
  │     └── Priority slots [5 reserved] -> Boss/Elite evicts farthest REGULAR first (no OnEnemyKilled)
  ├── ProjectilePool [80] ──► FIFO oldest recycle
  ├── GemPool [80] ─────────► SpawnOrMergeGem (nearest active <= 9999 XP, spill next, else direct XP)
  └── VfxPool [40] ─────────► FIFO oldest recycle (DamageText / HitFlash)
```

### Key Interfaces
- `public readonly struct PoolHandle<T> { public readonly EntityId Id; public readonly uint Generation; ... }`
- `public interface IPoolable { uint GenerationId { get; } bool IsPooled { get; } void OnAcquire(); void OnRelease(); }`
- `ObjectPoolService`: `AcquireEnemy(EnemyConfig, Vector2, bool isPriority)`, `AcquireProjectile(...)`, `SpawnOrMergeGem(Vector2, int xp)`, `AcquireVfx(...)`, `Release(EntityId, uint generation)`, `ReleaseAll()`.

### Implementation Guidelines
- **Must** use a single `PooledEnemy` prefab configured dynamically via `EnemyConfig` (`ApplyConfig(EnemyConfig)` inside `OnAcquire()`) instead of separate per-species pools.
- **Must** reset `SpriteRenderer.sprite`, `SpriteRenderer.color = Color.white`, `SpriteRenderer.flipX = false`, `SpriteRenderer.sharedMaterial = DefaultEnemyMaterial`, `transform.localScale = Vector3.one`, `Collider2D.enabled`, and `Rigidbody2D.linearVelocity = Vector2.zero` (if present) on `OnRelease()` / `OnAcquire()`.
- **Must** use `EntityId` (`Object.GetEntityId()`) for any object dictionary keys (`Dictionary<EntityId, ...>` implements `IEquatable<EntityId>` without boxing); **must never** cast `EntityId` to/from `int` or call `GetInstanceID()`.
- **Must** decorate all static registries/counters with `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` (clearing only static fields/delegates, never touching scene instances there) and iterate `ReleaseAll()` in reverse order cleanly on `OnDestroy` or `ResetRun()`.
- **Must never** call `Instantiate` or `Destroy` after `Awake()` pre-warm completes, and **must never** emit `OnEnemyKilled` during pool eviction or out-of-range despawn.

## Alternatives Considered

### Alternative 1: Separate Per-Species Pools (`BatPool`, `SkeletonPool`, `GhoulPool`)
- **Description**: Pre-warm fixed quotas per enemy prefab (`e.g., 55 Bat, 40 Skeleton, 20 Ghoul`).
- **Pros**: No runtime `EnemyConfig` property swap on acquire.
- **Cons**: Wastes pre-warmed memory in early waves (when Ghouls don't spawn) and starves late Bat swarms even when Ghoul slots sit empty.
- **Rejection Reason**: Poor slot utilization under tight 115-regular-enemy cap.

### Alternative 2: Dynamic Pool Expansion with `Instantiate` Fallback
- **Description**: Allow pools to grow dynamically if `80` or `120` is exceeded.
- **Pros**: Never hits a hard ceiling.
- **Cons**: Causes WebGL GC/Instantiate hitches at peak wave intensity and breaks GDD cap guarantees (`80`-gem merge, `80`-projectile FIFO, `115`-regular cap).
- **Rejection Reason**: Directly violates `object-pooling-and-runtime-lifecycle.md` Core Rule 1 & 4.

## Consequences

### Positive
- Guarantees zero combat allocation and deterministic `320`-object memory footprint on WebGL.
- Prevents wave-mix pool starvation and eliminates stale static state when Unity 6.6 skips Domain Reload.

### Negative
- Requires strict discipline resetting every component field in `PooledEnemy.OnAcquire()` (missed resets e.g. `sharedMaterial` would carry flash state onto reused enemies).

## Risks
- *Risk:* A `PooledEnemy` evicted during Boss spawn while mid-flash (`0.08s`) retains white flash material on next spawn.
  *Mitigation:* `OnRelease()` resets `sharedMaterial = defaultEnemyMaterial` synchronously before returning to the free queue.

## GDD Requirements Addressed

| GDD System | Requirement | How This ADR Addresses It |
|---|---|---|
| `object-pooling-and-runtime-lifecycle.md` | `320` prewarm, `IPoolable`, `generationId`, `EntityId`, `SubsystemRegistration`, priority eviction, `merged_gem_xp` | Unified `ObjectPoolService` + `PooledEnemy` + `EntityId` handles |
| `enemy-ai-and-wave-director.md` | `regular_enemy_cap = 115`, `elite_reserved_slots = 5`, Boss eviction prioritizes regular enemies | Enforced inside `AcquireEnemy(..., isPriority)` |
| `xp-soul-gems-and-level-up-drafting.md` | `80`-gem cap merge up to `9999` + spill/overflow | Handled atomically inside `SpawnOrMergeGem` |

## Performance Implications
- **CPU**: `O(1)` stack/ring-buffer acquire/release; `O(N <= 80)` linear scan only when gem pool saturates at `80/80`.
- **Memory**: Fixed pre-warmed heap at arena load (`0` runtime allocations).
- **Load Time**: One-time `320`-instance `Awake()` prewarm (`< 50 ms` once per scene load).

## Migration Plan
1. Author `EnemyConfig` `ScriptableObject` and `ObjectPoolService` in `Foundation/Pooling`.
2. Add EditMode tests covering double-release, Boss eviction priority, and `9999` XP overflow before building combat.

## Validation Criteria
- EditMode NUnit suite passes all `8` Acceptance Criteria checks of `object-pooling-and-runtime-lifecycle.md`.
- PlayMode test with `Domain Reload` disabled confirms `activeCount == 0` across repeated Play sessions and `ResetRun()` calls.

## Related
- Depends on [ADR-0001](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0001-physics2d-isolation-and-spatial-grid.md)
- Enables [ADR-0003](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0003-core-orchestration-and-event-bus.md), [ADR-0004](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0004-urp-2d-srp-batcher-and-safe-frame.md)
- GDDs: `object-pooling-and-runtime-lifecycle.md`, `enemy-ai-and-wave-director.md`, `xp-soul-gems-and-level-up-drafting.md`
