using UnityEngine;

namespace LastSpark.Foundation.Pooling
{
    /// <summary>
    /// Data-driven capacity and pre-warm configuration for <see cref="ObjectPoolService"/>.
    /// Defaults enforce the 320-slot PC WebGL ceiling (120 enemies incl. 5 Elite/Boss reserved,
    /// 80 projectiles, 80 XP Soul Gems, and 40 VFX instances at 1.0 pre-warm ratio).
    /// </summary>
    /// <example>
    /// <code>
    /// PoolConfigSO config = PoolConfigSO.CreateDefaultRuntimeInstance();
    /// int regularCap = config.RegularEnemyCap; // 115
    /// int totalPrewarm = config.TotalPrewarmCount; // 320
    /// </code>
    /// </example>
    [CreateAssetMenu(fileName = "PoolConfig", menuName = "Last Spark/Pooling/Pool Config")]
    public sealed class PoolConfigSO : ScriptableObject
    {
        /// <summary>Default maximum concurrent enemies (regular + Elite/Boss).</summary>
        public const int DefaultMaxActiveEnemies = 120;

        /// <summary>Default slots reserved exclusively for Elite and Boss spawns.</summary>
        public const int DefaultEliteReservedSlots = 5;

        /// <summary>Default maximum concurrent pooled projectiles.</summary>
        public const int DefaultMaxActiveProjectiles = 80;

        /// <summary>Default maximum concurrent pooled XP Soul Gems.</summary>
        public const int DefaultMaxActiveGems = 80;

        /// <summary>Default maximum concurrent pooled VFX / damage text instances.</summary>
        public const int DefaultMaxActiveVfx = 40;

        /// <summary>Default maximum XP stored per merged XP Soul Gem.</summary>
        public const int DefaultMaxGemXpCap = 9999;

        /// <summary>Default pre-warm ratio (1.0 = 100% pre-warmed before combat starts).</summary>
        public const float DefaultPrewarmRatio = 1.0f;

        [SerializeField, Min(1)]
        private int maxActiveEnemies = DefaultMaxActiveEnemies;

        [SerializeField, Min(0)]
        private int eliteReservedSlots = DefaultEliteReservedSlots;

        [SerializeField, Min(1)]
        private int maxActiveProjectiles = DefaultMaxActiveProjectiles;

        [SerializeField, Min(1)]
        private int maxActiveGems = DefaultMaxActiveGems;

        [SerializeField, Min(1)]
        private int maxActiveVfx = DefaultMaxActiveVfx;

        [SerializeField, Min(1)]
        private int maxGemXpCap = DefaultMaxGemXpCap;

        [SerializeField, Range(0f, 1f)]
        private float prewarmRatio = DefaultPrewarmRatio;

        /// <summary>Maximum simultaneous enemies (regular + Elite/Boss).</summary>
        public int MaxActiveEnemies => maxActiveEnemies;

        /// <summary>Slots reserved exclusively for Elite and Boss spawns.</summary>
        public int EliteReservedSlots => eliteReservedSlots;

        /// <summary>Maximum simultaneous regular enemies (<c>max(0, MaxActiveEnemies - EliteReservedSlots)</c>).</summary>
        public int RegularEnemyCap => Mathf.Max(0, maxActiveEnemies - eliteReservedSlots);

        /// <summary>Maximum simultaneous pooled projectiles.</summary>
        public int MaxActiveProjectiles => maxActiveProjectiles;

        /// <summary>Maximum simultaneous pooled XP Soul Gems.</summary>
        public int MaxActiveGems => maxActiveGems;

        /// <summary>Maximum simultaneous pooled VFX / damage text instances.</summary>
        public int MaxActiveVfx => maxActiveVfx;

        /// <summary>Maximum XP value stored by a single merged XP Soul Gem.</summary>
        public int MaxGemXpCap => maxGemXpCap;

        /// <summary>Pre-warm ratio in <c>[0, 1]</c>.</summary>
        public float PrewarmRatio => prewarmRatio;

        /// <summary>Number of enemy instances to pre-warm at arena load.</summary>
        public int PrewarmEnemyCount => Mathf.Max(0, Mathf.RoundToInt(maxActiveEnemies * Mathf.Clamp01(prewarmRatio)));

        /// <summary>Number of projectile instances to pre-warm at arena load.</summary>
        public int PrewarmProjectileCount => Mathf.Max(0, Mathf.RoundToInt(maxActiveProjectiles * Mathf.Clamp01(prewarmRatio)));

        /// <summary>Number of XP Soul Gem instances to pre-warm at arena load.</summary>
        public int PrewarmGemCount => Mathf.Max(0, Mathf.RoundToInt(maxActiveGems * Mathf.Clamp01(prewarmRatio)));

