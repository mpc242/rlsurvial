# Internal Changelog: v1.0.0-alpha (MVP + Polish Release Candidate)
Date: 2026-12-06
Sprint(s): Sprints 1–5 (`sprint-001.md` .. `sprint-005.md`, Epics 1–9 / `27/27` stories)
Commits: `NOT ASSESSED — NO DATA` (no `.git` repository / `git` CLI on host; generated directly from verified Sprint 1–5 sprint, story, QA, and architecture records per project owner authorization)

## New Features
- **Foundation Pooling, Input, Events & Runtime Flags (`Epics 1–2`, Sprint 1)** — `ObjectPoolService` zero-alloc entity/projectile/gem pooling, `PlayerInputReader` (Unity Input System `WASD`/Arrows + `NaN`/`Infinity` clamping), `GameEventBus`, `RunStateManager` (`Title > Playing > Pause > Draft > EndRun`), and `RunFeatureFlags` asset (`Assets/Data/RunFeatureFlags.asset`).
  - Design docs: `design/gdd/` systems `#1`–`#2`, `docs/architecture/` (`ADR-0001`..`ADR-0006`)
- **Player Movement, Health, Invulnerability & Last Breath Surge (`Epics 3–4`, Sprints 1–2)** — `PlayerMovement`, `HealthDamageService` (`100` MaxHP, hitflash, damage cooldown), and `LastBreathSurgeController` emergency low-HP Surge shield/heal burst.
  - Design docs: `design/gdd/` systems `#3`–`#4`
- **XP Collection, Magnetic Gems, 3-Card Draft & 4 Auto-Weapons (`Epics 5–6`, Sprint 3)** — `XpDraftService`, magnetic `XpGem` pickup, paused 3-card upgrade Draft modal with `1–3` / pointer selection (`0.2s` unscaled safety guard), and 4 auto-weapons (*Lantern*, *Reaper Scythe*, *Garlic Ward*, *Bone Daggers*) with tiered scaling.
  - Design docs: `design/gdd/` systems `#5`–`#6`
- **Halloween Horde Wave Director, Spatial Hash Steering & 08:00 Boss (`Epic 7`, Sprint 4)** — `WaveDirector`, `SpatialHashGrid2D` zero-GC neighbor separation (`120`+ concurrent enemies), Zombie/Ghost/Pumpkin Ghoul archetypes, and `08:00` Crypt Lord Boss with windup telegraph.
  - Design docs: `design/gdd/` system `#7`
- **Dark Halloween Combat HUD, Title, Draft, Pause & End-Run UI (`Epic 8`, Sprint 4)** — UI Toolkit (`LastSparkHud.uxml`/`LastSparkHud.uss`) `1280x720 Expand` `#safe-frame-16x9` HUD, `#FFF3B0` Surge shield gold border feedback, weapon/passive slot level pips, Boss `#9D4EDD` HP bar, Title overlay, Draft modal, `Esc` Pause screen, and Victory/Defeat End-Run summary.
  - Design docs: `design/gdd/` system `#8`, `design/ux/`, `design/gdd/art-bible.md`

## Improvements
- **Art Bible 9-Slice Chamfered Gothic Frames & Pixel HUD Icons (`Story 9-3`, Sprint 5)** — Authored crisp `24x24` `50 PPU` `Point` 9-slice frame sprites (`ui_modal_frame_steel_24.png`, `ui_modal_frame_gold_24.png` with `-unity-slice-scale: 1px`) and renamed HUD icons via `AssetDatabase.MoveAsset` (`ui_heart_cracked_16.png`, `ui_surge_badge_16.png`, `ui_kill_skull_16.png`); `art-director` `APPROVED` & `qa-lead` `SIGNED_OFF` across `1280x720` and `1280x900` WebGL screenshots.
- **120-Enemy WebGL Simulation Soak & Brotli Sync (`Story 9-2`, Sprint 5)** — Verified `119–120` active enemy simulation soak (`avgSimMs=0.1917 ms`, `maxSimMs=0.4956 ms` inside `16.6 ms` frame budget, `0 B` steering GC allocation) and synced `WebGLBuilder.ApplyBaselineSettings()` with `WebGLCompressionFormat.Brotli` (`ProjectSettings.asset:574` = `0`, `11,614,645`-byte WebGL bundle).

