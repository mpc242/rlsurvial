using UnityEngine;

namespace LastSpark.Feature.Surge
{
    /// <summary>
    /// Immutable-at-runtime configuration for Last-Breath Surge activation thresholds,
    /// <c>1.5s</c> shield, <c>5.0s</c> overload modifiers, comeback kill-heal caps, and
    /// <c>25.0s</c> base / <c>12.0s</c> floor cooldown
    /// (<c>Stories 5-1 &amp; 5-2</c>, <c>TR-surge-001</c>, <c>TR-surge-002</c>, <c>ADR-0006</c>).
    /// Stores tuning in <c>[SerializeField] private</c> fields with read-only properties so
    /// Unity 6.6 skipped Domain Reload never persists runtime edits.
    /// </summary>
    [CreateAssetMenu(fileName = "SurgeConfigSO", menuName = "LastSpark/Feature/Surge Config")]
    public sealed class SurgeConfigSO : ScriptableObject
    {
        /// <summary>Default low-HP ratio threshold below which Surge triggers (<c>0.30</c> = <c>30%</c> MaxHP).</summary>
        public const float DefaultLowHpThresholdRatio = 0.30f;

        /// <summary>Default invulnerability shield duration granted at Surge activation in seconds (<c>1.5s</c>).</summary>
        public const float DefaultShieldDuration = 1.5f;

        /// <summary>Default total Surge overload duration in seconds (<c>5.0s</c>).</summary>
        public const float DefaultOverloadDuration = 5.0f;

        /// <summary>Default base post-Surge cooldown duration in seconds (<c>25.0s</c>).</summary>
        public const float DefaultBaseCooldownDuration = 25.0f;

        /// <summary>Default additive weapon damage bonus while Surge is active (<c>+50%</c>).</summary>
        public const float DefaultSurgeDamageBonus = 0.50f;

        /// <summary>Default additive attack speed bonus while Surge is active (<c>+50%</c>).</summary>
        public const float DefaultSurgeAttackSpeedBonus = 0.50f;

        /// <summary>Default additive movement speed bonus while Surge is active (<c>+15%</c>).</summary>
        public const float DefaultSurgeMoveSpeedBonus = 0.15f;

        /// <summary>Default Elite/Boss comeback heal fraction of <c>MaxHp</c> (<c>0.25</c> = <c>25%</c>).</summary>
        public const float DefaultEliteHealRatio = 0.25f;

        /// <summary>Default maximum number of Elite/Boss comeback heals allowed per Surge activation (<c>1</c>).</summary>
        public const int DefaultMaxEliteHealsPerSurge = 1;

        /// <summary>Default flat HP restored per regular enemy kill during Active Surge (<c>+1 HP</c>).</summary>
        public const int DefaultRegularHealPerKill = 1;

        /// <summary>Default maximum cumulative regular-kill HP restored per Surge activation (<c>+10 HP</c>).</summary>
        public const int DefaultRegularHealCapPerSurge = 10;

        /// <summary>Default meta Surge cooldown reduction fraction (<c>0.0</c>).</summary>
        public const float DefaultMetaCooldownReduction = 0.0f;

        /// <summary>Minimum allowed cooldown floor in seconds (<c>12.0s</c>).</summary>
        public const float MinCooldownFloor = 12.0f;

        /// <summary>Maximum allowed base cooldown ceiling in seconds (<c>40.0s</c>).</summary>
        public const float MaxCooldownCeiling = 40.0f;

        [Header("Trigger & Durations")]
        [SerializeField]
        [Range(0.10f, 0.50f)]
        private float lowHpThresholdRatio = DefaultLowHpThresholdRatio;

        [SerializeField]
        [Range(0.5f, 3.0f)]
        private float shieldDuration = DefaultShieldDuration;

        [SerializeField]
        [Range(2.0f, 10.0f)]
        private float overloadDuration = DefaultOverloadDuration;

        [SerializeField]
        [Range(15.0f, 40.0f)]
        private float baseCooldownDuration = DefaultBaseCooldownDuration;

        [Header("Overload Stat Modifiers")]
        [SerializeField]
        [Range(0.0f, 2.0f)]
        private float surgeDamageBonus = DefaultSurgeDamageBonus;

        [SerializeField]
        [Range(0.0f, 2.0f)]
        private float surgeAttackSpeedBonus = DefaultSurgeAttackSpeedBonus;

        [SerializeField]
        [Range(0.0f, 1.0f)]
        private float surgeMoveSpeedBonus = DefaultSurgeMoveSpeedBonus;

        [Header("Comeback Healing & Meta Cooldown")]
        [SerializeField]
        [Range(0.15f, 0.35f)]
        private float eliteHealRatio = DefaultEliteHealRatio;

        [SerializeField]
        [Range(1, 3)]
        private int maxEliteHealsPerSurge = DefaultMaxEliteHealsPerSurge;

        [SerializeField]
        [Range(1, 5)]
        private int regularHealPerKill = DefaultRegularHealPerKill;

        [SerializeField]
        [Range(5, 15)]
        private int regularHealCapPerSurge = DefaultRegularHealCapPerSurge;

        [SerializeField]
        [Range(0.0f, 1.0f)]
        private float metaCooldownReduction = DefaultMetaCooldownReduction;