        /// <summary>Number of VFX / damage text instances to pre-warm at arena load.</summary>
        public int PrewarmVfxCount => Mathf.Max(0, Mathf.RoundToInt(maxActiveVfx * Mathf.Clamp01(prewarmRatio)));

        /// <summary>Configured total pool capacity ceiling across all four categories.</summary>
        public int TotalPoolCeiling => maxActiveEnemies + maxActiveProjectiles + maxActiveGems + maxActiveVfx;

        /// <summary>Total number of instances pre-warmed across all four categories.</summary>
        public int TotalPrewarmCount =>
            PrewarmEnemyCount + PrewarmProjectileCount + PrewarmGemCount + PrewarmVfxCount;

        /// <summary>
        /// Creates an in-memory <see cref="PoolConfigSO"/> initialized with the standard 320-slot defaults.
        /// Caller owns the returned asset and should destroy it when no longer needed.
        /// </summary>
        /// <returns>A newly created <see cref="PoolConfigSO"/> with default values.</returns>
        public static PoolConfigSO CreateDefaultRuntimeInstance()
        {
            return CreateRuntimeInstance(
                DefaultMaxActiveEnemies,
                DefaultEliteReservedSlots,
                DefaultMaxActiveProjectiles,
                DefaultMaxActiveGems,
                DefaultMaxActiveVfx,
                DefaultPrewarmRatio);
        }

        /// <summary>
        /// Creates an in-memory <see cref="PoolConfigSO"/> with explicit slot capacities for tests or custom setups.
        /// Caller owns the returned asset and should destroy it when no longer needed.
        /// </summary>
        /// <param name="enemies">Total enemy pool capacity.</param>
        /// <param name="eliteReserved">Reserved Elite/Boss enemy slots.</param>
        /// <param name="projectiles">Projectile pool capacity.</param>
        /// <param name="gems">XP Soul Gem pool capacity.</param>
        /// <param name="vfx">VFX / damage text pool capacity.</param>
        /// <param name="ratio">Pre-warm ratio clamped to <c>[0, 1]</c>.</param>
        /// <returns>A validated <see cref="PoolConfigSO"/> instance.</returns>
        public static PoolConfigSO CreateRuntimeInstance(
            int enemies,
            int eliteReserved,
            int projectiles,
            int gems,
            int vfx,
            float ratio)
        {
            return CreateRuntimeInstance(enemies, eliteReserved, projectiles, gems, vfx, ratio, DefaultMaxGemXpCap);
        }

        /// <summary>
        /// Creates an in-memory <see cref="PoolConfigSO"/> with explicit slot capacities and gem XP merge cap.
        /// Caller owns the returned asset and should destroy it when no longer needed.
        /// </summary>
        /// <param name="enemies">Total enemy pool capacity.</param>
        /// <param name="eliteReserved">Reserved Elite/Boss enemy slots.</param>
        /// <param name="projectiles">Projectile pool capacity.</param>
        /// <param name="gems">XP Soul Gem pool capacity.</param>
        /// <param name="vfx">VFX / damage text pool capacity.</param>
        /// <param name="ratio">Pre-warm ratio clamped to <c>[0, 1]</c>.</param>
        /// <param name="gemXpCap">Maximum XP value per merged XP Soul Gem.</param>
        /// <returns>A validated <see cref="PoolConfigSO"/> instance.</returns>
        public static PoolConfigSO CreateRuntimeInstance(
            int enemies,
            int eliteReserved,
            int projectiles,
            int gems,
            int vfx,
            float ratio,
            int gemXpCap)
        {
            PoolConfigSO instance = CreateInstance<PoolConfigSO>();
            instance.maxActiveEnemies = Mathf.Max(1, enemies);
            instance.eliteReservedSlots = Mathf.Clamp(eliteReserved, 0, instance.maxActiveEnemies);
            instance.maxActiveProjectiles = Mathf.Max(1, projectiles);
            instance.maxActiveGems = Mathf.Max(1, gems);
            instance.maxActiveVfx = Mathf.Max(1, vfx);
            instance.prewarmRatio = Mathf.Clamp01(ratio);
            instance.maxGemXpCap = Mathf.Max(1, gemXpCap);
            return instance;
        }

        private void OnValidate()
        {
            maxActiveEnemies = Mathf.Max(1, maxActiveEnemies);
            eliteReservedSlots = Mathf.Clamp(eliteReservedSlots, 0, maxActiveEnemies);
            maxActiveProjectiles = Mathf.Max(1, maxActiveProjectiles);
            maxActiveGems = Mathf.Max(1, maxActiveGems);
            maxActiveVfx = Mathf.Max(1, maxActiveVfx);
            prewarmRatio = Mathf.Clamp01(prewarmRatio);
            maxGemXpCap = Mathf.Max(1, maxGemXpCap);
        }
    }
}
