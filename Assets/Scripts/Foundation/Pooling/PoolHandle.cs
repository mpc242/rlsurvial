using System;
using UnityEngine;

namespace LastSpark.Foundation.Pooling
{
    /// <summary>
    /// Stale-safe handle referencing a specific active checkout of a pooled <see cref="UnityEngine.Object"/>.
    /// Pairs Unity 6.6 <see cref="EntityId"/> (<c>Object.GetEntityId()</c>) with a monotonic <see cref="GenerationId"/>
    /// so double-release and stale-reference release calls are safe no-ops.
    /// </summary>
    /// <example>
    /// <code>
    /// if (poolService.TryAcquire(PoolCategory.Projectile, spawnPos, out PoolHandle handle, out GameObject go))
    /// {
    ///     poolService.Release(handle);
    ///     poolService.Release(handle); // Safe no-op: generation/active guard rejects second release
    /// }
    /// </code>
    /// </example>
    public readonly struct PoolHandle : IEquatable<PoolHandle>
    {
        /// <summary>Sentinel representing an unassigned or invalid handle.</summary>
        public static readonly PoolHandle Invalid = new PoolHandle(EntityId.None, 0u);

        /// <summary>Unity 6.6 <see cref="EntityId"/> obtained via <c>Object.GetEntityId()</c>.</summary>
        public readonly EntityId Id;

        /// <summary>Generation counter captured when the slot was acquired; <c>0</c> denotes invalid.</summary>
        public readonly uint GenerationId;

        /// <summary>Whether this handle carries a valid <see cref="EntityId"/> and non-zero <see cref="GenerationId"/>.</summary>
        public bool IsValid => Id.IsValid() && GenerationId != 0u;

        /// <summary>
        /// Creates a pool handle bound to an <see cref="EntityId"/> and checkout generation.
        /// </summary>
        /// <param name="id">Entity identifier from <c>Object.GetEntityId()</c>.</param>
        /// <param name="generationId">Checkout generation number (non-zero for valid handles).</param>
        public PoolHandle(EntityId id, uint generationId)
        {
            Id = id;
            GenerationId = generationId;
        }

        /// <inheritdoc />
        public bool Equals(PoolHandle other)
        {
            return Id == other.Id && GenerationId == other.GenerationId;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is PoolHandle other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                return (Id.GetHashCode() * 397) ^ (int)GenerationId;
            }
        }

        /// <summary>Checks equality between two <see cref="PoolHandle"/> values.</summary>
        public static bool operator ==(PoolHandle left, PoolHandle right) => left.Equals(right);

        /// <summary>Checks inequality between two <see cref="PoolHandle"/> values.</summary>
        public static bool operator !=(PoolHandle left, PoolHandle right) => !left.Equals(right);

        /// <inheritdoc />
        public override string ToString()
        {
            return $"PoolHandle(Id={Id}, GenerationId={GenerationId})";
        }
    }
}