        /// <summary>Strict upper HP fraction threshold (<c>0 &lt; hp/maxHp &lt; LowHpThresholdRatio</c>, default <c>0.30f</c>).</summary>
        public float LowHpThresholdRatio => SanitizeClamped(lowHpThresholdRatio, 0.10f, 0.50f, DefaultLowHpThresholdRatio);

        /// <summary>Duration of the initial Surge invulnerability shield in seconds (default <c>1.5f</c>).</summary>
        public float ShieldDuration => SanitizeClamped(shieldDuration, 0.1f, OverloadDuration, DefaultShieldDuration);

        /// <summary>Total duration of the Surge overload window in seconds (default <c>5.0f</c>).</summary>
        public float OverloadDuration => SanitizeClamped(overloadDuration, 0.5f, 15.0f, DefaultOverloadDuration);

        /// <summary>Base cooldown duration in seconds entered after Overload finishes (default <c>25.0f</c>).</summary>
        public float BaseCooldownDuration => SanitizeClamped(baseCooldownDuration, MinCooldownFloor, MaxCooldownCeiling, DefaultBaseCooldownDuration);

        /// <summary>Additive damage bonus granted during Active Surge (default <c>0.50f</c>).</summary>
        public float SurgeDamageBonus => SanitizeMin(surgeDamageBonus, 0f, DefaultSurgeDamageBonus);

        /// <summary>Additive attack speed bonus granted during Active Surge (default <c>0.50f</c>).</summary>
        public float SurgeAttackSpeedBonus => SanitizeMin(surgeAttackSpeedBonus, 0f, DefaultSurgeAttackSpeedBonus);

        /// <summary>Additive movement speed bonus granted during Active Surge (default <c>0.15f</c>).</summary>
        public float SurgeMoveSpeedBonus => SanitizeMin(surgeMoveSpeedBonus, 0f, DefaultSurgeMoveSpeedBonus);

        /// <summary>Elite/Boss comeback heal fraction of <c>MaxHp</c> (default <c>0.25f</c>).</summary>
        public float EliteHealRatio => SanitizeClamped(eliteHealRatio, 0.15f, 0.35f, DefaultEliteHealRatio);

        /// <summary>Maximum number of Elite/Boss comeback heals permitted per Surge activation (default <c>1</c>).</summary>
        public int MaxEliteHealsPerSurge => Mathf.Clamp(maxEliteHealsPerSurge, 1, 3);

        /// <summary>Flat HP healed per regular enemy kill during Active Surge (default <c>1</c>).</summary>
        public int RegularHealPerKill => Mathf.Clamp(regularHealPerKill, 1, 5);

        /// <summary>Maximum cumulative regular-kill HP healed per Surge activation (default <c>10</c>).</summary>
        public int RegularHealCapPerSurge => Mathf.Clamp(regularHealCapPerSurge, 5, 15);

        /// <summary>Default meta Surge cooldown reduction fraction in <c>[0, 1]</c> (default <c>0.0f</c>).</summary>
        public float MetaCooldownReduction => SanitizeCooldownReduction(metaCooldownReduction);

        /// <summary>
        /// Computes <c>effective_surge_cooldown = Mathf.Max(MinCooldownFloor, BaseCooldownDuration * (1f - reduction))</c>
        /// using a sanitized reduction fraction in <c>[0, 1]</c>.
        /// </summary>
        /// <param name="cooldownReduction">Fractional cooldown reduction (sanitized to <c>[0, 1]</c>).</param>
        /// <returns>Effective cooldown duration in seconds, clamped to at least <see cref="MinCooldownFloor"/> (<c>12.0s</c>).</returns>
        public float ComputeEffectiveCooldown(float cooldownReduction)
        {
            float sanitizedReduction = SanitizeCooldownReduction(cooldownReduction);
            float scaledCooldown = BaseCooldownDuration * (1f - sanitizedReduction);
            return Mathf.Max(MinCooldownFloor, scaledCooldown);
        }

        /// <summary>
        /// Sanitizes a fractional cooldown reduction into <c>[0, 1]</c>, falling back to <c>0.0f</c> on <c>NaN</c> or <c>Infinity</c>.
        /// </summary>
        /// <param name="reduction">Raw cooldown reduction fraction.</param>
        /// <returns>Sanitized fraction in <c>[0, 1]</c>.</returns>
        public static float SanitizeCooldownReduction(float reduction)
        {
            return SanitizeClamped(reduction, 0f, 1f, DefaultMetaCooldownReduction);
        }

        /// <summary>
        /// Creates a runtime-only <see cref="SurgeConfigSO"/> populated with GDD default values
        /// for Editor-less fallback and automated tests without mutating project assets.
        /// </summary>
        public static SurgeConfigSO CreateRuntimeFallback()
        {
            return CreateInstance<SurgeConfigSO>();
        }

        private static float SanitizeClamped(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return Mathf.Clamp(fallback, min, max);
            }

            return Mathf.Clamp(value, min, max);
        }

        private static float SanitizeMin(float value, float min, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return Mathf.Max(min, fallback);
            }

            return Mathf.Max(min, value);
        }
    }
}
