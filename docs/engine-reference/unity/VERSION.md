# Unity Engine Version Reference

| Field | Value |
|-------|-------|
| **Engine Version** | Unity 6.6 (`6000.6.0f1`) |
| **Installed at pin time** | `6000.6.0f1` (`C:/Program Files/Unity/Hub/Editor/6000.6.0f1/Editor/Unity.exe`) |
| **Documentation URL** | https://docs.unity3d.com/6000.6/Documentation/Manual/ |
| **Scripting Runtime** | .NET Standard 2.1 / C# 9.0+ (CoreCLR experimental preview optional) |
| **Last verified** | 2026-12-02 |

---

## Knowledge Gap Warning

LLM training data often predates Unity 6.4–6.6 (`6000.4`–`6000.6`). Always consult this reference (`VERSION.md`, `PLUGINS.md`, `breaking-changes.md`, `deprecated-apis.md`, `current-best-practices.md`) and installed packages under `C:\Program Files\Unity\Hub\Editor\6000.6.0f1\Editor\Data\Resources\PackageManager\BuiltInPackages` rather than assuming Unity 2022 LTS / Unity 6.0 defaults.

---

## Verified Built-In Packages (Unity `6000.6.0f1`)

| Package | Pinned / Bundled Version | Notes |
|---------|--------------------------|-------|
| `com.unity.render-pipelines.universal` | `17.6.0` | Default URP 17.6 with mandatory RenderGraph (`RecordRenderGraph`) |
| `com.unity.render-pipelines.high-definition` | `17.6.0` | HDRP 17.6 |
| `com.unity.shadergraph` | `17.6.0` | Node-based shader authoring |
| `com.unity.visualeffectgraph` | `17.6.0` | GPU VFX Graph |
| `com.unity.test-framework` | `1.8.0` | NUnit 3 / EditMode & PlayMode CLI runner |
| `com.unity.entities` | `6.6.0` | Unity DOTS Entities (unified 6.6 versioning) |
| `com.unity.entities.graphics` | `6.6.0` | DOTS BatchRendererGroup rendering |
| `com.unity.physics` | `6.6.0` | DOTS stateless physics |
| `com.unity.burst` | `2.0.0` | Burst 2.0 HPC# compiler |
| `com.unity.collections` | `6.6.0` | Native/Unsafe collections |
| `com.unity.mathematics` | `1.4.0` | SIMD math types (`float3`, `quaternion`, `math`) |
| `com.unity.cinemachine` | `6.6.0` | Cinemachine camera system (`CinemachineCamera`) |
| `com.unity.netcode` | `6.6.0` | Netcode for GameObjects (`[Rpc(SendTo.*)]`) |
| `com.unity.multiplayer.playmode` | `3.0.0` | Multi-instance editor playmode testing |
| `com.unity.animation.rigging` | `6.6.0` | Procedural & IK rigging |
| `com.unity.timeline` | `6.6.0` | Cutscene / sequencer tracks |
| `com.unity.ui` | `2.0.0` | Runtime/Editor UI Toolkit |
| `com.unity.ui.builder` | `2.0.0` | Visual UXML/USS editor |
| `com.unity.ui.test-framework` | `6.6.0` | UI Toolkit automated UI testing |
| `com.unity.ugui` | `2.6.0` | Canvas/uGUI UI package |
| `com.unity.textmeshpro` | `5.0.0` | TextMeshPro |
| `com.unity.project-auditor` | `2.0.0` | Static code/asset/settings analyzer built into Unity 6.6 |
| `com.unity.sentis` | `2.2.0` | On-device neural network inference |

---

## Key Highlights of Unity 6.6 (`6000.6.0f1`)

1. **`EntityId` Replaces Raw Integer `InstanceID`**: `Object.GetEntityId()` replaces `GetInstanceID()`; `AssetDatabase` and `GenericBinding.scriptEntityId` use `EntityId` without implicit `int` conversion (see `breaking-changes.md`).
2. **URP Render Graph Mandatory**: `Compatibility Mode` (non-RenderGraph) in URP 17.x is removed/deprecated; all custom `ScriptableRenderPass` scripts MUST implement `RecordRenderGraph(RenderGraph, ContextContainer)`.
3. **Built-In Render Pipeline Deprecated**: URP (`com.unity.render-pipelines.universal`) is the default recommended pipeline across 2D, 3D, mobile, and desktop targets.
4. **Domain Reload Skipped by Default on New Projects**: Enter Play Mode Options skip full domain reloads by default; static state requires `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`.
5. **Unified 6.6 Package Versioning & Built-in Project Auditor 2.0**: Major subsystems (`entities`, `cinemachine`, `netcode`, `physics`, `animation.rigging`, `timeline`) align cleanly on `6.6.0`.

---

## CLI Paths & Verification Notes

- **Editor Executable**: `C:/Program Files/Unity/Hub/Editor/6000.6.0f1/Editor/Unity.exe`
- **Smoke Compile Check**: `"Unity.exe" -batchmode -quit -projectPath . -logFile -` (exit 0 clean, 1 on `error CS...`)
- **Automated Tests**: `"Unity.exe" -batchmode -runTests -projectPath . -testPlatform EditMode -testResults test-results/editmode.xml` (verify `Packages/manifest.json` contains `com.unity.test-framework`, otherwise `-runTests` hangs)
- **Version Query**: `& "C:/Program Files/Unity/Hub/Editor/6000.6.0f1/Editor/Unity.exe" -version` -> `6000.6.0f1`

---

## Change History from Unity 2022 LTS / Unity 6.0 → 6.6

| Area | Old (2022 / 6.0) | Unity 6.6 (`6000.6.0f1`) | Status |
|------|------------------|--------------------------|--------|
| Render Pipeline | Built-in or URP Compatibility Mode | URP 17.6 + mandatory RenderGraph | **BREAKING** |
| Object IDs | `int GetInstanceID()` | `EntityId GetEntityId()` (no implicit `int`) | **BREAKING** |
| Physics Velocity | `rb.velocity` | `rb.linearVelocity` | **BREAKING** |
| Object Lookup | `FindObjectOfType<T>()` | `FindFirstObjectByType<T>()` / `FindAnyObjectByType<T>()` | **DEPRECATED** |
| Cinemachine | `CinemachineVirtualCamera` (2.x) | `CinemachineCamera` (3.x / `6.6.0`) | **BREAKING** |
| Netcode RPC | `[ServerRpc]` / `[ClientRpc]` | `[Rpc(SendTo.Server)]` / `[Rpc(SendTo.ClientsAndHost)]` | Preferred |
| Play Mode Init | Full Domain Reload on | Enter Play Mode fast path (skip domain reload) | Changed Default |
