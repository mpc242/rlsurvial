using UnityEngine;

namespace LastSpark.Feature.Combat
{
    /// <summary>
    /// Archetype identifier for the 4 passive items defined in
    /// <c>design/gdd/auto-weapon-and-synergy-combat.md</c>.
    /// </summary>
    public enum PassiveKind
    {
        /// <summary>Movement speed bonus passive (<c>quickstep_boots</c>: +8%/+16%/+24%).</summary>
        QuickstepBoots = 0,

        /// <summary>XP pickup radius bonus passive (<c>soul_magnet</c>: +25%/+50%/+75%).</summary>
        SoulMagnet = 1,

        /// <summary>Damage &amp; attack speed bonus passive (<c>ignite_core</c>: +12%/24%/36% DMG, +10%/20%/30% AS).</summary>
        IgniteCore = 2,

        /// <summary>Max HP &amp; flat armor passive (<c>blood_ember</c>: +15%/30%/45% HP, +2/4/6 Armor).</summary>
        BloodEmber = 3,

        /// <summary>Custom data-driven passive variant for extensible catalogs/tests.</summary>
        Custom = 4
    }

    /// <summary>
    /// Immutable-at-runtime passive item schema defining Lv1..Lv3 stat modifiers across
    /// Movement, Magnet, Damage, Attack Speed, Max HP, and Flat Armor
    /// (<c>Story 6-1</c>, <c>TR-combat-001</c>, <c>ADR-0006</c>).
    /// Stores all tuning values in <c>[SerializeField] private</c> fields with read-only
    /// properties so Unity 6.6 skipped Domain Reload never leaks runtime edits.
    /// </summary>
    [CreateAssetMenu(fileName = "PassiveConfigSO", menuName = "LastSpark/Feature/Passive Config")]
    public sealed class PassiveConfigSO : ScriptableObject
    {
        /// <summary>Canonical passive identifier for Quickstep Boots (<c>quickstep_boots</c>).</summary>
        public const string QuickstepBootsId = "quickstep_boots";

        /// <summary>Canonical passive identifier for Soul Magnet (<c>soul_magnet</c>).</summary>
        public const string SoulMagnetId = "soul_magnet";

        /// <summary>Canonical passive identifier for Ignite Core (<c>ignite_core</c>).</summary>
        public const string IgniteCoreId = "ignite_core";

        /// <summary>Canonical passive identifier for Blood Ember (<c>blood_ember</c>).</summary>
        public const string BloodEmberId = "blood_ember";

        /// <summary>Default maximum passive upgrade level (<c>3</c>).</summary>
        public const int DefaultMaxLevel = 3;

        [Header("Identity & Gating")]
        [SerializeField]
        private string passiveId = IgniteCoreId;

        [SerializeField]
        private string displayName = "Ignite Core";

        [SerializeField]
        private PassiveKind passiveKind = PassiveKind.IgniteCore;

        [SerializeField]
        private bool isVerticalSlice;

        [SerializeField]
        [Range(1, DefaultMaxLevel)]
        private int maxLevel = DefaultMaxLevel;

        [Header("Damage & Attack Speed Bonuses (Lv1 / Lv2 / Lv3)")]
        [SerializeField]
        [Min(0.0f)]
        private float damageBonusLv1;

        [SerializeField]
        [Min(0.0f)]
        private float damageBonusLv2;

        [SerializeField]
        [Min(0.0f)]
        private float damageBonusLv3;

        [SerializeField]
        [Min(0.0f)]
        private float attackSpeedBonusLv1;

        [SerializeField]
        [Min(0.0f)]
        private float attackSpeedBonusLv2;

        [SerializeField]
        [Min(0.0f)]
        private float attackSpeedBonusLv3;

        [Header("Movement & Magnet Bonuses (Lv1 / Lv2 / Lv3)")]
        [SerializeField]
        [Min(0.0f)]
        private float moveSpeedBonusLv1;

        [SerializeField]
        [Min(0.0f)]
        private float moveSpeedBonusLv2;

        [SerializeField]
        [Min(0.0f)]
        private float moveSpeedBonusLv3;

        [SerializeField]
        [Min(0.0f)]
        private float magnetBonusLv1;

        [SerializeField]
        [Min(0.0f)]
        private float magnetBonusLv2;

        [SerializeField]
        [Min(0.0f)]
        private float magnetBonusLv3;

        [Header("Health & Armor Bonuses (Lv1 / Lv2 / Lv3)")]
        [SerializeField]
        [Min(0.0f)]
        private float maxHpBonusLv1;

        [SerializeField]
        [Min(0.0f)]
        private float maxHpBonusLv2;

        [SerializeField]
        [Min(0.0f)]
        private float maxHpBonusLv3;

        [SerializeField]
        [Min(0)]
        private int flatArmorLv1;

        [SerializeField]
        [Min(0)]
        private int flatArmorLv2;

        [SerializeField]
        [Min(0)]
        private int flatArmorLv3;

        [Header("Draft Card Descriptions")]
        [SerializeField]
        private string level1Description = "Passive Lv1";

        [SerializeField]
        private string level2Description = "Passive Lv2";

