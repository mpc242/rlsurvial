using System;
using System.Collections.Generic;
using LastSpark.Core.State;
using UnityEngine;

namespace LastSpark.Core.Simulation
{
    /// <summary>
    /// Frame tick contract for kinematic enemy steering and spatial hash grid updates
    /// executed before <see cref="Physics2D.SyncTransforms"/> (<c>ADR-0001</c>, <c>ADR-0006</c>).
    /// </summary>
    public interface ISteeringTickable
    {
        /// <summary>Advances kinematic steering and spatial grid partitioning for the current frame.</summary>
        /// <param name="dt">Clamped frame delta time in seconds (<c>[0, 0.05]</c>).</param>
        void TickSteering(float dt);
    }

    /// <summary>
    /// Frame tick contract for combat, auto-weapon overlap queries, and player contact checks
    /// executed immediately after <see cref="Physics2D.SyncTransforms"/> (<c>ADR-0001</c>, <c>ADR-0006</c>).
    /// </summary>
    public interface ICombatTickable
    {
        /// <summary>Advances combat timers, overlap hit queries, and contact damage resolution.</summary>
        /// <param name="dt">Clamped frame delta time in seconds (<c>[0, 0.05]</c>).</param>
        void TickCombat(float dt);
    }

    /// <summary>
    /// Frame tick contract for enemy wave director spawning and boss telegraphs (<c>ADR-0006</c>).
    /// </summary>
    public interface IWaveTickable
    {
        /// <summary>Advances wave pacing, spawn timers, and boss encounter timers.</summary>
        /// <param name="dt">Clamped frame delta time in seconds (<c>[0, 0.05]</c>).</param>
        void TickWave(float dt);
    }

    /// <summary>
    /// Frame tick contract for XP Soul Gem magnet pull and collection checks (<c>ADR-0001</c>, <c>ADR-0006</c>).
    /// </summary>
    public interface IXpTickable
    {
        /// <summary>Advances pure-math XP gem attraction and pickup checks.</summary>
        /// <param name="dt">Clamped frame delta time in seconds (<c>[0, 0.05]</c>).</param>
        void TickXp(float dt);
    }

    /// <summary>
    /// Frame tick contract for Last-Breath Surge state and cooldown timers (<c>ADR-0006</c>).
    /// </summary>
    public interface ISurgeTickable
    {
        /// <summary>Advances active Surge buff and cooldown timers.</summary>
        /// <param name="dt">Clamped frame delta time in seconds (<c>[0, 0.05]</c>).</param>
        void TickSurge(float dt);
    }

