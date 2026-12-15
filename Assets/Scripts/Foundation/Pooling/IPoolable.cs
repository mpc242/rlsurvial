namespace LastSpark.Foundation.Pooling
{
    /// <summary>
    /// Lifecycle contract implemented by pooled runtime components managed by <see cref="ObjectPoolService"/>.
    /// Ensures deterministic state reset on both acquire and release with generation tracking.
    /// </summary>
    /// <example>
    /// <code>
    /// public sealed class PooledProjectile : MonoBehaviour, IPoolable
    /// {
    ///     public uint GenerationId { get; private set; }
    ///     public bool IsPooled { get; private set; } = true;
    ///     public void OnAcquire() { GenerationId++; IsPooled = false; }
    ///     public void OnRelease() { IsPooled = true; }
    /// }
    /// </code>
    /// </example>
    public interface IPoolable
    {
        /// <summary>Monotonically incremented counter bumped on every <see cref="OnAcquire"/> transition.</summary>
        uint GenerationId { get; }

        /// <summary>Whether this instance is currently inactive inside its pool.</summary>
        bool IsPooled { get; }

        /// <summary>
        /// Resets runtime state, enables active presentation/collision components, and increments <see cref="GenerationId"/>
        /// when the instance is checked out from the pool.
        /// </summary>
        void OnAcquire();

        /// <summary>
        /// Synchronously clears transient combat/visual/physics state (velocity, flash material, trails, colliders)
        /// and marks the instance as pooled before deactivation.
        /// </summary>
        void OnRelease();
    }
}
