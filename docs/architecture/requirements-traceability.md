# Requirements Traceability Matrix (RTM) — *Last Spark*

> **Last Updated:** `2026-12-03`
> **Mode:** `/architecture-review full` (`workflow: standard`, post-`ADR-0006` remediation)
> **Engine:** Unity `6000.6.0f1`
> **Coverage:** `22/23` TRs `Covered` (`95.7%`), `1/23` `Partial` (`4.3%` — Alpha `#10` Persistence deferred by scope), **`0` Gaps (`0%`)**; Full Chain (`GDD -> ADR -> Story -> Test`): `0%` *(Stories & gameplay tests pending Pre-Production/Production)*

## How to Read This Matrix

| Column | Meaning |
|---|---|
| `TR-ID` | Permanent requirement ID registered in `docs/architecture/tr-registry.yaml` |
| `GDD` | Authoritative design document |
| `ADR` | Accepted ADR(s) governing technical implementation |
| `Story` | Implementing story under `production/epics/` *(pending `/create-epics` & `/create-stories`)* |
| `Test File` | Automated test path under `Assets/Tests/` *(pending Production stories)* |
| `ADR Coverage` | `COVERED` / `PARTIAL` / `NO ADR` |

## Full Traceability Matrix

| TR-ID | GDD | Layer / Requirement | ADR | Story | Test File | ADR Coverage |
|---|---|---|---|---|---|---|
| `TR-pooling-001` | `object-pooling-and-runtime-lifecycle.md` | Pre-warm `320` instances (`120`/`80`/`80`/`40`), `0` runtime alloc | `ADR-0002` | NO STORY | `—` | COVERED |
| `TR-pooling-002` | `object-pooling-and-runtime-lifecycle.md` | `IPoolable`, `generationId`, `EntityId`, `SubsystemRegistration`, `ReleaseAll` | `ADR-0002`, `ADR-0003` | NO STORY | `—` | COVERED |
| `TR-pooling-003` | `object-pooling-and-runtime-lifecycle.md` | Regular `115` cap, Boss regular-before-Elite eviction, `9999` gem spill | `ADR-0002` | NO STORY | `—` | COVERED |
| `TR-movement-001` | `input-and-player-movement.md` | Input System `Gameplay/Move`, `UI/Pause`, `flipX`, zero legacy `Input` | `ADR-0005` | NO STORY | `—` | COVERED |
| `TR-movement-002` | `input-and-player-movement.md` | `effective_move_speed` `[2.5, 11.0]`, `48x32` wall-slide, `dt <= 0.05s` | `ADR-0001` | NO STORY | `—` | COVERED |
| `TR-movement-003` | `input-and-player-movement.md` | `480x270` `16 PPU` `Point` smooth follow, `16:9` rect, `LockMovement` re-poll | `ADR-0004`, `ADR-0003`, `ADR-0005` | NO STORY | `—` | COVERED |
| `TR-health-001` | `health-shield-and-damage-pipeline.md` | Intake order, `OnIncomingHitWhileLowHp` save, `25%/40%` caps, `0.45s` + `0.25s` grace | `ADR-0006`, `ADR-0001` | NO STORY | `—` | COVERED |
| `TR-health-002` | `health-shield-and-damage-pipeline.md` | NonAlloc `OverlapCircle[128]`, `SyncTransforms`, `DamageResult`, single `OnEnemyKilled` | `ADR-0001`, `ADR-0003`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-health-003` | `health-shield-and-damage-pipeline.md` | HP/heal clamp `[80, 370]`, `Dead` locks heal, `0.08s` `Universal2D` hit-flash + VFX | `ADR-0004`, `ADR-0002`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-xp-draft-001` | `xp-soul-gems-and-level-up-drafting.md` | Sole `OnEnemyKilled` gem owner, magnet `2.5-6.5u`, pull `8->22 u/s`, `0` `Light2D` | `ADR-0003`, `ADR-0002`, `ADR-0001`, `ADR-0004` | NO STORY | `—` | COVERED |
| `TR-xp-draft-002` | `xp-soul-gems-and-level-up-drafting.md` | XP curve, `4+4` Lv3 filter, 3-card roll, Fallback cards + Alpha flag | `ADR-0003`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-xp-draft-003` | `xp-soul-gems-and-level-up-drafting.md` | Multi-level Draft queue via `RunStateManager`, `0.2s` lock, `Dead` abort, `0.25s` grace | `ADR-0003`, `ADR-0001`, `ADR-0005`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-surge-001` | `last-breath-surge-system.md` | `< 30%` auto + pre-damage trigger, `1.5s` shield + `5.0s` overload, `timeScale` freeze | `ADR-0003`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-surge-002` | `last-breath-surge-system.md` | Comeback heals (`25%` Elite 1x / `+1` reg cap `<= 30% MaxHP`), `25s` CD (`12s` floor) | `ADR-0003`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-surge-003` | `last-breath-surge-system.md` | Player `Light2D` shift, sawtooth ring, `0.04s` post-clamp screen pulse, `totalClutchesCount` | `ADR-0004`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-combat-001` | `auto-weapon-and-synergy-combat.md` | Auto-target (`10u`, `<= 5u` Elite priority), `WeaponConfig`/`PassiveConfig` + VS flags | `ADR-0001`, `ADR-0002`, `ADR-0003`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-combat-002` | `auto-weapon-and-synergy-combat.md` | Fire interval `>= 0.18s`, unpooled Orbit AS scaling, `synergy_empowered`, ledger | `ADR-0002`, `ADR-0003`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-wave-ai-001` | `enemy-ai-and-wave-director.md` | `480s` 4-phase spawn, `scaled_enemy_hp` (Boss `6784`), `isBossModeEnabled` win toggle | `ADR-0002`, `ADR-0003`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-wave-ai-002` | `enemy-ai-and-wave-director.md` | Corner spawn ring, stray despawn, `2x2` steering, pooled Boss `[!]` dashed ring | `ADR-0001`, `ADR-0002`, `ADR-0003`, `ADR-0004`, `ADR-0006` | NO STORY | `—` | COVERED |
| `TR-ui-001` | `combat-hud-drafting-and-end-run-ui.md` | Event-driven UI Toolkit `2.0`, `1280x720` `Expand` `#safe-frame-16x9`, `> 88%` clear | `ADR-0004`, `ADR-0003` | NO STORY | `—` | COVERED |
| `TR-ui-002` | `combat-hud-drafting-and-end-run-ui.md` | Modal stack precedence, `1/2/3` `0.2s` lock, 1-click Play Again `ResetRun()` | `ADR-0003`, `ADR-0005`, `ADR-0001` | NO STORY | `—` | COVERED |
| `TR-audio-001` | `systems-index.md` (`#9 Audio` VS) | `IAudioService`, `<= 8` WebGL voices, `Play` click unlock, zero `AudioMixer` DSP | `ADR-0005` | NO STORY | `—` | COVERED |
| `TR-meta-001` | `systems-index.md` (`#10 Meta` Alpha) | `MetaProgressionEnabled` feature-flag isolation + Alpha LocalStorage adapter | `ADR-0003` *(flag only)* | NO STORY | `—` | PARTIAL *(Alpha Cut Buffer)* |

## Coverage Summary

| Status | Count | % |
|---|---|---|
| `COVERED` (GDD → Accepted ADR complete) | **22** | **95.7%** |
| `PARTIAL` (Deferred Alpha persistence only) | **1** | **4.3%** |
| `NO ADR` (Foundation/Core/Feature/UI Gaps) | **0** | **0.0%** |
| **Total Requirements** | **23** | **100%** |

## History

| Date | Coverage (`GDD -> ADR`) | Notes |
|---|---|---|
| `2026-12-03` | `95.7%` (`22/23` Covered, `0` Gaps) | Initial full traceability matrix after adding `ADR-0006` to close `TR-health-001` Core gap |