        [SerializeField]
        private string level3Description = "Passive Lv3";

        /// <summary>Unique passive catalog identifier (e.g., <c>ignite_core</c>).</summary>
        public string PassiveId => string.IsNullOrEmpty(passiveId) ? IgniteCoreId : passiveId;

        /// <summary>Player-facing display title for draft cards and HUD tooltips.</summary>
        public string DisplayName => string.IsNullOrEmpty(displayName) ? PassiveId : displayName;

        /// <summary>Passive stat category.</summary>
        public PassiveKind PassiveKind => passiveKind;

        /// <summary>True when this passive requires <c>RunFeatureFlags.VerticalSliceWeaponsEnabled</c>.</summary>
        public bool IsVerticalSlice => isVerticalSlice;

        /// <summary>Maximum upgrade level for this passive (clamped to <c>[1, 3]</c>).</summary>
        public int MaxLevel => Mathf.Clamp(maxLevel, 1, DefaultMaxLevel);

        /// <summary>Returns the additive player damage bonus at <paramref name="level"/> (<c>0</c> if unowned).</summary>
        public float GetDamageBonus(int level) => SelectFloatTier(level, damageBonusLv1, damageBonusLv2, damageBonusLv3);

        /// <summary>Returns the additive attack speed bonus at <paramref name="level"/> (<c>0</c> if unowned).</summary>
        public float GetAttackSpeedBonus(int level) => SelectFloatTier(level, attackSpeedBonusLv1, attackSpeedBonusLv2, attackSpeedBonusLv3);

        /// <summary>Returns the additive movement speed bonus at <paramref name="level"/> (<c>0</c> if unowned).</summary>
        public float GetMoveSpeedBonus(int level) => SelectFloatTier(level, moveSpeedBonusLv1, moveSpeedBonusLv2, moveSpeedBonusLv3);

        /// <summary>Returns the additive XP magnet radius bonus at <paramref name="level"/> (<c>0</c> if unowned).</summary>
        public float GetMagnetBonus(int level) => SelectFloatTier(level, magnetBonusLv1, magnetBonusLv2, magnetBonusLv3);

        /// <summary>Returns the additive MaxHP bonus fraction at <paramref name="level"/> (<c>0</c> if unowned).</summary>
        public float GetMaxHpBonus(int level) => SelectFloatTier(level, maxHpBonusLv1, maxHpBonusLv2, maxHpBonusLv3);

        /// <summary>Returns the flat armor bonus at <paramref name="level"/> (<c>0</c> if unowned).</summary>
        public int GetFlatArmor(int level)
        {
            if (level <= 0)
            {
                return 0;
            }

            int clamped = Mathf.Min(level, MaxLevel);
            if (clamped == 1)
            {
                return Mathf.Max(0, flatArmorLv1);
            }

            if (clamped == 2)
            {
                return Mathf.Max(0, flatArmorLv2);
            }

            return Mathf.Max(0, flatArmorLv3);
        }

        /// <summary>
        /// Returns the pre-authored description string for <paramref name="level"/> (<c>1..3</c>)
        /// without allocating runtime strings.
        /// </summary>
        public string GetDescriptionForLevel(int level)
        {
            int clamped = Mathf.Clamp(level, 1, MaxLevel);
            if (clamped == 1)
            {
                return level1Description ?? string.Empty;
            }

            if (clamped == 2)
            {
                return level2Description ?? string.Empty;
            }

            return level3Description ?? string.Empty;
        }

        /// <summary>
        /// Creates a runtime-only <see cref="PassiveConfigSO"/> for automated tests and runtime fallbacks
        /// without mutating serialized project assets.
        /// </summary>
        public static PassiveConfigSO CreateRuntimeFallback(
            string id = IgniteCoreId,
            string title = "Ignite Core",
            PassiveKind kind = PassiveKind.IgniteCore,
            bool verticalSlice = false,
            int maxUpgradeLevel = DefaultMaxLevel,
            float dmgLv1 = 0f,
            float dmgLv2 = 0f,
            float dmgLv3 = 0f,
            float asLv1 = 0f,
            float asLv2 = 0f,
            float asLv3 = 0f,
            float moveLv1 = 0f,
            float moveLv2 = 0f,
            float moveLv3 = 0f,
            float magnetLv1 = 0f,
            float magnetLv2 = 0f,
            float magnetLv3 = 0f,
            float hpLv1 = 0f,
            float hpLv2 = 0f,
            float hpLv3 = 0f,
            int armorLv1 = 0,
            int armorLv2 = 0,
            int armorLv3 = 0,
            string lv1Desc = null,
            string lv2Desc = null,
            string lv3Desc = null)
        {
            PassiveConfigSO config = CreateInstance<PassiveConfigSO>();
            config.passiveId = string.IsNullOrEmpty(id) ? IgniteCoreId : id;
            config.displayName = string.IsNullOrEmpty(title) ? config.passiveId : title;
            config.passiveKind = kind;
            config.isVerticalSlice = verticalSlice;
            config.maxLevel = Mathf.Clamp(maxUpgradeLevel, 1, DefaultMaxLevel);

            config.damageBonusLv1 = SanitizeNonNegative(dmgLv1);
            config.damageBonusLv2 = SanitizeNonNegative(dmgLv2);
            config.damageBonusLv3 = SanitizeNonNegative(dmgLv3);

            config.attackSpeedBonusLv1 = SanitizeNonNegative(asLv1);
            config.attackSpeedBonusLv2 = SanitizeNonNegative(asLv2);
            config.attackSpeedBonusLv3 = SanitizeNonNegative(asLv3);

            config.moveSpeedBonusLv1 = SanitizeNonNegative(moveLv1);
            config.moveSpeedBonusLv2 = SanitizeNonNegative(moveLv2);
            config.moveSpeedBonusLv3 = SanitizeNonNegative(moveLv3);

            config.magnetBonusLv1 = SanitizeNonNegative(magnetLv1);
            config.magnetBonusLv2 = SanitizeNonNegative(magnetLv2);
            config.magnetBonusLv3 = SanitizeNonNegative(magnetLv3);

            config.maxHpBonusLv1 = SanitizeNonNegative(hpLv1);
            config.maxHpBonusLv2 = SanitizeNonNegative(hpLv2);
            config.maxHpBonusLv3 = SanitizeNonNegative(hpLv3);

            config.flatArmorLv1 = Mathf.Max(0, armorLv1);
            config.flatArmorLv2 = Mathf.Max(0, armorLv2);
            config.flatArmorLv3 = Mathf.Max(0, armorLv3);

            config.level1Description = lv1Desc ?? "Passive Lv1";
            config.level2Description = lv2Desc ?? "Passive Lv2";
            config.level3Description = lv3Desc ?? "Passive Lv3";
            return config;
        }

