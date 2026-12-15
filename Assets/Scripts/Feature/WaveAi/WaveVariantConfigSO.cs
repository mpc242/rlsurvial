using UnityEngine;

namespace LastSpark.Feature.WaveAi
{
    /// <summary>
    /// Immutable per-run wave flavor preset (<c>Standard Night</c>, <c>Bat Swarm</c>, <c>Bone Legion</c>)
    /// plus optional mid-run <c>10s</c> Swarm Rush weighting (<c>Story 7-1</c>, <c>TR-wave-ai-001</c>).
    /// Never modifies runtime serialized fields so Unity 6.6 skipped Domain Reload stays clean.
    /// </summary>
    [CreateAssetMenu(fileName = "WaveVariantConfigSO", menuName = "LastSpark/Feature/Wave Variant Config")]
    public sealed class WaveVariantConfigSO : ScriptableObject
    {
        /// <summary>Canonical preset ID for Standard Night wave mix.</summary>
        public const string StandardNightId = "standard_night";

        /// <summary>Canonical preset ID for Bat Swarm wave mix.</summary>
        public const string BatSwarmId = "bat_swarm";

        /// <summary>Canonical preset ID for Bone Legion wave mix.</summary>
        public const string BoneLegionId = "bone_legion";

        [Header("Identity")]
        [SerializeField]
        private string variantId = StandardNightId;

        [SerializeField]
        private string displayName = "Standard Night";

        [Header("Archetype Weights")]
        [SerializeField, Range(0f, 1f)]
        private float earlyBatShare = 0.45f;

        [SerializeField, Range(0f, 1f)]
        private float latePumpkinGhoulShare = 0.22f;

        [Header("Random Swarm Rush")]
        [SerializeField]
        private bool swarmRushEnabled = true;

        [SerializeField, Min(1f)]
        private float swarmRushDurationSeconds = 10f;

        [SerializeField, Min(1f)]
        private float swarmRushRateMultiplier = 1.35f;

        /// <summary>Unique preset identifier.</summary>
        public string VariantId => string.IsNullOrEmpty(variantId) ? StandardNightId : variantId;

        /// <summary>Display name of the wave variant.</summary>
        public string DisplayName => string.IsNullOrEmpty(displayName) ? VariantId : displayName;

        /// <summary>Fraction of early Phase 1-2 spawns assigned to fast Bats (<c>[0, 1]</c>).</summary>
        public float EarlyBatShare => Mathf.Clamp01(earlyBatShare);

        /// <summary>Fraction of Phase 3-4 spawns assigned to Pumpkin Ghouls when enabled (<c>[0, 1]</c>).</summary>
        public float LatePumpkinGhoulShare => Mathf.Clamp01(latePumpkinGhoulShare);

        /// <summary>Whether this preset triggers a 10s Swarm Rush once mid-run.</summary>
        public bool SwarmRushEnabled => swarmRushEnabled;

        /// <summary>Duration of the mid-run Swarm Rush burst in seconds (<c>10s</c>).</summary>
        public float SwarmRushDurationSeconds => Mathf.Max(1f, swarmRushDurationSeconds);

        /// <summary>Spawn speed multiplier during an active Swarm Rush (<c>1.35x</c>).</summary>
        public float SwarmRushRateMultiplier => Mathf.Max(1f, swarmRushRateMultiplier);

        /// <summary>Creates the runtime fallback <c>Standard Night</c> preset.</summary>
        public static WaveVariantConfigSO CreateStandardNightFallback()
        {
            WaveVariantConfigSO preset = CreateInstance<WaveVariantConfigSO>();
            preset.variantId = StandardNightId;
            preset.displayName = "Standard Night";
            preset.earlyBatShare = 0.45f;
            preset.latePumpkinGhoulShare = 0.22f;
            preset.swarmRushEnabled = true;
            preset.swarmRushDurationSeconds = 10f;
            preset.swarmRushRateMultiplier = 1.35f;
            return preset;
        }

        /// <summary>Creates the runtime fallback <c>Bat Swarm</c> preset.</summary>
        public static WaveVariantConfigSO CreateBatSwarmFallback()
        {
            WaveVariantConfigSO preset = CreateInstance<WaveVariantConfigSO>();
            preset.variantId = BatSwarmId;
            preset.displayName = "Bat Swarm";
            preset.earlyBatShare = 0.72f;
            preset.latePumpkinGhoulShare = 0.15f;
            preset.swarmRushEnabled = true;
            preset.swarmRushDurationSeconds = 10f;
            preset.swarmRushRateMultiplier = 1.45f;
            return preset;
        }

        /// <summary>Creates the runtime fallback <c>Bone Legion</c> preset.</summary>
        public static WaveVariantConfigSO CreateBoneLegionFallback()
        {
            WaveVariantConfigSO preset = CreateInstance<WaveVariantConfigSO>();
            preset.variantId = BoneLegionId;
            preset.displayName = "Bone Legion";
            preset.earlyBatShare = 0.25f;
            preset.latePumpkinGhoulShare = 0.35f;
            preset.swarmRushEnabled = true;
            preset.swarmRushDurationSeconds = 10f;
            preset.swarmRushRateMultiplier = 1.30f;
            return preset;
        }
    }
}
