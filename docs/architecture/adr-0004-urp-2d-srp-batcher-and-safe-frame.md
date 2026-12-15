# ADR-0004: URP 2D SRP-Batcher Hit-Flash, Light2D Budget & Pixel Camera / 16:9 UI Safe Frame

## Status
Accepted

## Date
2026-12-03

## Last Verified
2026-12-03

## Decision Makers
User, Technical Director (`TD-PHASE-GATE`), Unity Specialist (`6000.6.0f1` verified)

## Summary
To preserve URP `17.6.0` SRP Batcher performance during `0.08s` white `#FFFFFF` hit-flashes across 120 enemies and prevent HUD corner clipping on non-16:9 WebGL viewports, enemies swap a single pre-built `M_SpriteHitFlash` `sharedMaterial` asset (banning `MaterialPropertyBlock` and `.material`) under a `<= 1` runtime `Point Light2D` budget, while a smooth orthographic `16:9` camera (`Camera.rect`) pairs with a UI Toolkit centered `1280x720` `#safe-frame-16x9` container.

## Engine Compatibility

| Field | Value |
|-------|-------|
| **Engine** | Unity `6000.6.0f1` (`URP 17.6.0`, `com.unity.ui 2.0.0`) |
| **Domain** | Rendering / UI |
| **Layer** | Presentation & Foundation |
| **Knowledge Risk** | HIGH (URP 17.6 SRP Batcher rules, RenderGraph mandatory if custom passes added; UI Toolkit `ScaleWithScreenSize` viewport mismatch) |
| **References Consulted** | `docs/engine-reference/unity/VERSION.md`, `docs/engine-reference/unity/breaking-changes.md`, `docs/engine-reference/unity/modules/rendering.md`, `docs/engine-reference/unity/modules/ui.md`, `Assets/Settings/UniversalRP.asset`, `Assets/Settings/Renderer2D.asset` |
| **Post-Cutoff APIs Used** | `PanelScaleMode.ScaleWithScreenSize`, `PanelScreenMatchMode.Expand`, URP `17.6.0` `Universal2D` SRP-Batcher CBUFFER |
| **Verification Required** | WebGL/PlayMode Visual Check: verify crisp `Point`-filtered `16 PPU` sprites (`#FFFFFF` hit-flash visible cleanly), `Camera.rect` letterbox parity with UI `#safe-frame-16x9` at `1280x720` and `1920x1080`, and `<= 2` active `Light2D` sources total |

## ADR Dependencies

| Field | Value |
|-------|-------|
| **Depends On** | ADR-0002, ADR-0003 |
| **Enables** | ADR-0005, Art Bible §8 Asset Standards, `/ux-design` |
| **Blocks** | Sprite shader/material authoring, Pixel Camera, and Combat HUD implementation |
| **Ordering Note** | Rendering & UI container layout must be locked before art import rules (`art-bible.md` §8) and `/ux-design` |

## Context

### Problem Statement
`UniversalRP.asset` enables SRP Batcher (`m_UseSRPBatcher: 1`), and `Renderer2D.asset` limits 2D light textures to `16`. Standard URP `Sprite-Lit-Default` multiplies `SpriteRenderer.color` by `_MainTex`, so setting `SpriteRenderer.color = Color.white` leaves dark Halloween sprites dark instead of flashing pure `#FFFFFF`; meanwhile `MaterialPropertyBlock` breaks SRP Batcher across 120 enemies and `renderer.material` allocates materials. In addition, a single `Point Light2D` without ambient lighting renders enemies `#000000` outside the lantern radius, and `UIDocument` renders full-canvas ignoring `Camera.rect` letterboxing on non-16:9 browser windows.

### Constraints
- Keep `<= 1` dynamic `Point Light2D` on Player (`0` lights on projectiles, enemies, and 80 XP gems).
- Maintain `> 88%` clear center combat viewport and sub-pixel smooth `480x270` (`16 PPU`, `Point` filtering) camera follow.
- Support WebGL canvas resizing between `1280x720`, `1920x1080`, and non-`16:9` browser aspect ratios cleanly.

