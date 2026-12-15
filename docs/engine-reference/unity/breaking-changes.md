# Unity 6.6 (`6000.6.0f1`) Breaking Changes

> **Transition**: Unity 2022 LTS / Unity 6.0 → Unity 6.6 (`6000.6.0f1`)
> **Last verified**: 2026-12-02

---

## HIGH RISK (Silent failures / compile breaks across upgrades)

### 1. `EntityId` Replaces Integer `InstanceID` (Unity 6.4–6.6)
- `Object.GetEntityId()` replaces `Object.GetInstanceID()`.
- No implicit conversion between `EntityId` and `int`.
- Editor APIs (`AssetDatabase`, `EditorUtility.EntityIdToObject`, `GenericBinding.scriptEntityId`) require `EntityId` instead of `int`.
- Check serialized editor tooling that stored integer IDs in dictionaries or undo records.

### 2. URP Render Graph Mandatory (URP 17.6.0)
- `Compatibility Mode` (non-RenderGraph) is deprecated/removed in URP 17.x.
- Custom `ScriptableRenderPass` scripts MUST override `RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)` instead of `Execute(ScriptableRenderContext, ref RenderingData)`.
- `RenderTargetHandle` is replaced by `RTHandle` / RenderGraph `TextureHandle`.

### 3. `Rigidbody.linearVelocity` & `Physics` Properties
- `Rigidbody.velocity` -> `Rigidbody.linearVelocity` (`Rigidbody2D.linearVelocity` for 2D).
- Default PhysX solver iterations increased to 8 (`Physics.defaultSolverIterations = 8`).

### 4. Enter Play Mode Skips Domain Reload by Default
- New Unity 6.6 projects skip Domain Reload when entering Play Mode unless explicitly re-enabled in Project Settings -> Editor.
- Static fields, C# static events, and singleton caches persist between Play Mode runs!
- Always annotate reset methods with `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`.

### 5. Cinemachine `6.6.0` (v3 Architecture)
- Namespace changed from `Cinemachine` to `Unity.Cinemachine`.
- `CinemachineVirtualCamera` replaced by `CinemachineCamera`.
- `CinemachineBasicMultiChannelPerlin` / component pipeline replaced by modular `CinemachineComponentBase` components (`CinemachineFollow`, `CinemachineRotationComposer`).

---

## MEDIUM RISK (Deprecated packages & API signatures)

### 1. Object Lookup APIs
- `Object.FindObjectOfType<T>()` -> `Object.FindFirstObjectByType<T>()` or `FindAnyObjectByType<T>()`
- `Object.FindObjectsOfType<T>()` -> `Object.FindObjectsByType<T>(FindObjectsSortMode.None)`

### 2. Netcode for GameObjects (`com.unity.netcode` `6.6.0`)
- Prefer unified `[Rpc(SendTo.Server)]` / `[Rpc(SendTo.ClientsAndHost)]` over legacy `[ServerRpc]` / `[ClientRpc]`.

### 3. Legacy Render Pipeline & Input
- Built-In Render Pipeline is deprecated; migrate projects to URP (`17.6.0`) or HDRP (`17.6.0`).
- Legacy `UnityEngine.Input` class is deprecated in favor of `com.unity.inputsystem`.

### 4. Entities / DOTS Unified Versioning (`com.unity.entities` `6.6.0`, `com.unity.burst` `2.0.0`)
- Entities package versioning unified with Unity 6.6 (`6.6.0` instead of `1.3.x`), using `SystemAPI.Query<...>()` and unmanaged `ISystem` structs.
