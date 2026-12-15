# Unity 6.6 (`6000.6.0f1`) Deprecated APIs — Quick Lookup

> **Do NOT use left column — Always use right column.**
> **Last verified**: 2026-12-02

| Deprecated / Legacy API | Replacement in Unity 6.6 (`6000.6.0f1`) | Category |
|-------------------------|----------------------------------------|----------|
| `Object.GetInstanceID()` / raw `int` ID | `Object.GetEntityId()` / `EntityId` | Core / Editor |
| `Object.FindObjectOfType<T>()` | `Object.FindFirstObjectByType<T>()` or `FindAnyObjectByType<T>()` | Core |
| `Object.FindObjectsOfType<T>()` | `Object.FindObjectsByType<T>(FindObjectsSortMode.None)` | Core |
| `Rigidbody.velocity` | `Rigidbody.linearVelocity` | Physics 3D |
| `Rigidbody2D.velocity` | `Rigidbody2D.linearVelocity` | Physics 2D |
| `ScriptableRenderPass.Execute(...)` | `ScriptableRenderPass.RecordRenderGraph(RenderGraph, ContextContainer)` | URP 17.6 |
| `RenderTargetHandle` | `RTHandle` / `TextureHandle` | URP 17.6 |
| `UnityEngine.Input.GetKey*` | `com.unity.inputsystem` (`InputAction`, `InputActionAsset`) | Input |
| `CinemachineVirtualCamera` (`using Cinemachine;`) | `CinemachineCamera` (`using Unity.Cinemachine;`) | Cinemachine 6.6 |
| `[ServerRpc]` / `[ClientRpc]` (legacy style) | `[Rpc(SendTo.Server)]` / `[Rpc(SendTo.ClientsAndHost)]` | Netcode 6.6 |
| `Resources.Load<T>()` for dynamic content | `com.unity.addressables` or explicit serialized references | Assets |
| `GameObject.SendMessage(...)` | Direct typed method calls, interfaces, or C# `event Action<...>` | Gameplay |
| Legacy `Animation` component | `Animator` + `com.unity.animation.rigging` `6.6.0` | Animation |
| `WWW` / legacy UNet | `UnityWebRequest` / `com.unity.netcode` `6.6.0` | Networking |
| IMGUI (`OnGUI`) for runtime UI | UI Toolkit (`com.unity.ui` `2.0.0`, `UIDocument`) or `uGUI` (`2.6.0`) | UI |
| `SystemBase` (managed ECS default) | Unmanaged `ISystem` + `SystemAPI.Query<...>()` (`com.unity.entities` `6.6.0`) | DOTS |