### Requirements
- True `#FFFFFF` `0.08s` hit-flash with zero runtime allocations and full SRP Batcher compatibility.
- Dark Halloween ambient visibility outside lantern glow without exceeding 2D lighting budgets.
- Pixel-crisp UI Toolkit HUD edges aligned with the `16:9` camera gameplay viewport.

## Decision

1. **SRP-Batcher Hit-Flash (`sharedMaterial` Swap):** Author one tiny SRP-Batcher-compatible URP 2D HLSL shader (`"LightMode" = "Universal2D"` pass tag with `CBUFFER_START(UnityPerMaterial)` preserved) outputting `half4(1, 1, 1, texAlpha * input.color.a)` and one shared asset `M_SpriteHitFlash`. On hit, set `spriteRenderer.sharedMaterial = M_SpriteHitFlash` for `0.08s`, then restore `DefaultEnemyMaterial` (always restored in `IPoolable.OnRelease()`). Boss `1.0s` `[!]` AoE warning renders via a pre-built pooled additive/unlit dashed ring sprite (`0` dynamic LineRenderer allocations or material clones).
2. **2D Lighting Budget (`1 Point + 1 Ambient Global`):** Use `1` dynamic `Point Light2D` on Player (shifting `#FFB347 -> #E63946` during Surge) plus `1` `Global Light 2D` at low dark-night ambient intensity (`~0.25–0.35`, `#1E2030` tint) so distant silhouettes remain readable without extra point lights; attach `0` `Light2D` components to enemies, projectiles, and XP gems. Disable unnecessary 3D main-light shadows (`m_MainLightShadowsSupported: 0`) on `Assets/Settings/UniversalRP.asset`.
3. **Sub-Pixel Camera, Surge Micro-Pulse & Synchronized `16:9` UI Safe Frame:** Use standard orthographic `Camera` (`orthographicSize = 8.4375f` for `480x270 @ 16 PPU`, omitting `PixelPerfectCamera` so `LateUpdate` `1 - exp(-k*dt)` smoothing never jitter-snaps), enforce `Camera.rect` letterbox/pillarbox to `16:9` over solid `#0B0A12` clear color, and apply Surge's `0.04s` (`<= 0.1u`) micro screen pulse strictly as a post-clamp camera visual offset (never mutating arena bounds clamp). Configure UI Toolkit `PanelSettings` with `ScaleWithScreenSize` (`1280x720`, `PanelScreenMatchMode.Expand`) wrapping all HUD/modal UXML inside a centered `1280px x 720px` `#safe-frame-16x9` root.

### Architecture Diagram
```
[Browser Canvas (Any Aspect Ratio)]
  └── Black/Deep-Midnight Clear (#0B0A12)
      ├── [Main Camera Rect (Exact 16:9, ortho=8.4375)] -> Smooth Follow clamped [-9..+9, -7.5625..+7.5625]
      │     ├── Global Light 2D (ambient night floor) + 1 Player Point Light2D (#FFB347 <-> #E63946)
      │     └── 120 Enemies: DefaultMaterial Batch <-> M_SpriteHitFlash Batch (sharedMaterial swap, 0 MPB)
      └── [UIDocument (PanelSettings: ScaleWithScreenSize 1280x720, Expand)]
            └── #safe-frame-16x9 (max/fixed 16:9 ratio centered) -> HUD corners match Camera.rect!
```

### Key Interfaces
- `HitFlashController` (component on `PooledEnemy`): `TriggerFlash(float duration = 0.08f)`, `ResetFlash()` (sets `sharedMaterial = defaultMaterial`).
- `CameraViewportSafeFrame`: updates `Camera.rect` to `16:9` and exposes aspect-match hook cleanly on viewport resize.

