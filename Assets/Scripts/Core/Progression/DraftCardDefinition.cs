using System;

namespace LastSpark.Core.Progression
{
    /// <summary>
    /// Build slot category for level-up draft options (<c>4</c> weapons, <c>4</c> passives, or Fallback consolation cards).
    /// </summary>
    public enum UpgradeSlotCategory
    {
        /// <summary>Auto-weapon slot (up to 4 equipped weapons, max Lv3 each).</summary>
        Weapon = 0,

        /// <summary>Passive stat slot (up to 4 equipped passives, max Lv3 each).</summary>
        Passive = 1,

        /// <summary>Consolation Fallback card offered when &lt; 3 regular upgrades remain.</summary>
        Fallback = 2
    }

    /// <summary>
    /// Specific reward action executed when a <see cref="DraftCardDefinition"/> is selected.
    /// </summary>
    public enum DraftCardKind
    {
        /// <summary>Unlocks a new weapon or upgrades an owned weapon (+1 level up to Lv3).</summary>
        WeaponUpgrade = 0,

        /// <summary>Unlocks a new passive or upgrades an owned passive (+1 level up to Lv3).</summary>
        PassiveUpgrade = 1,

        /// <summary>Fallback consolation card: <c>Health.ApplyHeal(20)</c>.</summary>
        FallbackHeal = 2,

        /// <summary>Fallback consolation card: <c>AutoWeapon.ApplyFallbackDamageBonus(+0.08f)</c> capped at <c>2.0f</c>.</summary>
        FallbackDamage = 3,

        /// <summary>Alpha #10 gated Fallback card: <c>+15 Essence</c> when <c>RunFeatureFlags.MetaProgressionEnabled</c>.</summary>
        FallbackEssence = 4
    }

    /// <summary>
    /// Zero-allocation immutable definition for a level-up draft or Fallback card (<c>Story 4-2</c>, <c>ADR-0006</c>).
    /// </summary>
    public readonly struct DraftCardDefinition : IEquatable<DraftCardDefinition>
    {
        /// <summary>Default maximum upgrade level for any weapon or passive card.</summary>
        public const int DefaultMaxUpgradeLevel = 3;

        /// <summary>Fallback card identifier for healing 20 HP.</summary>
        public const string FallbackHealId = "fallback_heal_20";

        /// <summary>Fallback card identifier for granting +8% run damage bonus.</summary>
        public const string FallbackDamageId = "fallback_damage_8pct";

        /// <summary>Alpha-gated fallback card identifier for granting +15 Meta Essence.</summary>
        public const string FallbackEssenceId = "fallback_essence_15";

        /// <summary>Unique card or upgrade identifier.</summary>
        public readonly string CardId;

        /// <summary>Player-facing card title.</summary>
        public readonly string Title;

        /// <summary>Player-facing concise description.</summary>
        public readonly string Description;

        /// <summary>Slot category (<c>Weapon</c>, <c>Passive</c>, or <c>Fallback</c>).</summary>
        public readonly UpgradeSlotCategory Category;

        /// <summary>Reward action executed on card selection.</summary>
        public readonly DraftCardKind Kind;

        /// <summary>Current owned level before applying this card (<c>0</c> if unowned).</summary>
        public readonly int CurrentLevel;

        /// <summary>Resulting level after applying this card (<c>1..3</c> for upgrades).</summary>
        public readonly int NextLevel;

        /// <summary>Maximum allowed upgrade level (<c>3</c> for regular upgrades).</summary>
        public readonly int MaxLevel;

        /// <summary>True when the player currently owns this weapon or passive (<c>CurrentLevel &gt; 0</c>).</summary>
        public readonly bool IsOwned;

        /// <summary>True when this card is a Fallback consolation option.</summary>
        public bool IsFallback => Category == UpgradeSlotCategory.Fallback;

        /// <summary>
        /// Initializes an immutable <see cref="DraftCardDefinition"/>.
        /// </summary>
        public DraftCardDefinition(
            string cardId,
            string title,
            string description,
            UpgradeSlotCategory category,
            DraftCardKind kind,
            int currentLevel,
            int nextLevel,
            int maxLevel,
            bool isOwned)
        {
            CardId = cardId;
            Title = title;
            Description = description;
            Category = category;
            Kind = kind;
            CurrentLevel = currentLevel;
            NextLevel = nextLevel;
            MaxLevel = maxLevel;
            IsOwned = isOwned;
        }

        /// <summary>Creates the MVP Fallback card: Heal 20 HP.</summary>
        public static DraftCardDefinition CreateFallbackHeal20() =>
            new DraftCardDefinition(
                FallbackHealId,
                "Heal 20 HP",
                "Restore 20 HP immediately.",
                UpgradeSlotCategory.Fallback,
                DraftCardKind.FallbackHeal,
                currentLevel: 0,
                nextLevel: 0,
                maxLevel: 0,
                isOwned: false);

        /// <summary>Creates the MVP Fallback card: +8% Run Damage.</summary>
        public static DraftCardDefinition CreateFallbackDamageBonus8Pct() =>
            new DraftCardDefinition(
                FallbackDamageId,
                "+8% Run Damage",
                "Increase run weapon damage by +8% (max +200%).",
                UpgradeSlotCategory.Fallback,
                DraftCardKind.FallbackDamage,
                currentLevel: 0,
                nextLevel: 0,
                maxLevel: 0,
                isOwned: false);

        /// <summary>Creates the Alpha-gated Fallback card: +15 Essence.</summary>
        public static DraftCardDefinition CreateFallbackEssence15() =>
            new DraftCardDefinition(
                FallbackEssenceId,
                "+15 Essence",
                "Gain +15 Meta Essence upon run completion.",
                UpgradeSlotCategory.Fallback,
                DraftCardKind.FallbackEssence,
                currentLevel: 0,
                nextLevel: 0,
                maxLevel: 0,
                isOwned: false);

        /// <inheritdoc />
        public bool Equals(DraftCardDefinition other)
        {
            return string.Equals(CardId, other.CardId, StringComparison.Ordinal)
                && Category == other.Category
                && Kind == other.Kind
                && CurrentLevel == other.CurrentLevel
                && NextLevel == other.NextLevel
                && IsOwned == other.IsOwned;
        }

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is DraftCardDefinition other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = CardId != null ? StringComparer.Ordinal.GetHashCode(CardId) : 0;
                hash = (hash * 397) ^ (int)Kind;
                hash = (hash * 397) ^ CurrentLevel;
                hash = (hash * 397) ^ NextLevel;
                return hash;
            }
        }

        /// <summary>Checks structural equality between two draft card definitions.</summary>
        public static bool operator ==(DraftCardDefinition left, DraftCardDefinition right) => left.Equals(right);

        /// <summary>Checks structural inequality between two draft card definitions.</summary>
        public static bool operator !=(DraftCardDefinition left, DraftCardDefinition right) => !left.Equals(right);
    }
}
