# ADR-0001: Physics2D Isolation, 2x2 Spatial Grid Steering & WebGL Timestep

## Status
Accepted

## Date
2026-12-03

## Last Verified
2026-12-03

## Decision Makers
User, Technical Director (`TD-PHASE-GATE`), Unity Specialist (`6000.6.0f1` verified)

## Summary
To maintain 60 FPS (`16.6 ms`) on single-threaded WebGL with 120 enemies and 80 XP gems moving continuously, enemy-enemy separation and XP gem proximity use a zero-allocation `2x2` C# spatial-hash grid instead of Box2D rigidbodies, while Box2D is strictly isolated to Player wall-slide (`Rigidbody2D.linearVelocity`) and batched `Physics2D.OverlapCircle` queries.

## Engine Compatibility

| Field | Value |
|-------|-------|
| **Engine** | Unity `6000.6.0f1` |
| **Domain** | Physics |
| **Layer** | Foundation |
| **Knowledge Risk** | HIGH (`Rigidbody2D.linearVelocity`, `Physics2D.OverlapCircle` signature, `m_AutoSyncTransforms`) |
| **References Consulted** | `docs/engine-reference/unity/VERSION.md`, `docs/engine-reference/unity/breaking-changes.md`, `docs/engine-reference/unity/deprecated-apis.md`, `docs/engine-reference/unity/modules/physics.md` |
| **Post-Cutoff APIs Used** | `Rigidbody2D.linearVelocity`, `Physics2D.OverlapCircle(Vector2, float, ContactFilter2D, Collider2D[])` |
| **Verification Required** | PlayMode Automated: wall-slide along `48x32` bounds at `11.0 u/s` (`dt = 0.05s` clamp); EditMode/PlayMode non-allocating query verification (`0 B` GC, `Collider2D[128]` scratch capacity) |

## ADR Dependencies

| Field | Value |
|-------|-------|
| **Depends On** | None |
| **Enables** | ADR-0002, ADR-0003 |
| **Blocks** | Movement, Health/Damage, Auto-Weapon, and Enemy AI/Wave Director implementation |
| **Ordering Note** | Foundational layer decision; must be Accepted before any Physics2D or enemy steering code is written |

## Context

### Problem Statement
`ProjectSettings/Physics2DSettings.asset` currently ships with default 2D platformer gravity (`-9.81`), an all-colliding `m_LayerCollisionMatrix`, and `m_AutoSyncTransforms: 0`, while `ProjectSettings/TimeManager.asset` permits up to `0.33333334s` per step. Running 120 dynamically colliding Box2D enemies and 80 physics-driven XP gems on single-threaded WebGL risks broadphase bottlenecks and multi-step physics spikes on browser tab hitches.

### Constraints
- Single-threaded WebGL execution (`webGLThreadsSupport: 0`), `16.6 ms` frame budget (`60 FPS`).
- `48 x 32` closed arena with corner diagonal wall-sliding (`input-and-player-movement.md`).
- Up to `120` concurrent enemies + `80` projectiles + `80` XP gems with zero runtime GC.

### Requirements
- Zero unintended Box2D gravity or enemy-to-enemy solver work.
- Non-allocating combat hit detection (`<= 128` hits per query).
- Consistent `dt <= 0.05s` simulation step clamping across `FixedUpdate`, `Update`, and unscaled UI timers.

## Decision

We isolate Box2D `Physics2D` exclusively to player arena containment (`Rigidbody2D` with `linearVelocity` and zero-friction `PhysicsMaterial2D`), player trigger contact, and batched non-allocating `Physics2D.OverlapCircle` combat queries using dedicated isolated collision layers (`Player`, `Enemy`, `Projectile`, `ArenaBounds`). All `120` enemies move kinematically via transform updates with soft separation and neighbor lookups resolved in a zero-GC `2x2`-unit C# flat-array spatial hash grid (`int[] cellHeads`, `int[] nextIndex`), and `80` XP gems use pure squared-distance checks rather than Box2D colliders/rigidbodies.

### Architecture Diagram
```
[Player Rigidbody2D (Continuous, Zero-Friction, linearVelocity)] ◄──► [Box2D ArenaBounds Wall Colliders]
         │
         ▼
[FixedUpdate / Update Frame Order]
  1. EnemySteering2D.Update() ──► Rebuilds 2x2 SpatialGrid (int[] cellHeads, nextIndex) -> moves enemies
  2. Physics2D.SyncTransforms() (called ONCE per frame after steering, before queries)
  3. HealthDamageService & AutoWeaponManager ──► Physics2D.OverlapCircle(pos, r, filter, Collider2D[128])
  4. XpDraftService ──► Pure math distance/spatial check against PlayerPosition (0 Box2D components on gems)
```

### Key Interfaces
- `SpatialHashGrid2D`: flat `int[] cellHeads`, `int[] nextIndex` (`Array.Fill(cellHeads, -1)`); `Insert(int slotIndex, Vector2 pos)` and `QueryNeighbors(Vector2 pos, int[] outIndices, int maxCount)`.
- `Physics2D` shared scratch buffer: `static readonly Collider2D[] OverlapBuffer = new Collider2D[128];` paired with pre-configured `ContactFilter2D` (`useLayerMask = true`, `useTriggers = true`).