### Implementation Guidelines
- **Must** use `spriteRenderer.sharedMaterial` pointing to pre-built shared materials (`DefaultEnemyMaterial`, `M_SpriteHitFlash`) with proper `CBUFFER_START(UnityPerMaterial)` SRP Batcher layout.
- **Must never** use `MaterialPropertyBlock` (breaks SRP Batcher in URP), `renderer.material` (clones material in memory), or `Light2D` components on enemies, projectiles, or XP gems.
- **Must** set all sprite imports (`16x16`–`48x48`) to `Pixels Per Unit = 16`, `FilterMode = Point`, `Compression = None`, and `mipMapEnabled = false` (enforced in `art-bible.md` §8).
- **Must** wrap all runtime UXML views in `#safe-frame-16x9` (`PanelScreenMatchMode.Expand`) and use `RecordRenderGraph` if any custom `ScriptableRenderPass` is ever added post-MVP.

## Alternatives Considered

### Alternative 1: `MaterialPropertyBlock` (`_FlashAmount` per Sprite)
- **Description**: Set a per-instance shader float via `spriteRenderer.SetPropertyBlock`.
- **Pros**: No material swap needed.
- **Cons**: `MaterialPropertyBlock` disqualifies GameObjects from URP SRP Batcher, causing up to 120 draw calls.
- **Rejection Reason**: Directly undermines WebGL 60 FPS draw-call batching.

### Alternative 2: `com.unity.2d.pixel-perfect` (`PixelPerfectCamera`)
- **Description**: Add `PixelPerfectCamera` set to `480x270`.
- **Pros**: Strict texel grid lock.
- **Cons**: Overrides `Camera.rect` and integer-snaps camera position, fighting `LateUpdate` sub-pixel smooth follow during fast diagonal kiting.
- **Rejection Reason**: GDD #2 explicitly chose sub-pixel smooth follow without `PixelPerfectCamera`.

## Consequences

### Positive
- Batches all active sprites cleanly into two SRP batches max (`Normal` + `Flashing`) with crisp pure-white `#FFFFFF` hits and zero allocations.
- Guarantees identical `16:9` alignment between world combat camera and UI HUD corners across every desktop browser aspect ratio.

### Negative
- Requires authoring one tiny custom HLSL hit-flash shader (`~30` lines) instead of toggling `SpriteRenderer.color`.

## Risks
- *Risk:* Enemies outside the single lantern radius becoming invisible without ambient illumination.
  *Mitigation:* Pair the single Player `Point Light2D` with one subtle `Global Light 2D` (`0.25–0.35` night ambient) during scene setup.

## GDD Requirements Addressed

| GDD System | Requirement | How This ADR Addresses It |
|---|---|---|
| `health-shield-and-damage-pipeline.md` | `0.08s` white hit-flash on hit, SRP Batcher safety | Shared `M_SpriteHitFlash` `sharedMaterial` swap |
| `last-breath-surge-system.md` | `1` player `Light2D` `#FFB347 -> #E63946` | Strict `1 Point + 1 Global` Light2D budget |
| `input-and-player-movement.md` | `480x270`, `16 PPU`, `Point` filtering, `16:9` bounds | Orthographic camera `8.4375f` + `Camera.rect` |
| `combat-hud-drafting-and-end-run-ui.md` | `1280x720` UI Toolkit `ScaleWithScreenSize` matching `16:9` safe box | `PanelScreenMatchMode.Expand` + `#safe-frame-16x9` container |

## Performance Implications
- **CPU**: Minimal — 2 static material batches instead of 120 unbatched MPB draw calls.
- **Memory**: `1` tiny shared shader/material asset (`< 10 KB`).
- **Load Time**: Zero runtime shader compilation if material/shader are referenced in build scene.

## Migration Plan
1. Author `HitFlash.shader` + `M_SpriteHitFlash.mat`, configure `Global Light 2D` ambient floor, and lock `art-bible.md` §8 asset import rules before sprite/UI production.

## Validation Criteria
- Visual WebGL/Editor frame capture confirms `#FFFFFF` flash across enemies while Frame Debugger shows SRP Batcher batching and UI corners stay inside `16:9` bounds at ultrawide/tall window ratios.

## Related
- Depends on [ADR-0002](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0002-object-pooling-and-domain-reload.md), [ADR-0003](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0003-core-orchestration-and-event-bus.md)
- Enables [ADR-0005](file:///p:/DuAn1/DuAn1_RLSurvival/docs/architecture/adr-0005-webgl-build-input-and-audio.md), `design/art/art-bible.md` §8
