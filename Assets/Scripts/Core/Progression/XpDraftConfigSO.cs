using UnityEngine;

namespace LastSpark.Core.Progression
{
    /// <summary>
    /// Immutable-at-runtime configuration for XP Soul Gem magnet attraction, pull speed,
    /// 2-tier sprites (&lt; 10 vs &gt;= 10 XP), and the run XP level curve (<c>ADR-0003</c>, <c>ADR-0006</c>).
    /// Uses private serialized fields with read-only accessors so skipped Domain Reload never retains runtime edits.
    /// </summary>
    [CreateAssetMenu(fileName = "XpDraftConfigSO", menuName = "LastSpark/Progression/XP Draft Config")]
    public sealed class XpDraftConfigSO : ScriptableObject
    {
        /// <summary>Default base pickup radius in world units (<c>2.5</c>u).</summary>
        public const float DefaultBasePickupRadius = 2.5f;

        /// <summary>Hard ceiling for effective pickup radius in world units (<c>6.5</c>u).</summary>
        public const float DefaultMaxPickupRadius = 6.5f;

        /// <summary>Default initial pull speed once a gem locks onto the player (<c>8.0</c> u/s).</summary>
        public const float DefaultGemBasePullSpeed = 8.0f;

        /// <summary>Default gem magnet acceleration per second (<c>28.0</c> u/s²).</summary>
        public const float DefaultGemPullAccel = 28.0f;

        /// <summary>Default maximum gem pull speed (<c>22.0</c> u/s, twice max player speed).</summary>
        public const float DefaultGemMaxPullSpeed = 22.0f;

        /// <summary>Distance threshold in world units within which an attracted gem is collected (<c>0.4</c>u).</summary>
        public const float DefaultGemCollectRadius = 0.4f;

        /// <summary>Default XP required for Level 1 -&gt; Level 2 (<c>10</c>).</summary>
        public const int DefaultBaseXpReq = 10;

        /// <summary>Default linear XP increment per level (<c>8</c>).</summary>
        public const int DefaultLinearXpStep = 8;

        /// <summary>Default exponential curve coefficient (<c>2.0</c>).</summary>
        public const float DefaultCurveXpCoeff = 2.0f;

        [Header("Magnet & Pull Tuning")]
        [SerializeField]
        [Range(1.5f, 4.0f)]
        private float basePickupRadius = DefaultBasePickupRadius;

        [SerializeField]
        [Range(2.5f, 8.0f)]
        private float maxPickupRadius = DefaultMaxPickupRadius;

        [SerializeField]
        [Range(6.0f, 10.0f)]
        private float gemBasePullSpeed = DefaultGemBasePullSpeed;

        [SerializeField]
        [Range(15.0f, 40.0f)]
        private float gemPullAccel = DefaultGemPullAccel;

        [SerializeField]
        private float gemMaxPullSpeed = DefaultGemMaxPullSpeed;

        [SerializeField]
        private float gemCollectRadius = DefaultGemCollectRadius;

        [Header("XP Level Curve")]
        [SerializeField]
        [Range(5, 25)]
        private int baseXpReq = DefaultBaseXpReq;

        [SerializeField]
        [Range(4, 20)]
        private int linearXpStep = DefaultLinearXpStep;

        [SerializeField]
        [Range(0.0f, 10.0f)]
        private float curveXpCoeff = DefaultCurveXpCoeff;

        [Header("2-Tier Gem Presentation (Zero Light2D)")]
        [SerializeField]
        private Sprite smallTierGemSprite;

        [SerializeField]
        private Sprite largeTierGemSprite;

        /// <summary>Base magnet attraction radius in world units (clamped to <c>[1.5, 4.0]</c>).</summary>
        public float BasePickupRadius => Mathf.Clamp(basePickupRadius, 1.5f, 4.0f);

        /// <summary>Hard ceiling on effective pickup radius in world units (<c>6.5</c>u max).</summary>
        public float MaxPickupRadius => Mathf.Clamp(maxPickupRadius, BasePickupRadius, DefaultMaxPickupRadius);

        /// <summary>Initial pull speed in u/s when a gem enters magnet range (<c>8.0</c> u/s default).</summary>
        public float GemBasePullSpeed => Mathf.Clamp(gemBasePullSpeed, 6.0f, 10.0f);

        /// <summary>Pull acceleration in u/s² while <c>Attracted</c> (<c>28.0</c> u/s² default).</summary>
        public float GemPullAccel => Mathf.Clamp(gemPullAccel, 15.0f, 40.0f);

        /// <summary>Maximum pull speed in u/s (<c>22.0</c> u/s default).</summary>
        public float GemMaxPullSpeed => Mathf.Max(GemBasePullSpeed, gemMaxPullSpeed);

        /// <summary>Collection distance threshold in world units (<c>0.4</c>u default).</summary>
        public float GemCollectRadius => Mathf.Clamp(gemCollectRadius, 0.1f, 1.0f);

        /// <summary>XP requirement at Level 1 (<c>[5, 25]</c>, default <c>10</c>).</summary>
        public int BaseXpReq => Mathf.Clamp(baseXpReq, 5, 25);

        /// <summary>Linear per-level XP increment (<c>[4, 20]</c>, default <c>8</c>).</summary>
        public int LinearXpStep => Mathf.Clamp(linearXpStep, 4, 20);

        /// <summary>Exponential XP curve coefficient (<c>[0.0, 10.0]</c>, default <c>2.0</c>).</summary>
        public float CurveXpCoeff => Mathf.Clamp(curveXpCoeff, 0.0f, 10.0f);

        /// <summary>Sprite for normal XP Soul Gems (&lt; 10 XP).</summary>
        public Sprite SmallTierGemSprite => smallTierGemSprite;

        /// <summary>Sprite for merged / Elite XP Soul Gems (&gt;= 10 XP).</summary>
        public Sprite LargeTierGemSprite => largeTierGemSprite;

        /// <summary>
        /// Creates a runtime-only <see cref="XpDraftConfigSO"/> instance with default GDD parameters
        /// and optional 2-tier sprite overrides for EditMode/PlayMode test harnesses.
        /// </summary>
        public static XpDraftConfigSO CreateRuntimeDefault(Sprite smallSprite = null, Sprite largeSprite = null)
        {
            XpDraftConfigSO instance = CreateInstance<XpDraftConfigSO>();
            instance.smallTierGemSprite = smallSprite;
            instance.largeTierGemSprite = largeSprite;
            return instance;
        }
    }
}
