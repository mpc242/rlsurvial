using System.Collections.Generic;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Core.Lifecycle
{
    /// <summary>
    /// Optional participant interface for Core/Feature services that reset runtime state
    /// during <see cref="RunLifecycleController.ResetRun"/> without creating circular dependencies.
    /// </summary>
    public interface IRunLifecycleResettable
    {
        /// <summary>
        /// Resets runtime-only run state (counters, timers, active queues) for a fresh or restarted run.
        /// Implementations must never mutate <see cref="ScriptableObject"/> config assets.
        /// </summary>
        void OnRunReset();
    }

    /// <summary>
    /// Single-authority orchestrator for run teardown and reset sequencing (<c>ResetRun</c> / <c>ReleaseAll</c>).
    /// Ensures <see cref="ObjectPoolService.ReleaseAll"/> drains every active pooled entity across categories
    /// before resetting registered runtime consumers and broadcasting <see cref="GameEventBus.RaiseRunReset"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// var lifecycle = host.AddComponent&lt;RunLifecycleController&gt;();
    /// lifecycle.Configure(poolService);
    /// lifecycle.ResetRun(); // Releases all active pooled objects -> resets resettables -> raises OnRunReset
    /// </code>
    /// </example>
    public sealed class RunLifecycleController : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField]
        private ObjectPoolService poolService;

        private readonly List<IRunLifecycleResettable> resettables = new List<IRunLifecycleResettable>(8);
        private int runResetCount;

        /// <summary>Wired <see cref="ObjectPoolService"/> instance managed by this controller.</summary>
        public ObjectPoolService PoolService => poolService;

        /// <summary>Number of times <see cref="ResetRun"/> has completed on this controller instance.</summary>
        public int RunResetCount => runResetCount;

        private void OnDestroy()
        {
            resettables.Clear();
        }

        /// <summary>
        /// Programmatically wires the <see cref="ObjectPoolService"/> dependency for tests or scene bootstrappers.
        /// </summary>
        /// <param name="targetPoolService">The arena <see cref="ObjectPoolService"/> instance.</param>
        public void Configure(ObjectPoolService targetPoolService)
        {
            poolService = targetPoolService;
        }

        /// <summary>
        /// Registers a runtime system to be reset during <see cref="ResetRun"/>.
        /// Duplicate registrations are ignored.
        /// </summary>
        /// <param name="resettable">Participant implementing <see cref="IRunLifecycleResettable"/>.</param>
        public void RegisterResettable(IRunLifecycleResettable resettable)
        {
            if (resettable == null || resettables.Contains(resettable))
            {
                return;
            }

            resettables.Add(resettable);
        }

        /// <summary>
        /// Unregisters a previously registered <see cref="IRunLifecycleResettable"/> participant.
        /// </summary>
        /// <param name="resettable">Participant to remove.</param>
        public void UnregisterResettable(IRunLifecycleResettable resettable)
        {
            if (resettable == null)
            {
                return;
            }

            resettables.Remove(resettable);
        }

        /// <summary>
        /// Releases all active pooled instances across all categories via <see cref="ObjectPoolService.ReleaseAll"/>.
        /// Safe to call even if <see cref="PoolService"/> is unassigned or uninitialized.
        /// </summary>
        public void ReleaseAll()
        {
            if (poolService != null)
            {
                poolService.ReleaseAll();
            }
        }

        /// <summary>
        /// Executes the centralized run reset sequence:
        /// (1) <see cref="ReleaseAll"/> across all pools,
        /// (2) notifies registered <see cref="IRunLifecycleResettable"/> runtime systems,
        /// (3) increments <see cref="RunResetCount"/> and invokes <see cref="GameEventBus.RaiseRunReset"/>.
        /// </summary>
        public void ResetRun()
        {
            ReleaseAll();

            for (int i = 0; i < resettables.Count; i++)
            {
                IRunLifecycleResettable resettable = resettables[i];
                if (resettable == null || (resettable is Object unityObject && unityObject == null))
                {
                    continue;
                }

                resettable.OnRunReset();
            }

            runResetCount++;
            GameEventBus.RaiseRunReset();
        }
    }
}
