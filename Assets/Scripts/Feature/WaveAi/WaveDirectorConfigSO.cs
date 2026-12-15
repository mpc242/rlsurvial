using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Feature.WaveAi
{
    /// <summary>
    /// Immutable runtime tuning asset governing the 8-minute (<c>480s</c>) wave curve,
    /// <c>scaled_enemy_hp</c>, corner-safe <c>valid_spawn_pos</c>, Elite schedule (<c>1:30 / 3:00 / 5:00</c>),
    /// and Boss encounter (<c>8:00</c>) (<c>Story 7-1</c>, <c>TR-wave-ai-001</c>, <c>TR-wave-ai-002</c>,
    /// <c>ADR-0002</c>, <c>ADR-0003</c>).
    /// Stores all fields <c>[SerializeField] private</c> with read-only properties so Unity 6.6 skipped
    /// Domain Reloads never persist runtime mutations.
    /// </summary>
    [CreateAssetMenu(fileName = "WaveDirectorConfigSO", menuName = "LastSpark/Feature/Wave Director Config")]
    public sealed class WaveDirectorConfigSO : ScriptableObject
    {
        /// <summary>Default wave spawn interval at 0:00 in seconds (<c>1.6s</c>).</summary>
        public const float DefaultBaseSpawnInterval = 1.6f;

        /// <summary>Default exponential wave acceleration factor per minute (<c>0.22</c>).</summary>
        public const float DefaultSpawnAccelRate = 0.22f;

        /// <summary>Default minimum wave spawn interval floor in seconds (<c>0.28s</c>).</summary>
        public const float DefaultMinSpawnInterval = 0.28f;

        /// <summary>Default Boss active spawn interval multiplier (<c>2.5x</c>).</summary>
        public const float DefaultBossSpawnDampener = 2.5f;

        /// <summary>Default per-minute enemy HP growth fraction (<c>+14%/min = 0.14f</c>).</summary>
        public const float DefaultHpGrowthPerMinute = 0.14f;

        /// <summary>Default minimum spawn ring radius around camera/player (<c>17.5u</c>).</summary>
        public const float DefaultSpawnRingMinRadius = 17.5f;

        /// <summary>Default maximum spawn ring radius around camera/player (<c>19.5u</c>).</summary>
        public const float DefaultSpawnRingMaxRadius = 19.5f;

        /// <summary>Minimum allowed spawn distance from player when camping arena corners (<c>12.0u</c>).</summary>
        public const float DefaultMinSafeSpawnDistance = 12.0f;

        /// <summary>Inward margin inside <c>48x32</c> arena walls for valid spawns (<c>1.0u</c>).</summary>
        public const float DefaultArenaMargin = 1.0f;

        /// <summary>Default run survival duration in seconds (<c>480s = 8:00</c>).</summary>
        public const float DefaultRunTargetDurationSeconds = 480f;

        /// <summary>Default 4-enemy opener timestamp in seconds (<c>2.0s = 0:02</c>).</summary>
        public const float DefaultOpenerTimeSeconds = 2.0f;

        /// <summary>Default opener minimum spawn ring radius (<c>13.0u</c>).</summary>
        public const float DefaultOpenerMinRadius = 13.0f;

        /// <summary>Default opener maximum spawn ring radius (<c>15.0u</c>).</summary>
        public const float DefaultOpenerMaxRadius = 15.0f;

        /// <summary>Default scheduled Elite milestone #1 (<c>90s = 1:30</c>).</summary>
        public const float DefaultElite1TimeSeconds = 90f;

        /// <summary>Default scheduled Elite milestone #2 (<c>180s = 3:00</c>).</summary>
        public const float DefaultElite2TimeSeconds = 180f;

        /// <summary>Default scheduled Elite milestone #3 (<c>300s = 5:00</c>).</summary>
        public const float DefaultElite3TimeSeconds = 300f;

        /// <summary>Default Pumpkin Ghoul unlock time in seconds (<c>210s = 3:30</c>).</summary>
        public const float DefaultPumpkinGhoulStartSeconds = 210f;

        /// <summary>Default base HP for Bat swarmer (<c>18</c>).</summary>
        public const float DefaultBatBaseHp = 18f;

        /// <summary>Default base HP for Skeleton chaser (<c>38</c>).</summary>
        public const float DefaultSkeletonBaseHp = 38f;

        /// <summary>Default base HP for Pumpkin Ghoul tank (<c>95</c>).</summary>
        public const float DefaultPumpkinGhoulBaseHp = 95f;

        /// <summary>Default base HP for Elite mini-boss (<c>320</c>).</summary>
        public const float DefaultEliteBaseHp = 320f;

        /// <summary>Default base HP for Boss Lord of Shadows (<c>3200</c>).</summary>
        public const float DefaultBossBaseHp = 3200f;

        [Header("Spawn Pacing Curve")]
        [SerializeField, Min(0.1f)]
        private float baseSpawnInterval = DefaultBaseSpawnInterval;

        [SerializeField, Min(0f)]
        private float spawnAccelRate = DefaultSpawnAccelRate;

        [SerializeField, Min(0.05f)]
        private float minSpawnInterval = DefaultMinSpawnInterval;

        [SerializeField, Min(1f)]
        private float bossSpawnDampener = DefaultBossSpawnDampener;

        [SerializeField, Min(0f)]
        private float hpGrowthPerMinute = DefaultHpGrowthPerMinute;

        [Header("Corner-Safe Spawn Ring")]
        [SerializeField, Min(1f)]
        private float spawnRingMinRadius = DefaultSpawnRingMinRadius;

        [SerializeField, Min(1f)]
        private float spawnRingMaxRadius = DefaultSpawnRingMaxRadius;

        [SerializeField, Min(1f)]
        private float minSafeSpawnDistance = DefaultMinSafeSpawnDistance;

        [SerializeField, Min(0f)]
        private float arenaMargin = DefaultArenaMargin;

        [Header("Timeline Milestones (Seconds)")]
        [SerializeField, Min(10f)]
        private float runTargetDurationSeconds = DefaultRunTargetDurationSeconds;

        [SerializeField, Min(0f)]
        private float openerTimeSeconds = DefaultOpenerTimeSeconds;

        [SerializeField, Min(1f)]
        private float elite1TimeSeconds = DefaultElite1TimeSeconds;

        [SerializeField, Min(1f)]
        private float elite2TimeSeconds = DefaultElite2TimeSeconds;

        [SerializeField, Min(1f)]
        private float elite3TimeSeconds = DefaultElite3TimeSeconds;

        [SerializeField, Min(0f)]
        private float pumpkinGhoulStartSeconds = DefaultPumpkinGhoulStartSeconds;

        [Header("Archetype Configs (Optional — Runtime Fallback Used When Unassigned)")]
        [SerializeField]
        private EnemyConfigSO batConfig;

        [SerializeField]
        private EnemyConfigSO skeletonConfig;

        [SerializeField]
        private EnemyConfigSO pumpkinGhoulConfig;

        [SerializeField]
        private EnemyConfigSO eliteConfig;

        [SerializeField]
        private EnemyConfigSO bossConfig;

        [Header("Shadow Hazard & Projectile Presentation")]
        [SerializeField]
        private Sprite shadowOrbSprite;

        [SerializeField]
        private Material shadowOrbMaterial;

        /// <summary>Base wave spawn interval at 0:00 in seconds (<c>1.6s</c>).</summary>
        public float BaseSpawnInterval => Mathf.Max(0.1f, baseSpawnInterval);

        /// <summary>Exponential wave acceleration rate per minute (<c>0.22</c>).</summary>
        public float SpawnAccelRate => Mathf.Max(0f, spawnAccelRate);

        /// <summary>Minimum wave spawn interval clamp floor (<c>0.28s</c>).</summary>
        public float MinSpawnInterval => Mathf.Max(0.05f, minSpawnInterval);

        /// <summary>Multiplier applied to regular wave interval during active Boss (<c>2.5x</c>).</summary>
        public float BossSpawnDampener => Mathf.Max(1f, bossSpawnDampener);

        /// <summary>Additive per-minute HP growth fraction (<c>0.14</c>).</summary>
        public float HpGrowthPerMinute => Mathf.Max(0f, hpGrowthPerMinute);

        /// <summary>Minimum spawn ring radius around player (<c>17.5u</c>).</summary>
        public float SpawnRingMinRadius => Mathf.Max(1f, spawnRingMinRadius);

        /// <summary>Maximum spawn ring radius around player (<c>19.5u</c>).</summary>
        public float SpawnRingMaxRadius => Mathf.Max(SpawnRingMinRadius, spawnRingMaxRadius);

        /// <summary>Minimum allowed corner-safe distance to player (<c>12.0u</c>).</summary>
        public float MinSafeSpawnDistance => Mathf.Max(1f, minSafeSpawnDistance);

        /// <summary>Inward margin inside arena perimeter (<c>1.0u</c>).</summary>
        public float ArenaMargin => Mathf.Max(0f, arenaMargin);

        /// <summary>Run survival duration &amp; Boss summon time (<c>480s</c>).</summary>
        public float RunTargetDurationSeconds => Mathf.Max(10f, runTargetDurationSeconds);

        /// <summary>Opener wave time in seconds (<c>2.0s</c>).</summary>
        public float OpenerTimeSeconds => Mathf.Max(0f, openerTimeSeconds);

        /// <summary>Elite #1 milestone time in seconds (<c>90s</c>).</summary>
        public float Elite1TimeSeconds => Mathf.Max(1f, elite1TimeSeconds);

        /// <summary>Elite #2 milestone time in seconds (<c>180s</c>).</summary>
        public float Elite2TimeSeconds => Mathf.Max(1f, elite2TimeSeconds);

        /// <summary>Elite #3 milestone time in seconds (<c>300s</c>).</summary>
        public float Elite3TimeSeconds => Mathf.Max(1f, elite3TimeSeconds);

        /// <summary>Phase 3 Pumpkin Ghoul unlock time in seconds (<c>210s</c>).</summary>
        public float PumpkinGhoulStartSeconds => Mathf.Max(0f, pumpkinGhoulStartSeconds);

        /// <summary>Assigned Bat config (or null for runtime fallback).</summary>
        public EnemyConfigSO BatConfig => batConfig;

        /// <summary>Assigned Skeleton config (or null for runtime fallback).</summary>
        public EnemyConfigSO SkeletonConfig => skeletonConfig;

        /// <summary>Assigned Pumpkin Ghoul config (or null for runtime fallback).</summary>
        public EnemyConfigSO PumpkinGhoulConfig => pumpkinGhoulConfig;

        /// <summary>Assigned Elite config (or null for runtime fallback).</summary>
        public EnemyConfigSO EliteConfig => eliteConfig;

        /// <summary>Assigned Boss config (or null for runtime fallback).</summary>
        public EnemyConfigSO BossConfig => bossConfig;

        /// <summary>Optional sprite for enemy/boss Shadow Orbs (runtime pixel orb fallback used if null).</summary>
        public Sprite ShadowOrbSprite => shadowOrbSprite;

        /// <summary>Optional shared material for Shadow Orbs.</summary>
        public Material ShadowOrbMaterial => shadowOrbMaterial;

        /// <summary>
        /// Creates a runtime-only <see cref="WaveDirectorConfigSO"/> initialized with GDD defaults
        /// for headless EditMode/PlayMode tests.
        /// </summary>
        public static WaveDirectorConfigSO CreateRuntimeDefault(float targetDurationSeconds = DefaultRunTargetDurationSeconds)
        {
            WaveDirectorConfigSO cfg = CreateInstance<WaveDirectorConfigSO>();
            cfg.runTargetDurationSeconds = Mathf.Max(10f, targetDurationSeconds);
            return cfg;
        }
    }
}