        /// <summary>Creates the runtime fallback config for <c>Quickstep Boots</c> (<c>+8%/+16%/+24%</c> move speed).</summary>
        public static PassiveConfigSO CreateQuickstepBootsFallback() =>
            CreateRuntimeFallback(
                id: QuickstepBootsId,
                title: "Quickstep Boots",
                kind: PassiveKind.QuickstepBoots,
                moveLv1: 0.08f,
                moveLv2: 0.16f,
                moveLv3: 0.24f,
                lv1Desc: "+8% Move Speed.",
                lv2Desc: "+16% Move Speed.",
                lv3Desc: "+24% Move Speed.");

        /// <summary>Creates the runtime fallback config for <c>Soul Magnet</c> (<c>+25%/+50%/+75%</c> magnet radius).</summary>
        public static PassiveConfigSO CreateSoulMagnetFallback() =>
            CreateRuntimeFallback(
                id: SoulMagnetId,
                title: "Soul Magnet",
                kind: PassiveKind.SoulMagnet,
                magnetLv1: 0.25f,
                magnetLv2: 0.50f,
                magnetLv3: 0.75f,
                lv1Desc: "+25% XP Pickup Radius.",
                lv2Desc: "+50% XP Pickup Radius.",
                lv3Desc: "+75% XP Pickup Radius.");

        /// <summary>Creates the runtime fallback config for <c>Ignite Core</c> (<c>+12%/+24%/+36%</c> DMG, <c>+10%/+20%/+30%</c> AS).</summary>
        public static PassiveConfigSO CreateIgniteCoreFallback() =>
            CreateRuntimeFallback(
                id: IgniteCoreId,
                title: "Ignite Core",
                kind: PassiveKind.IgniteCore,
                dmgLv1: 0.12f,
                dmgLv2: 0.24f,
                dmgLv3: 0.36f,
                asLv1: 0.10f,
                asLv2: 0.20f,
                asLv3: 0.30f,
                lv1Desc: "+12% Damage, +10% Attack Speed.",
                lv2Desc: "+24% Damage, +20% Attack Speed.",
                lv3Desc: "+36% Damage, +30% Attack Speed.");

        /// <summary>Creates the runtime fallback config for <c>Blood Ember</c> (<c>+15%/+30%/+45%</c> Max HP, <c>+2/+4/+6</c> Armor).</summary>
        public static PassiveConfigSO CreateBloodEmberFallback() =>
            CreateRuntimeFallback(
                id: BloodEmberId,
                title: "Blood Ember",
                kind: PassiveKind.BloodEmber,
                hpLv1: 0.15f,
                hpLv2: 0.30f,
                hpLv3: 0.45f,
                armorLv1: 2,
                armorLv2: 4,
                armorLv3: 6,
                lv1Desc: "+15% Max HP, +2 Armor.",
                lv2Desc: "+30% Max HP, +4 Armor.",
                lv3Desc: "+45% Max HP, +6 Armor.");

        private float SelectFloatTier(int level, float lv1, float lv2, float lv3)
        {
            if (level <= 0)
            {
                return 0f;
            }

            int clamped = Mathf.Min(level, MaxLevel);
            if (clamped == 1)
            {
                return SanitizeNonNegative(lv1);
            }

            if (clamped == 2)
            {
                return SanitizeNonNegative(lv2);
            }

            return SanitizeNonNegative(lv3);
        }

        private static float SanitizeNonNegative(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
            {
                return 0f;
            }

            return value;
        }
    }
}
