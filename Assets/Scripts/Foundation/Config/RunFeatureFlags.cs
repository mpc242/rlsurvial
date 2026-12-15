using UnityEngine;

namespace LastSpark.Foundation.Config
{
    /// <summary>
    /// Immutable-at-runtime feature toggle asset gating MVP vs Vertical Slice vs Alpha progression branches (<c>ADR-0003</c>).
    /// Exposes read-only properties over private serialized fields so Unity 6.6 skipped Domain Reload never retains runtime edits.
    /// </summary>
    [CreateAssetMenu(fileName = "RunFeatureFlags", menuName = "LastSpark/Config/Run Feature Flags")]
    public sealed class RunFeatureFlags : ScriptableObject
    {
        [Header("Vertical Slice & Boss Encounters")]
        [SerializeField]
        private bool isBossModeEnabled;

        [SerializeField]
        private bool pumpkinGhoulEnabled;

        [SerializeField]
        private bool verticalSliceWeaponsEnabled;

        [Header("Alpha Meta-Progression (#10)")]
        [SerializeField]
        private bool metaProgressionEnabled;

        /// <summary>Whether the 8-minute Boss encounter is active in the run.</summary>
        public bool IsBossModeEnabled => isBossModeEnabled;

        /// <summary>Whether Pumpkin Ghoul heavy tank swarmers are enabled.</summary>
        public bool PumpkinGhoulEnabled => pumpkinGhoulEnabled;

        /// <summary>Whether non-MVP Vertical Slice weapons are eligible for drafting.</summary>
        public bool VerticalSliceWeaponsEnabled => verticalSliceWeaponsEnabled;

        /// <summary>Whether Alpha #10 Meta-Progression (e.g., <c>+15 Essence</c> Fallback card) is active.</summary>
        public bool MetaProgressionEnabled => metaProgressionEnabled;

        /// <summary>
        /// Creates a runtime-only <see cref="RunFeatureFlags"/> instance for EditMode/PlayMode tests
        /// without mutating serialized project assets.
        /// </summary>
        public static RunFeatureFlags CreateRuntimeInstance(
            bool bossModeEnabled = false,
            bool pumpkinGhoulEnabled = false,
            bool metaProgressionEnabled = false,
            bool verticalSliceWeaponsEnabled = false)
        {
            RunFeatureFlags flags = CreateInstance<RunFeatureFlags>();
            flags.isBossModeEnabled = bossModeEnabled;
            flags.pumpkinGhoulEnabled = pumpkinGhoulEnabled;
            flags.metaProgressionEnabled = metaProgressionEnabled;
            flags.verticalSliceWeaponsEnabled = verticalSliceWeaponsEnabled;
            return flags;
        }
    }
}
