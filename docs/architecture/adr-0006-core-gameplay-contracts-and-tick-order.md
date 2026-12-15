# ADR-0006: Core & Feature Gameplay Contracts, Frame Tick Order & Upgrade Schemas

## Status
Accepted

## Date
2026-12-03

## Last Verified
2026-12-03

## Decision Makers
User, Independent Architecture Reviewer (`architecture-review full`), Unity Specialist (`6000.6.0f1`)

## Summary
To close the Core-layer coverage gap (`TR-health-001`–`003`, `TR-surge-001`–`002`, `TR-combat-001`–`002`, `TR-xp-draft-002`) and prevent stale `Physics2D.SyncTransforms()` ordering bugs, `SimulationCoordinator` enforces a strict single-frame execution pipeline (`Steering -> SyncTransforms -> Combat/Damage -> Surge/Wave`) while explicit typed interfaces lock `Health ↔ Surge ↔ Drafting ↔ AutoWeapon` contracts and immutable `ScriptableObject` upgrade schemas.

## Engine Compatibility

| Field | Value |
|-------|-------|
| **Engine** | Unity `6000.6.0f1` |
| **Domain** | Core |
| **Layer** | Core |
| **Knowledge Risk** | LOW (C# 9+ interfaces, `ScriptableObject` schemas, deterministic `Update()` loop orchestration) |
| **References Consulted** | `docs/engine-reference/unity/VERSION.md`, `docs/engine-reference/unity/current-best-practices.md`, `docs/engine-reference/unity/breaking-changes.md` |
| **Post-Cutoff APIs Used** | `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` static delegate clearing; `Physics2D.SyncTransforms()` single-point driver |
| **Verification Required** | EditMode: Health `25%/40%` damage caps, `0.45s` i-frames + `max(invuln, 0.25f)` post-draft grace, `OnIncomingHitWhileLowHp` pre-damage Surge save, regular heal `<= 30% MaxHP` cap, Fallback `+8% DMG` cap `2.0`, *Pumpkin Orbit* AS hit-CD `>= 0.20s` |

## ADR Dependencies

| Field | Value |
|-------|-------|
| **Depends On** | ADR-0001, ADR-0002, ADR-0003 |
| **Enables** | Story creation & implementation of `#3 Health`, `#4 XP Drafting`, `#5 Surge`, `#6 Auto-Weapon`, `#7 Wave AI` |
| **Blocks** | Gameplay Epic/Story implementation in Production |
| **Ordering Note** | Depends on Foundation (`ADR-0001`, `ADR-0002`) and Core orchestration (`ADR-0003`); all three upstream ADRs are Accepted |

## Context

### Problem Statement
An independent `/architecture-review` (`full`) flagged `TR-health-001` (`health-shield-and-damage-pipeline.md`) as an uncovered Core gap, `TR-surge-*` / `TR-combat-*` / `TR-xp-draft-002` as partially specified (`WeaponConfig` / `PassiveConfig` schemas, unpooled *Pumpkin Orbit* rig, `ApplyFallbackDamageBonus`, `GetWeaponDamageBreakdown()`, VS weapon gating), and `ADR-0001`'s frame order (`EnemySteering2D` → `SyncTransforms()` → weapon `OverlapCircle`) as implicit without a single tick driver.

### Constraints
- Zero GC allocations inside `Update()` / `LateUpdate()` combat ticks (`readonly struct` payloads).
- `EditorSettings.asset` skips Domain Reload — config `ScriptableObject`s remain immutable at runtime.
- Clean isolation between Week-1 MVP (`2` weapons, survival win at `08:00`) and Week-2 Vertical Slice (`Reaper Scythe`, `Ember Nova`, `Pumpkin Ghoul`, Boss, Audio).

### Requirements
- Explicit `HealthDamageService` intake pipeline and `Health ↔ Surge ↔ Drafting ↔ AutoWeapon` API contracts.
- Single deterministic frame tick order guaranteeing `Physics2D.SyncTransforms()` runs after steering and before overlap queries.
- Typed `WeaponConfig`, `PassiveConfig`, `SurgeConfig`, and expanded `RunFeatureFlags` (`VerticalSliceContentEnabled`) schemas.

## Decision

1. **Deterministic Frame Tick Driver (`SimulationCoordinator`):** A single `MonoBehaviour` tick coordinator (`[DefaultExecutionOrder(-50)]` or single centralized `Update()` loop gated by `RunStateManager.IsPlaying`) calls systems in exact order every frame: `(1) EnemySteering2D.Tick(dt)` (updates `SpatialHashGrid2D` + enemy transforms) → `(2) Physics2D.SyncTransforms()` (called **once**) → `(3) AutoWeaponManager.Tick(dt)` & `HealthDamageService.ProcessContacts()` (`OverlapCircle` queries) → `(4) WaveDirector.Tick(dt)`, `XpDraftService.TickGems(dt)`, `LastBreathSurgeController.Tick(dt)`.
2. **`HealthDamageService` Pipeline & Comeback / Grace Contracts:**
   - **Pre-damage Surge rescue:** When a hit arrives while `SurgeState == Ready` and `currentHp < 30% MaxHP`, emit `GameEventBus.OnIncomingHitWhileLowHp` **before** subtracting damage so `LastBreathSurgeController` triggers `ActivateSurgeShield(1.5f)` and absorbs the hit cleanly (`TR-health-001`, `TR-surge-001`).
   - **Damage intake order:** `is_invulnerable` (i-frames `0.45s`, `Surge_Shielded`, or `PostDraftGrace`) → `max(1, incoming - flat_armor)` → cap `25% MaxHP` (`40% MaxHP` if `is_telegraphed_boss_hit`) → shield absorb → subtract HP → i-frames `0.45s` → `OnLowHpThresholdReached` or `OnPlayerDied` (`Dead` locks all subsequent heals in frame).
   - **Grace non-truncation:** `ActivatePostDraftGrace(float duration = 0.25f)` sets `invulnTimer = Mathf.Max(invulnTimer, duration)` so `1.5s` Surge shield is never cut short.
   - **Enemy damage & duplicate-kill guard:** `ApplyDamage(DamagePacket)` locks `isDead` before invoking `OnEnemyKilled(EnemyKilledEvent)` and returns `DamageResult(actualDamage, killed)`. `LastBreathSurgeController` enforces regular-kill healing `<= floor(maxHp * 0.30f)` (`+1` up to `+10`/Surge) and Elite/Boss heal `round(maxHp * 0.25f)` (`1x`/Surge).
3. **`AutoWeaponManager` Contracts, Unpooled Orbit & Feature Schemas:**
   - **Data Schemas:** Immutable `WeaponConfig`, `PassiveConfig`, and `SurgeConfig` `ScriptableObject` assets (`[SerializeField] private` backing fields, read-only properties). `RunFeatureFlags` adds `bool VerticalSliceWeaponsEnabled` alongside `IsBossModeEnabled`, `PumpkinGhoulEnabled`, and `MetaProgressionEnabled`.
   - **Contracts:** `XpDraftService` queries eligible upgrades (`4+4` cap, `level < 3`, priority `>= 1` owned) and invokes `ApplyUpgradeChoice(UpgradeId)` or `ApplyFallbackDamageBonus(0.08f)` (capped `player_damage_bonus <= 2.0f`, cleared in `RestartRun()`).
   - **Unpooled *Pumpkin Orbit* & Ledger:** *Pumpkin Orbit* attaches as a fixed `4`-child player orbit rig toggled active (`0–4` orbs by level) scaled by `effective_orbit_hit_cd = max(0.20, 0.50 / (1 + passiveAS + surgeAS))` and angular velocity, never consuming projectile pool slots. `AutoWeaponManager` tracks `actualDamage` from every `DamageResult` per weapon ID and exposes `GetWeaponDamageBreakdown()` for `EndRun_Screen`.

### Architecture Diagram
```
SimulationCoordinator.Update()  [if (!RunStateManager.IsPlaying) return;]
  ├── 1. EnemySteering2D.Tick(dt)          ──► moves enemies + rebuilds SpatialHashGrid2D
  ├── 2. Physics2D.SyncTransforms()        ──► ONCE per frame
  ├── 3. AutoWeaponManager & HealthDamage  ──► OverlapCircle[128] -> DamageResult -> Ledger
  │        ▲                                     ├── OnIncomingHitWhileLowHp -> ActivateSurgeShield(1.5s)
  │        │ ApplyFallbackDamageBonus(+0.08)     ├── OnEnemyKilled (sole XP gem owner: XpDraftService)
  │        └── XpDraftService ──────────────────►├── ApplyHeal(20) / ActivatePostDraftGrace(max(invuln, 0.25s))
  └── 4. WaveDirector / Surge / GemPull    ──► timers frozen automatically when !IsPlaying
```

### Key Interfaces
- `IHealthDamageService`: `DamageResult ApplyEnemyDamage(EntityId targetId, DamagePacket packet); bool ApplyPlayerHit(int incomingDamage, bool isTelegraphedBossHit); void ApplyHeal(int amount, bool allowAboveLowHpThreshold = true); void ActivateSurgeShield(float duration); void ActivatePostDraftGrace(float duration);`
- `IAutoWeaponService`: `IReadOnlyList<UpgradeOption> GetEligibleUpgrades(); void ApplyUpgradeChoice(string upgradeId); void ApplyFallbackDamageBonus(float delta); IReadOnlyDictionary<string, int> GetWeaponDamageBreakdown();`
- `GameEventBus` expanded events (`readonly struct`): `OnLowHpThresholdReached`, `OnIncomingHitWhileLowHp`, `OnEnemyKilled(EnemyKilledEvent)`, `OnHpChanged(HpChangedEvent)`, `OnShieldChanged(bool)`, `OnSurgeStateChanged(SurgeStateEvent)`, `OnLoadoutChanged`, `OnWaveTimerUpdated`, `OnBossSpawned`, `OnBossHpChanged`, `OnVictoryTriggered`, `OnPlayerDied`.

### Implementation Guidelines
- **Must** execute enemy steering, the single `Physics2D.SyncTransforms()`, and combat overlap checks strictly via `SimulationCoordinator` in order — **never** rely on arbitrary multi-script `Update()` ordering.
- **Must** implement `ActivatePostDraftGrace` via `Mathf.Max(invulnTimer, 0.25f)` and check `Surge Ready && currentHp < 30%` **pre-mitigation** via `OnIncomingHitWhileLowHp`.
- **Must** track per-weapon End-Run damage strictly from `DamageResult.actualDamage` returned by `HealthDamageService.ApplyEnemyDamage`.
- **Must never** place *Pumpkin Orbit* orbs into the `80`-slot projectile pool, allow regular Surge kills to heal past `floor(maxHp * 0.30f)`, or leave `WeaponConfig`/`PassiveConfig`/`RunFeatureFlags` mutable at runtime.

## Alternatives Considered

### Alternative 1: Independent `MonoBehaviour.Update()` Scripts with `[DefaultExecutionOrder]` Per File
- **Description**: Scatter `[DefaultExecutionOrder(-20/-10/0)]` attributes across 7 scripts without a coordinator.
- **Pros**: No coordinator class.
- **Cons**: Fragile implicit dependencies and repeated `RunStateManager.IsPlaying` boilerplate across ticks.
- **Rejection Reason**: Explicit `SimulationCoordinator` guarantees deterministic `SyncTransforms()` placement and zero ordering drift.

### Alternative 2: Polling `Health` Stats Inside `Surge` and `AutoWeapon` Every Frame
- **Description**: Have Surge poll `Health.CurrentHp` each frame rather than using `OnLowHpThresholdReached` / `OnIncomingHitWhileLowHp`.
- **Pros**: Fewer events.
- **Cons**: Cannot intercept damage pre-mitigation on cooldown expiry (`BLK-02`), risking lethal deaths at `< 30% HP`.
- **Rejection Reason**: Fails Pillar 2 (*Clutch on the Brink*).

## Consequences

### Positive
- Eliminates all Core/Feature traceability gaps (`TR-health-001..003`, `TR-xp-draft-002`, `TR-surge-001..002`, `TR-combat-001..002`).
- Locks deterministic `SyncTransforms()` and Web-1 vs Week-2 VS gating cleanly.

### Negative
- Gameplay tick systems register with `SimulationCoordinator` rather than running standalone `Update()` loops.

## Risks
- *Risk:* Duplicate registration or missed tick on `RestartRun()`.
  *Mitigation:* Wire references via Inspector or explicit `Initialize` from `RunLifecycleController` (zero `FindObjectOfType`).

## GDD Requirements Addressed

| GDD System | Requirement | How This ADR Addresses It |
|---|---|---|
| `health-shield-and-damage-pipeline.md` | `TR-health-001..003`: damage intake order, pre-damage Surge save, `0.25s` grace, `DamageResult`, `Dead` heal lock | `IHealthDamageService` contract + `OnIncomingHitWhileLowHp` + `Max(invuln, 0.25f)` |
| `last-breath-surge-system.md` | `TR-surge-001..002`: `1.5s/5.0s`, regular heal cap `<= 30%`, `SurgeConfig` | `SurgeConfig` SO + threshold clamp in comeback heal |
| `auto-weapon-and-synergy-combat.md` | `TR-combat-001..002`: unpooled Orbit AS scaling, `WeaponConfig`, `ApplyFallbackDamageBonus`, damage ledger | `IAutoWeaponService` + fixed Orbit rig + `VerticalSliceWeaponsEnabled` |
| `xp-soul-gems-and-level-up-drafting.md` | `TR-xp-draft-002`: upgrade roll interface + Fallback `+8% DMG` | `GetEligibleUpgrades()` / `ApplyUpgradeChoice()` / `ApplyFallbackDamageBonus()` |

## Performance Implications
- **CPU**: Single `Physics2D.SyncTransforms()` call per frame + zero-GC `readonly struct` events.
- **Memory**: `0` runtime allocations (`WeaponConfig`/`PassiveConfig`/`SurgeConfig` are shared SO assets).
- **Load Time**: Negligible.

## Migration Plan
1. Implement `SimulationCoordinator`, `IHealthDamageService`, `IAutoWeaponService`, and `RunFeatureFlags` during Epic 1–2 Foundation/Core stories.

## Validation Criteria
- EditMode suite covers all `Health` damage caps, pre-damage Surge rescue, `0.25s` non-truncating grace, `<= 30%` regular heal cap, Fallback `+8% DMG` cap `2.0`, and *Pumpkin Orbit* AS hit-CD scaling.

## Related
- Depends on [ADR-0001](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0001-physics2d-isolation-and-spatial-grid.md), [ADR-0002](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0002-object-pooling-and-domain-reload.md), [ADR-0003](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0003-core-orchestration-and-event-bus.md)