### Implementation Guidelines
- **Must** set `Physics2DSettings.asset` gravity to `(0, 0)`, define explicit layers (`Player`, `Enemy`, `Projectile`, `ArenaBounds`) in `TagManager.asset`, and isolate `m_LayerCollisionMatrix` so `Enemy x Enemy` and `Projectile x Projectile` never collide.
- **Must** set `TimeManager.asset` `Maximum Allowed Timestep` to `0.05f` and clamp `Mathf.Min(Time.unscaledDeltaTime, 0.05f)` in unscaled UI/grace timers.
- **Must** use `Rigidbody2D.linearVelocity`, `gravityScale = 0f`, `constraints = RigidbodyConstraints2D.FreezeRotation`, `CollisionDetectionMode2D.Continuous`, and zero-friction `PhysicsMaterial2D` on both Player and `ArenaBounds`.
- **Must** size `Collider2D[]` scratch buffers to `>= 128` slots (`max_active_enemies = 120` + Boss/Buffer) and call `Physics2D.SyncTransforms()` **at most once per frame** right after enemy kinematic movement and before weapon overlap checks.
- **Must never** attach `Rigidbody2D` or `Collider2D` to XP Soul Gems, interior tombstone decor props (visual-only), or call legacy `Rigidbody2D.velocity` / `OverlapCircleNonAlloc`.

## Alternatives Considered

### Alternative 1: Full Box2D Dynamic `Rigidbody2D` on All 120 Enemies & 80 Gems
- **Description**: Give every enemy and gem a `Rigidbody2D` and rely on Box2D solver impulses for crowd separation.
- **Pros**: Built-in Unity separation without writing a custom grid.
- **Cons**: `120+` dynamic circle-circle solver constraints per `FixedUpdate` generate high Box2D broadphase/island cost on single-threaded WebGL and cause unwanted bounce/snagging.
- **Rejection Reason**: Exceeds safe WebGL CPU budget during `0:06–0:08` 115-enemy saturation.

### Alternative 2: Brute-Force O(N^2) Pairwise Separation (`120 x 120`)
- **Description**: Loop all active enemies against all other active enemies in C# without spatial partitioning.
- **Pros**: Simpler than maintaining grid bucket arrays.
- **Cons**: `14,400` squared-distance checks every frame instead of `~6` neighbor checks per enemy (`~720`).
- **Rejection Reason**: Unnecessary O(N^2) overhead when flat-array `2x2` hashing is tiny and deterministic.

## Consequences

### Positive
- Eliminates Box2D solver churn on 120 enemies and 80 XP gems while keeping zero GC allocations per frame.
- Prevents diagonal tunnel-through or multi-step physics lag spikes when a WebGL browser tab loses focus.

### Negative
- Requires an explicit single `Physics2D.SyncTransforms()` call per frame before weapon overlap queries when enemies move via transform steering.

## Risks
- *Risk:* Projectile `Physics2D.OverlapCircle` queries reading stale Box2D AABBs if `SyncTransforms()` is skipped (`m_AutoSyncTransforms = 0`).
  *Mitigation:* Enforce deterministic frame execution order (Steering → single `SyncTransforms()` → Weapon/Hit queries) verified by a PlayMode integration test.

## GDD Requirements Addressed

| GDD System | Requirement | How This ADR Addresses It |
|---|---|---|
| `input-and-player-movement.md` | `48x32` wall-slide, `dt <= 0.05s` clamp, zero legacy Input | `Continuous` zero-friction `Rigidbody2D.linearVelocity` + `0.05s` max timestep |
| `health-shield-and-damage-pipeline.md` | NonAlloc `Physics2D` queries (`0` GC) | Shared `Collider2D[128]` scratch + `ContactFilter2D` |
| `enemy-ai-and-wave-director.md` | `2x2` spatial-grid kinematic steering for `120` enemies, no NavMesh | Flat-array `SpatialHashGrid2D` + visual-only interior arena props |
| `xp-soul-gems-and-level-up-drafting.md` | Magnet `2.5–6.5u` & `80` gem distance queries | Pure math distance checks (`0` Box2D components) |

## Performance Implications
- **CPU**: `< 0.5 ms/frame` for 120-enemy spatial steering (`~720` neighbor checks vs `14,400` O(N^2)).
- **Memory**: `~4 KB` static fixed arrays pre-allocated once at scene load (`0 B/frame` runtime GC).
- **Load Time**: Negligible.

## Migration Plan
1. Update `ProjectSettings/Physics2DSettings.asset`, `TagManager.asset`, and `TimeManager.asset` during Story 1 foundation setup.
2. Implement `SpatialHashGrid2D` and `OverlapBuffer[128]` helper in `Foundation/Physics`.

## Validation Criteria
- EditMode test confirms `SpatialHashGrid2D` returns exact neighbors without managed allocations (`GC.GetTotalAllocatedBytes`).
- PlayMode test confirms Player slides cleanly along `(+23.5, +15.5)` corner at `11.0 u/s` under `dt = 0.05s` clamp without tunneling, and `OverlapCircle` hits a newly steered enemy on the same frame.

## Related
- Enables [ADR-0002](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0002-object-pooling-and-domain-reload.md), [ADR-0003](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0003-core-orchestration-and-event-bus.md)
- GDDs: `input-and-player-movement.md`, `health-shield-and-damage-pipeline.md`, `enemy-ai-and-wave-director.md`, `xp-soul-gems-and-level-up-drafting.md`
