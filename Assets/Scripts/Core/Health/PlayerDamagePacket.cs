using System;
using UnityEngine;

namespace LastSpark.Core.Health
{
    /// <summary>
    /// Zero-allocation damage payload submitted to <see cref="IHealthDamageService.TakePlayerDamage"/>.
    /// Carries raw incoming damage, whether the strike is a telegraphed Boss <c>[!]</c> attack,
    /// and an optional Unity 6.6 <see cref="EntityId"/> identifying the attacker without heap allocations.
    /// </summary>
    /// <example>
    /// <code>
    /// var packet = new PlayerDamagePacket(incomingDamage: 90, isTelegraphedBossHit: false);
    /// bool applied = healthService.TakePlayerDamage(packet);
    /// </code>
    /// </example>
    public readonly struct PlayerDamagePacket : IEquatable<PlayerDamagePacket>
    {
        /// <summary>Raw incoming damage prior to armor mitigation, Anti-One-Shot caps, and shield absorption.</summary>
        public readonly int IncomingDamage;

        /// <summary>
        /// Whether this strike is a telegraphed Boss <c>[!]</c> hit (<c>40%</c> MaxHP cap)
        /// instead of a standard/Elite contact hit (<c>25%</c> MaxHP cap).
        /// </summary>
        public readonly bool IsTelegraphedBossHit;

        /// <summary>Optional Unity 6.6 <see cref="EntityId"/> of the damage source (<see cref="EntityId.None"/> if unspecified).</summary>
        public readonly EntityId SourceId;

        /// <summary>
        /// Creates a player damage packet with optional telegraphed Boss flag and unspecified source.
        /// </summary>
        /// <param name="incomingDamage">Raw incoming hit damage.</param>
        /// <param name="isTelegraphedBossHit">Whether this is a telegraphed Boss <c>[!]</c> hit.</param>
        public PlayerDamagePacket(int incomingDamage, bool isTelegraphedBossHit = false)
            : this(incomingDamage, isTelegraphedBossHit, EntityId.None)
        {
        }

        /// <summary>
        /// Creates a player damage packet with an explicit attacker <see cref="EntityId"/>.
        /// </summary>
        /// <param name="incomingDamage">Raw incoming hit damage.</param>
        /// <param name="isTelegraphedBossHit">Whether this is a telegraphed Boss <c>[!]</c> hit.</param>
        /// <param name="sourceId">Unity 6.6 <see cref="EntityId"/> of the attacker.</param>
        public PlayerDamagePacket(int incomingDamage, bool isTelegraphedBossHit, EntityId sourceId)
        {
            IncomingDamage = incomingDamage;
            IsTelegraphedBossHit = isTelegraphedBossHit;
            SourceId = sourceId;
        }

        /// <inheritdoc />
        public bool Equals(PlayerDamagePacket other)
        {
            return IncomingDamage == other.IncomingDamage
                && IsTelegraphedBossHit == other.IsTelegraphedBossHit
                && SourceId == other.SourceId;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is PlayerDamagePacket other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = IncomingDamage;
                hash = (hash * 397) ^ IsTelegraphedBossHit.GetHashCode();
                hash = (hash * 397) ^ SourceId.GetHashCode();
                return hash;
            }
        }

        /// <summary>Checks value equality between two damage packets.</summary>
        public static bool operator ==(PlayerDamagePacket left, PlayerDamagePacket right) => left.Equals(right);

        /// <summary>Checks value inequality between two damage packets.</summary>
        public static bool operator !=(PlayerDamagePacket left, PlayerDamagePacket right) => !left.Equals(right);
    }
}