    /// <summary>
    /// Single deterministic frame tick driver enforcing the <c>ADR-0001</c> / <c>ADR-0006</c> simulation pipeline:
    /// <c>Steering -&gt; single Physics2D.SyncTransforms() -&gt; Combat/Damage -&gt; Wave -&gt; XP -&gt; Surge</c>,
    /// gated strictly on <see cref="RunStateManager.IsPlaying"/> with a <c>0.05s</c> timestep clamp and zero per-frame allocations.
    /// </summary>
    /// <remarks>
    /// Stores zero mutable static fields so Unity 6.6 skipped Domain Reload Play Mode sessions remain clean.
    /// </remarks>
    /// <example>
    /// <code>
    /// var coordinator = host.AddComponent&lt;SimulationCoordinator&gt;();
    /// coordinator.Configure(runStateManager);
    /// coordinator.RegisterCombat(healthService);
    /// coordinator.StepSimulation(Time.deltaTime);
    /// </code>
    /// </example>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public sealed class SimulationCoordinator : MonoBehaviour
    {
        /// <summary>Maximum allowed per-frame simulation delta time in seconds (<c>0.05s</c>).</summary>
        public const float MaxDeltaTime = 0.05f;

        [Header("Dependencies")]
        [SerializeField]
        private RunStateManager runStateManager;

        private readonly List<ISteeringTickable> steeringTickables = new List<ISteeringTickable>(4);
        private readonly List<ICombatTickable> combatTickables = new List<ICombatTickable>(4);
        private readonly List<IWaveTickable> waveTickables = new List<IWaveTickable>(4);
        private readonly List<IXpTickable> xpTickables = new List<IXpTickable>(4);
        private readonly List<ISurgeTickable> surgeTickables = new List<ISurgeTickable>(4);

        /// <summary>
        /// Optional zero-allocation diagnostic callback invoked immediately after the single
        /// <see cref="Physics2D.SyncTransforms"/> call inside <see cref="StepSimulation(float, bool)"/>.
        /// Cleared automatically in <c>OnDestroy</c>.
        /// </summary>
        public event Action OnAfterSyncTransforms;

        /// <summary>Wired <see cref="RunStateManager"/> gating whether simulation ticks advance.</summary>
        public RunStateManager RunStateManager => runStateManager;

        /// <summary>Number of currently registered steering tickables.</summary>
        public int SteeringTickableCount => steeringTickables.Count;

        /// <summary>Number of currently registered combat tickables.</summary>
        public int CombatTickableCount => combatTickables.Count;

        /// <summary>Number of currently registered wave tickables.</summary>
        public int WaveTickableCount => waveTickables.Count;

        /// <summary>Number of currently registered XP tickables.</summary>
        public int XpTickableCount => xpTickables.Count;

        /// <summary>Number of currently registered Surge tickables.</summary>
        public int SurgeTickableCount => surgeTickables.Count;

        private void Update()
        {
            if (runStateManager == null || !runStateManager.IsPlaying)
            {
                return;
            }

            StepSimulation(Time.deltaTime);
        }

        private void OnDestroy()
        {
            ClearAllRegistrations();
            OnAfterSyncTransforms = null;
        }

        /// <summary>
        /// Wires the <see cref="RunStateManager"/> dependency used to gate active simulation frames.
        /// </summary>
        /// <param name="targetRunStateManager">Authoritative run state manager.</param>
        public void Configure(RunStateManager targetRunStateManager)
        {
            runStateManager = targetRunStateManager;
        }

        /// <summary>
        /// Registers a system implementing one or more tickable interfaces in deterministic order.
        /// Duplicate registrations per stage are ignored.
        /// </summary>
        /// <param name="system">Gameplay system instance to register.</param>
        public void RegisterSystem(object system)
        {
            if (system == null)
            {
                return;
            }

            if (system is ISteeringTickable steering)
            {
                RegisterSteering(steering);
            }

            if (system is ICombatTickable combat)
            {
                RegisterCombat(combat);
            }

            if (system is IWaveTickable wave)
            {
                RegisterWave(wave);
            }

            if (system is IXpTickable xp)
            {
                RegisterXp(xp);
            }

            if (system is ISurgeTickable surge)
            {
                RegisterSurge(surge);
            }
        }

        /// <summary>
        /// Unregisters a system from any tickable stages it implements.
        /// </summary>
        /// <param name="system">Gameplay system instance to unregister.</param>
        public void UnregisterSystem(object system)
        {
            if (system == null)
            {
                return;
            }

            if (system is ISteeringTickable steering)
            {
                UnregisterSteering(steering);
            }

            if (system is ICombatTickable combat)
            {
                UnregisterCombat(combat);
            }

            if (system is IWaveTickable wave)
            {
                UnregisterWave(wave);
            }

            if (system is IXpTickable xp)
            {
                UnregisterXp(xp);
            }

            if (system is ISurgeTickable surge)
            {
                UnregisterSurge(surge);
            }
        }

        /// <summary>Registers an <see cref="ISteeringTickable"/> participant (ignores null or duplicates).</summary>
        /// <param name="tickable">Steering tickable to register.</param>
        public void RegisterSteering(ISteeringTickable tickable) => AddUnique(steeringTickables, tickable);

        /// <summary>Unregisters an <see cref="ISteeringTickable"/> participant.</summary>
        /// <param name="tickable">Steering tickable to remove.</param>
        public void UnregisterSteering(ISteeringTickable tickable) => RemoveIfPresent(steeringTickables, tickable);

        /// <summary>Registers an <see cref="ICombatTickable"/> participant (ignores null or duplicates).</summary>
        /// <param name="tickable">Combat tickable to register.</param>
        public void RegisterCombat(ICombatTickable tickable) => AddUnique(combatTickables, tickable);

        /// <summary>Unregisters an <see cref="ICombatTickable"/> participant.</summary>
        /// <param name="tickable">Combat tickable to remove.</param>
        public void UnregisterCombat(ICombatTickable tickable) => RemoveIfPresent(combatTickables, tickable);

        /// <summary>Registers an <see cref="IWaveTickable"/> participant (ignores null or duplicates).</summary>
        /// <param name="tickable">Wave tickable to register.</param>
        public void RegisterWave(IWaveTickable tickable) => AddUnique(waveTickables, tickable);

        /// <summary>Unregisters an <see cref="IWaveTickable"/> participant.</summary>
        /// <param name="tickable">Wave tickable to remove.</param>
        public void UnregisterWave(IWaveTickable tickable) => RemoveIfPresent(waveTickables, tickable);

        /// <summary>Registers an <see cref="IXpTickable"/> participant (ignores null or duplicates).</summary>
        /// <param name="tickable">XP tickable to register.</param>
        public void RegisterXp(IXpTickable tickable) => AddUnique(xpTickables, tickable);

        /// <summary>Unregisters an <see cref="IXpTickable"/> participant.</summary>
        /// <param name="tickable">XP tickable to remove.</param>
        public void UnregisterXp(IXpTickable tickable) => RemoveIfPresent(xpTickables, tickable);

        /// <summary>Registers an <see cref="ISurgeTickable"/> participant (ignores null or duplicates).</summary>
        /// <param name="tickable">Surge tickable to register.</param>
        public void RegisterSurge(ISurgeTickable tickable) => AddUnique(surgeTickables, tickable);

        /// <summary>Unregisters an <see cref="ISurgeTickable"/> participant.</summary>
        /// <param name="tickable">Surge tickable to remove.</param>
        public void UnregisterSurge(ISurgeTickable tickable) => RemoveIfPresent(surgeTickables, tickable);

        /// <summary>Removes all registered tickables across every stage.</summary>
        public void ClearAllRegistrations()
        {
            steeringTickables.Clear();
            combatTickables.Clear();
            waveTickables.Clear();
            xpTickables.Clear();
            surgeTickables.Clear();
        }

        /// <summary>
        /// Clamps <paramref name="rawDeltaTime"/> to <c>[0f, MaxDeltaTime]</c> (<c>0.05s</c>),
        /// mapping negative, <c>NaN</c>, and infinite inputs to <c>0f</c>.
        /// </summary>
        /// <param name="rawDeltaTime">Unclamped delta time in seconds.</param>
        /// <returns>Sanitized delta time in seconds.</returns>
        public static float ClampDeltaTime(float rawDeltaTime)
        {
            if (float.IsNaN(rawDeltaTime) || float.IsInfinity(rawDeltaTime) || rawDeltaTime <= 0f)
            {
                return 0f;
            }

            return Mathf.Clamp(rawDeltaTime, 0f, MaxDeltaTime);
        }

        /// <summary>
        /// Executes one deterministic simulation frame when <see cref="RunStateManager"/> is active
        /// (<see cref="RunStateManager.IsPlaying"/> == <c>true</c>), allocating zero heap memory.
        /// </summary>
        /// <param name="rawDeltaTime">Raw frame delta time in seconds.</param>
        /// <returns><c>true</c> if the frame stepped; <c>false</c> if skipped due to non-playing state.</returns>
        public bool StepSimulation(float rawDeltaTime)
        {
            return StepSimulation(rawDeltaTime, bypassStateCheck: false);
        }

        /// <summary>
        /// Executes one deterministic simulation frame in strict order:
        /// <c>Steering -&gt; Physics2D.SyncTransforms() -&gt; Combat -&gt; Wave -&gt; XP -&gt; Surge</c>,
        /// with optional <paramref name="bypassStateCheck"/> for isolated harness verification.
        /// </summary>
        /// <param name="rawDeltaTime">Raw frame delta time in seconds.</param>
        /// <param name="bypassStateCheck">If <c>true</c>, steps even when <see cref="RunStateManager"/> is null or paused.</param>
        /// <returns><c>true</c> if the frame stepped; <c>false</c> if gated out by <see cref="RunStateManager.IsPlaying"/>.</returns>
        public bool StepSimulation(float rawDeltaTime, bool bypassStateCheck)
        {
            if (!bypassStateCheck && (runStateManager == null || !runStateManager.IsPlaying))
            {
                return false;
            }

            float dt = ClampDeltaTime(rawDeltaTime);

            // 1. Kinematic enemy steering & spatial hash grid updates.
            for (int i = 0; i < steeringTickables.Count; i++)
            {
                ISteeringTickable tickable = steeringTickables[i];
                if (IsAlive(tickable))
                {
                    tickable.TickSteering(dt);
                }
            }

            // 2. Single Physics2D transform sync per active frame before overlap queries.
            Physics2D.SyncTransforms();
            OnAfterSyncTransforms?.Invoke();

            // 3. Combat overlap queries, damage intake, and enemy contact checks.
            for (int i = 0; i < combatTickables.Count; i++)
            {
                ICombatTickable tickable = combatTickables[i];
                if (IsAlive(tickable))
                {
                    tickable.TickCombat(dt);
                }
            }

            // 4. Wave director -> XP gems -> Last-Breath Surge.
            for (int i = 0; i < waveTickables.Count; i++)
            {
                IWaveTickable tickable = waveTickables[i];
                if (IsAlive(tickable))
                {
                    tickable.TickWave(dt);
                }
            }

            for (int i = 0; i < xpTickables.Count; i++)
            {
                IXpTickable tickable = xpTickables[i];
                if (IsAlive(tickable))
                {
                    tickable.TickXp(dt);
                }
            }

            for (int i = 0; i < surgeTickables.Count; i++)
            {
                ISurgeTickable tickable = surgeTickables[i];
                if (IsAlive(tickable))
                {
                    tickable.TickSurge(dt);
                }
            }

            return true;
        }

        private static void AddUnique<T>(List<T> list, T item) where T : class
        {
            if (item == null || list.Contains(item))
            {
                return;
            }

            list.Add(item);
        }

        private static void RemoveIfPresent<T>(List<T> list, T item) where T : class
        {
            if (item == null)
            {
                return;
            }

            list.Remove(item);
        }

        private static bool IsAlive<T>(T candidate) where T : class
        {
            if (candidate == null)
            {
                return false;
            }

            return !(candidate is UnityEngine.Object unityObject) || unityObject != null;
        }
    }
}
