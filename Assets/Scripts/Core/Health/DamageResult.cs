using System;

namespace LastSpark.Core.Health
{
    /// <summary>
    /// Zero-allocation value payload returned by <see cref="IHealthDamageService.ApplyEnemyDamage"/>
    /// recording the computed damage dealt and whether the hit killed the target (<c>TR-health-002</c>, <c>ADR-0006</c>).
    /// </summary>
    /// <example>
    /// <code>
    /// DamageResult result = healthService.ApplyEnemyDamage(enemy, weaponBaseDamage: 20f, playerDamageBonus: 0.25f);
    /// if (result.ActualDamage &gt; 0)
    /// {
    ///     weaponLedger.Record(weaponId, result.ActualDamage);
    /// }
    /// </code>
    /// </example>
    public readonly struct DamageResult : IEquatable<DamageResult>
    {
        /// <summary>Empty zero-damage result returned when a target is null, dead, pooled, or invulnerable.</summary>
        public static readonly DamageResult Zero = new DamageResult(0, false);

        /// <summary>Actual computed damage applied by this strike (<c>&gt;= 0</c>).</summary>
        public readonly int ActualDamage;

        /// <summary><c>true</c> if this strike reduced the target's HP to zero and marked it dead.</summary>
        public readonly bool Killed;

        /// <summary>
        /// Creates an immutable enemy damage result payload.
        /// </summary>
        /// <param name="actualDamage">Actual computed damage applied (<c>&lt; 0</c> clamped to <c>0</c>).</param>
        /// <param name="killed">Whether this strike killed the target.</param>
        public DamageResult(int actualDamage, bool killed)
        {
            ActualDamage = actualDamage > 0 ? actualDamage : 0;
            Killed = killed;
        }

        /// <inheritdoc />
        public bool Equals(DamageResult other)
        {
            return ActualDamage == other.ActualDamage && Killed == other.Killed;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is DamageResult other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                return (ActualDamage * 397) ^ Killed.GetHashCode();
            }
        }

        /// <summary>Checks value equality between two damage results.</summary>
        public static bool operator ==(DamageResult left, DamageResult right) => left.Equals(right);

        /// <summary>Checks value inequality between two damage results.</summary>
        public static bool operator !=(DamageResult left, DamageResult right) => !left.Equals(right);
    }
}