## Bug Fixes
- **Story `8-3` Visual & Modal Regressions Fixed (Sprint 4)** — Fixed missing `ShieldChanged` event emission in `HealthDamageService.ActivateSurgeShield` / `TickTimers`, fixed `CombatHudPresenter.HandleShieldChanged` (`evt.HasShield || evt.ActiveShield > 0`) and weapon/passive level pip bindings, prevented dual Draft card hover+keyboard highlight via `PointerEnterEvent`/`FocusInEvent`, replaced Unicode `•`/`—` with ASCII `|`/`-`, and added `#unity-canvas:focus` outline removal in `WebGLBuilder.cs`.

## Balance Changes
- **MVP Flag Promotion & Balance Validation (`Story 9-1`, Sprint 5)** — Audited economy/XP/damage formulas via `/balance-check` (`HEALTHY`), enabled `isBossModeEnabled: 1`, `pumpkinGhoulEnabled: 1`, and `verticalSliceWeaponsEnabled: 1` (`metaProgressionEnabled: 0`) in `Assets/Data/RunFeatureFlags.asset`, and verified `480s` Boss spawn -> `#9D4EDD` Boss HP -> `DAWN SURVIVED - VICTORY` in `SampleScene` PlayMode.

## Technical Debt / Refactoring
- **Zero-Debt & Layer Hygiene Maintained (Sprints 1–5)** — Preserved strict `Presentation -> Feature -> Core -> Foundation` dependency direction (e.g., `ProjectilePresentation` struct isolation) with `0` `TODO`/`FIXME`/`HACK` comments across all `63` C# files in `Assets/Scripts/`.

## Known Issues & Post-MVP Scope
- **Deferred to Post-MVP (`v1.1`)** — Systems `#9` (*Audio & Feedback Manager*) and `#10` (*Meta-Progression & Local Save*) are locked `Deferred Post-MVP v1.1` in `design/gdd/systems-index.md`.
- **Accepted Low-Severity Security Hygiene (`SEC-001`..`SEC-005`)** — Five `LOW` items documented as Accepted Risk in `production/security/security-audit-2026-12-06-full.md` (`CLEAR TO SHIP`).
- **Carry-Forward Verification Notes** — Continuous human `00:00–08:00` WebGL playthrough and desktop hardware-GPU DevTools `Performance` trace carried forward as non-blocking follow-ups.

## Metrics
- **Stories Completed:** `27/27` across `9/9` Epics (`100%` velocity Sprints 1–5)
- **Automated Tests:** `EditMode 83/83 passed`, `PlayMode 76/76 passed`
- **Technical Debt Markers (`Assets/Scripts`):** `0 TODO`, `0 FIXME`, `0 HACK` (`63` `.cs` files)
- **Total commits / Lines changed:** `NOT ASSESSED — NO DATA` (no `.git` history)

---

# What is New in v1.0.0-alpha

## New Features
- **Last Spark — 8-Minute Dark Halloween Survival Loop**: Dodge, survive, and auto-fire your way from `00:00` to `08:00` against escalating waves of Zombies, Ghosts, Pumpkin Ghouls, and the `08:00` Crypt Lord Boss to claim Victory at Dawn!
- **4 Auto-Weapons & 3-Card Draft Upgrades**: Unlock and level up Lantern, Reaper Scythe, Garlic Ward, and Bone Daggers alongside passive stat upgrades via an instant-pause 3-card upgrade Draft (`1–3` keys or mouse click).
- **Last Breath Surge**: Trigger an emergency golden Surge shield and burst when cornered at low health to turn desperate scrapes into clutch comebacks.

## Improvements
- **Crisp Gothic 9-Slice UI & Dark Halloween Pixel Aesthetic**: Updated Title, Draft, Pause, and Victory/Defeat overlays with chamfered steel/gold 9-slice borders, readable pixel icons, `#9D4EDD` Boss health bar, and Surge shield border feedback at `1280x720` (`Expand`).
- **WebGL Optimization**: Tuned enemy crowd handling and Brotli bundle compression for smooth browser play.

## Bug Fixes
- Fixed golden Surge shield HUD border not clearing cleanly after expiration, fixed weapon/passive upgrade pip display, and fixed keyboard/mouse dual highlight inside the Upgrade Draft screen.

## Known Issues
- Sound effects/music (`#9`) and persistent meta-progression unlocks (`#10`) are planned for the next update (`v1.1`).
- Extended desktop browser marathon sessions (`8+ minutes`) and hardware-specific GPU profiling are ongoing post-alpha verification items.

---
Thank you for playing *Last Spark*!
