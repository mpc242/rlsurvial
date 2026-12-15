using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Feature.Combat
{
    /// <summary>
    /// Archetype identifier for the 4 auto-weapons defined in
    /// <c>design/gdd/auto-weapon-and-synergy-combat.md</c>.
    /// </summary>
    public enum WeaponKind
    {
        /// <summary>Starter auto-targeting bolt weapon (<c>lantern_bolt</c>, MVP).</summary>
        LanternBolt = 0,

        /// <summary>Unpooled orbiting pumpkin rig (<c>pumpkin_orbit</c>, MVP).</summary>
        PumpkinOrbit = 1,

        /// <summary>Facing-directed boomerang crescent (<c>reaper_scythe</c>, Vertical Slice).</summary>
        ReaperScythe = 2,

        /// <summary>Radial knockback fire pulse (<c>ember_nova</c>, Vertical Slice).</summary>
        EmberNova = 3,

        /// <summary>Custom data-driven weapon variant for extensible catalogs/tests.</summary>
        Custom = 4
    }

    /// <summary>
    /// Immutable-at-runtime weapon data schema defining cooldown scaling, base Lv1 damage,
    /// per-level damage scaling, MVP vs Vertical Slice gating, and synergy metadata
    /// (<c>Story 6-1</c>, <c>TR-combat-001</c>, <c>TR-combat-002</c>, <c>ADR-0006</c>).
    /// Stores all tuning values in <c>[SerializeField] private</c> fields with read-only
    /// properties so Unity 6.6 skipped Domain Reload never leaks runtime edits.
    /// </summary>
    [CreateAssetMenu(fileName = "WeaponConfigSO", menuName = "LastSpark/Feature/Weapon Config")]
    public sealed class WeaponConfigSO : ScriptableObject
    {
        /// <summary>Canonical weapon identifier for Lantern Bolt (<c>lantern_bolt</c>).</summary>
        public const string LanternBoltId = "lantern_bolt";

        /// <summary>Canonical weapon identifier for Pumpkin Orbit (<c>pumpkin_orbit</c>).</summary>
        public const string PumpkinOrbitId = "pumpkin_orbit";

        /// <summary>Canonical weapon identifier for Reaper Scythe (<c>reaper_scythe</c>).</summary>
        public const string ReaperScytheId = "reaper_scythe";

        /// <summary>Canonical weapon identifier for Ember Nova (<c>ember_nova</c>).</summary>
        public const string EmberNovaId = "ember_nova";

        /// <summary>Global minimum fire interval floor in seconds (<c>0.18s</c>) preventing 80-slot pool overflow.</summary>
        public const float MinFireInterval = 0.18f;

        /// <summary>Minimum Pumpkin Orbit per-enemy hit cooldown floor in seconds (<c>0.20s</c>).</summary>
        public const float MinOrbitHitCooldown = 0.20f;

        /// <summary>Default Pumpkin Orbit base per-enemy hit cooldown in seconds (<c>0.50s</c>).</summary>
        public const float DefaultOrbitBaseHitCooldown = 0.50f;

        /// <summary>Default per-level damage multiplier step (<c>+0.35</c> per level above Lv1).</summary>
        public const float DefaultPerLevelDamageScale = 0.35f;

        /// <summary>Default cooldown reduction fraction at Lv1 (<c>0.0</c>).</summary>
        public const float DefaultLevel1CdReduction = 0.0f;

        /// <summary>Default cooldown reduction fraction at Lv2 (<c>0.15</c>).</summary>
        public const float DefaultLevel2CdReduction = 0.15f;

        /// <summary>Default cooldown reduction fraction at Lv3 (<c>0.25</c>).</summary>
        public const float DefaultLevel3CdReduction = 0.25f;

        /// <summary>Default maximum weapon upgrade level (<c>3</c>).</summary>
        public const int DefaultMaxLevel = 3;

        /// <summary>Default smart auto-target acquisition range in world units (<c>10.0u</c>).</summary>
        public const float DefaultTargetingRange = 10.0f;

        /// <summary>Default Elite/Boss priority targeting radius in world units (<c>5.0u</c>).</summary>
        public const float DefaultElitePriorityRange = 5.0f;

        /// <summary>Default Pumpkin Orbit radius in world units (<c>2.2u</c>).</summary>
        public const float DefaultOrbitRadius = 2.2f;

        /// <summary>Default synergy-empowered Pumpkin Orbit radius in world units (<c>2.7u</c>).</summary>
        public const float DefaultEmpoweredOrbitRadius = 2.7f;

        /// <summary>Art Bible warm Ember outer color (<c>#FFB347</c>).</summary>
        public static readonly Color EmberBaseColor = new Color32(255, 179, 71, 255);

        /// <summary>Art Bible hot Ember core color (<c>#FFF3B0</c>).</summary>
        public static readonly Color EmberCoreColor = new Color32(255, 243, 176, 255);

        /// <summary>Art Bible high-contrast Inferno / Synergy empowered crimson color (<c>#E63946</c>).</summary>
        public static readonly Color InfernoEmpoweredColor = new Color32(230, 57, 70, 255);

        /// <summary>Default normal-state projectile trail width in world units.</summary>
        public const float DefaultBaseTrailWidth = 0.14f;

        /// <summary>Default synergy-empowered projectile trail width in world units.</summary>
        public const float DefaultEmpoweredTrailWidth = 0.24f;

        /// <summary>Default projectile trail lifetime in seconds.</summary>
        public const float DefaultTrailTimeSeconds = 0.18f;

        /// <summary>Default projectile sprite sorting order.</summary>
        public const int DefaultSortingOrder = 7;

        [Header("Identity & Gating")]
        [SerializeField]
        private string weaponId = LanternBoltId;

        [SerializeField]
        private string displayName = "Lantern Bolt";

        [SerializeField]
        private WeaponKind weaponKind = WeaponKind.LanternBolt;

        [SerializeField]
        private bool isVerticalSlice;

        [SerializeField]
        [Range(1, DefaultMaxLevel)]
        private int maxLevel = DefaultMaxLevel;

        [Header("Cooldown & Damage Scaling")]
        [SerializeField]
        [Min(0.01f)]
        private float baseCooldown = 0.9f;

        [SerializeField]
        [Range(0.0f, 0.9f)]
        private float level1CdReduction = DefaultLevel1CdReduction;

        [SerializeField]
        [Range(0.0f, 0.9f)]
        private float level2CdReduction = DefaultLevel2CdReduction;

        [SerializeField]
        [Range(0.0f, 0.9f)]
        private float level3CdReduction = DefaultLevel3CdReduction;

        [SerializeField]
        [Min(0.0f)]
        private float tier1Damage = 18.0f;

        [SerializeField]
        [Min(0.0f)]
        private float perLevelDamageScale = DefaultPerLevelDamageScale;

        [Header("Spatial & Orbit Parameters (Story 6-2 Metadata)")]
        [SerializeField]
        [Min(0.0f)]
        private float targetingRange = DefaultTargetingRange;

        [SerializeField]
        [Min(0.0f)]
        private float elitePriorityRange = DefaultElitePriorityRange;

        [SerializeField]
        [Min(0.0f)]
        private float orbitRadius = DefaultOrbitRadius;

        [SerializeField]
        [Min(0.0f)]
        private float empoweredOrbitRadius = DefaultEmpoweredOrbitRadius;

        [SerializeField]
        [Min(0.0f)]
        private float knockbackDistance;

        [Header("Draft Card Descriptions")]
        [SerializeField]
        private string level1Description = "Auto-fires 1 spirit bolt at the nearest foe.";

        [SerializeField]
        private string level2Description = "Fires 2 focused bolts with -15% cooldown.";

        [SerializeField]
        private string level3Description = "Awakening: 3 piercing bolts, -25% cooldown, +1 split bolt.";

        [Header("Visual Presentation (Story 6-3)")]
        [SerializeField]
        private Sprite normalProjectileSprite;

        [SerializeField]
        private Sprite empoweredProjectileSprite;

        [SerializeField]
        private Material sharedUnlitMaterial;

        [SerializeField]
        [Min(0.01f)]
        private float baseTrailWidth = DefaultBaseTrailWidth;

        [SerializeField]
        [Min(0.01f)]
        private float empoweredTrailWidth = DefaultEmpoweredTrailWidth;

        [SerializeField]
        [Min(0.02f)]
        private float trailTimeSeconds = DefaultTrailTimeSeconds;

        [SerializeField]
        private int sortingOrder = DefaultSortingOrder;

        /// <summary>Unique weapon catalog identifier (e.g., <c>lantern_bolt</c>).</summary>
        public string WeaponId => string.IsNullOrEmpty(weaponId) ? LanternBoltId : weaponId;

        /// <summary>Player-facing display title for draft cards and HUD tooltips.</summary>
        public string DisplayName => string.IsNullOrEmpty(displayName) ? WeaponId : displayName;

        /// <summary>Weapon behavior archetype.</summary>
        public WeaponKind WeaponKind => weaponKind;

        /// <summary>True when this weapon requires <c>RunFeatureFlags.VerticalSliceWeaponsEnabled</c>.</summary>
        public bool IsVerticalSlice => isVerticalSlice;

        /// <summary>Maximum upgrade level for this weapon (clamped to <c>[1, 3]</c>).</summary>
        public int MaxLevel => Mathf.Clamp(maxLevel, 1, DefaultMaxLevel);

        /// <summary>Base cooldown (or orbit hit-cooldown) in seconds before reductions.</summary>
        public float BaseCooldown => SanitizeMin(baseCooldown, 0.01f, 0.9f);

        /// <summary>Cooldown reduction fraction applied at Lv1 (<c>0.0</c> default).</summary>
        public float Level1CdReduction => SanitizeClamped(level1CdReduction, 0.0f, 0.9f, DefaultLevel1CdReduction);

        /// <summary>Cooldown reduction fraction applied at Lv2 (<c>0.15</c> default).</summary>
        public float Level2CdReduction => SanitizeClamped(level2CdReduction, 0.0f, 0.9f, DefaultLevel2CdReduction);

        /// <summary>Cooldown reduction fraction applied at Lv3 (<c>0.25</c> default).</summary>
        public float Level3CdReduction => SanitizeClamped(level3CdReduction, 0.0f, 0.9f, DefaultLevel3CdReduction);

        /// <summary>Base damage at Lv1 prior to level scaling and bonus multipliers.</summary>
        public float Tier1Damage => SanitizeMin(tier1Damage, 0.0f, 18.0f);

        /// <summary>Additive damage fraction gained per level above Lv1 (<c>0.35</c> = +35%/level).</summary>
        public float PerLevelDamageScale => SanitizeMin(perLevelDamageScale, 0.0f, DefaultPerLevelDamageScale);

        /// <summary>Smart auto-target acquisition range in world units (<c>10.0u</c> default).</summary>
        public float TargetingRange => SanitizeMin(targetingRange, 0.0f, DefaultTargetingRange);

        /// <summary>Elite/Boss priority targeting radius in world units (<c>5.0u</c> default).</summary>
        public float ElitePriorityRange => SanitizeMin(elitePriorityRange, 0.0f, DefaultElitePriorityRange);

        /// <summary>Base orbit radius for Pumpkin Orbit in world units (<c>2.2u</c>).</summary>
        public float OrbitRadius => SanitizeMin(orbitRadius, 0.0f, DefaultOrbitRadius);

        /// <summary>Synergy-empowered orbit radius for Pumpkin Orbit in world units (<c>2.7u</c>).</summary>
        public float EmpoweredOrbitRadius => SanitizeMin(empoweredOrbitRadius, OrbitRadius, DefaultEmpoweredOrbitRadius);

        /// <summary>Knockback impulse distance in world units (used by Reaper Scythe &amp; Ember Nova).</summary>
        public float KnockbackDistance => SanitizeMin(knockbackDistance, 0.0f, 0.0f);

        /// <summary>Crisp pixel-art sprite used when firing in base Ember state.</summary>
        public Sprite NormalProjectileSprite => normalProjectileSprite;

        /// <summary>Crisp pixel-art sprite used when <c>synergy_empowered</c> is active.</summary>
        public Sprite EmpoweredProjectileSprite => empoweredProjectileSprite != null ? empoweredProjectileSprite : normalProjectileSprite;

        /// <summary>SRP-Batcher-safe shared unlit material for projectiles, orbits, and trails.</summary>
        public Material SharedUnlitMaterial => sharedUnlitMaterial;

        /// <summary>Trail width multiplier for base Ember projectiles in world units.</summary>
        public float BaseTrailWidth => SanitizeMin(baseTrailWidth, 0.01f, DefaultBaseTrailWidth);

        /// <summary>Trail width multiplier for <c>synergy_empowered</c> Inferno projectiles in world units.</summary>
        public float EmpoweredTrailWidth => SanitizeMin(empoweredTrailWidth, BaseTrailWidth, DefaultEmpoweredTrailWidth);

        /// <summary>Trail fade duration in seconds.</summary>
        public float TrailTimeSeconds => SanitizeMin(trailTimeSeconds, 0.02f, DefaultTrailTimeSeconds);

        /// <summary>Sprite sorting order used by rendered projectiles.</summary>
        public int SortingOrder => sortingOrder;

        /// <summary>
        /// Resolves the appropriate serialized weapon sprite for base Ember vs <c>synergy_empowered</c> state.
        /// </summary>
        public Sprite ResolveVisualSprite(bool synergyEmpowered)
        {
            return synergyEmpowered ? EmpoweredProjectileSprite : normalProjectileSprite;
        }

        /// <summary>
        /// Builds a zero-GC <see cref="ProjectilePresentation"/> payload for <see cref="PooledProjectile"/>.
        /// Safely handles <paramref name="config"/> being <c>null</c> via Ember/Inferno baseline defaults.
        /// </summary>
        public static ProjectilePresentation CreatePresentation(WeaponConfigSO config, bool synergyEmpowered)
        {
            Sprite resolvedSprite = config != null ? config.ResolveVisualSprite(synergyEmpowered) : null;
            Material sharedMat = config != null ? config.SharedUnlitMaterial : null;
            float width = config != null
                ? (synergyEmpowered ? config.EmpoweredTrailWidth : config.BaseTrailWidth)
                : (synergyEmpowered ? DefaultEmpoweredTrailWidth : DefaultBaseTrailWidth);
            float time = config != null ? config.TrailTimeSeconds : DefaultTrailTimeSeconds;
            int order = config != null ? config.SortingOrder : DefaultSortingOrder;

            Color fallbackColor = synergyEmpowered ? InfernoEmpoweredColor : EmberBaseColor;
            Color trailStart = synergyEmpowered ? InfernoEmpoweredColor : EmberCoreColor;
            Color trailEnd = synergyEmpowered
                ? new Color(InfernoEmpoweredColor.r, InfernoEmpoweredColor.g, InfernoEmpoweredColor.b, 0.15f)
                : new Color(EmberBaseColor.r, EmberBaseColor.g, EmberBaseColor.b, 0.12f);

            return new ProjectilePresentation(
                resolvedSprite,
                sharedMat,
                fallbackColor,
                trailStart,
                trailEnd,
                width,
                time,
                order);
        }

        /// <summary>
        /// Returns the cooldown reduction fraction for <paramref name="level"/> (<c>1..3</c>).
        /// </summary>
        public float GetLevelCdReduction(int level)
        {
            int clamped = Mathf.Clamp(level, 1, MaxLevel);
            if (clamped == 1)
            {
                return Level1CdReduction;
            }

            if (clamped == 2)
            {
                return Level2CdReduction;
            }

            return Level3CdReduction;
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
        /// Evaluates <c>weapon_base_damage</c> at <paramref name="level"/> (<c>0</c> if unowned).
        /// </summary>
        public float ComputeWeaponBaseDamage(int level)
        {
            if (level <= 0)
            {
                return 0f;
            }

            int clampedLevel = Mathf.Min(level, MaxLevel);
            return ComputeWeaponBaseDamage(Tier1Damage, clampedLevel, PerLevelDamageScale);
        }

        /// <summary>
        /// Evaluates <c>effective_fire_interval</c> for this weapon at <paramref name="level"/>,
        /// clamped at <see cref="MinFireInterval"/> (<c>0.18s</c>) with denominator <c>&gt;= 1.0</c>.
        /// </summary>
        public float ComputeEffectiveFireInterval(
            int level,
            float passiveAttackSpeedBonus,
            float surgeAttackSpeedBonus)
        {
            return ComputeEffectiveFireInterval(
                BaseCooldown,
                GetLevelCdReduction(level),
                passiveAttackSpeedBonus,
                surgeAttackSpeedBonus);
        }

        /// <summary>
        /// Evaluates Pumpkin Orbit per-enemy hit cooldown:
        /// <c>max(0.20s, baseCooldown / (1 + passiveAS + surgeAS))</c>.
        /// </summary>
        public float ComputeEffectiveOrbitHitCooldown(
            float passiveAttackSpeedBonus,
            float surgeAttackSpeedBonus)
        {
            return ComputeEffectiveOrbitHitCooldown(
                BaseCooldown,
                passiveAttackSpeedBonus,
                surgeAttackSpeedBonus);
        }

        /// <summary>
        /// Evaluates <c>synergy_empowered</c>: true at max level (<c>Lv3</c>) or at <c>Lv2+</c> while Surge is active.
        /// </summary>
        public bool IsSynergyEmpowered(int level, bool isSurgeActive)
        {
            return EvaluateSynergyEmpowered(level, isSurgeActive, MaxLevel);
        }

        /// <summary>
        /// Pure GDD formula for <c>effective_fire_interval</c>:
        /// <c>max(0.18f, base_cooldown * (1 - level_cd_reduction) / (1 + passive_attack_speed_bonus + surge_attack_speed_bonus))</c>.
        /// Guarantees denominator <c>&gt;= 1.0</c> (zero divide-by-zero) and output <c>&gt;= 0.18s</c>.
        /// </summary>
        public static float ComputeEffectiveFireInterval(
            float baseCooldown,
            float levelCdReduction,
            float passiveAttackSpeedBonus,
            float surgeAttackSpeedBonus)
        {
            float safeBase = SanitizeMin(baseCooldown, 0f, 0f);
            float safeReduction = SanitizeClamped(levelCdReduction, 0f, 1f, 0f);
            float safePassiveAs = SanitizeMin(passiveAttackSpeedBonus, 0f, 0f);
            float safeSurgeAs = SanitizeMin(surgeAttackSpeedBonus, 0f, 0f);

            float denominator = 1f + safePassiveAs + safeSurgeAs;
            if (denominator < 1f || float.IsNaN(denominator) || float.IsInfinity(denominator))
            {
                denominator = 1f;
            }

            float rawInterval = (safeBase * (1f - safeReduction)) / denominator;
            if (float.IsNaN(rawInterval) || float.IsInfinity(rawInterval))
            {
                return MinFireInterval;
            }

            return Mathf.Max(MinFireInterval, rawInterval);
        }

        /// <summary>
        /// Pure GDD formula for Pumpkin Orbit per-enemy hit cooldown:
        /// <c>max(0.20f, base_hit_cd / (1 + passive_attack_speed_bonus + surge_attack_speed_bonus))</c>.
        /// Guarantees denominator <c>&gt;= 1.0</c> and output <c>&gt;= 0.20s</c>.
        /// </summary>
        public static float ComputeEffectiveOrbitHitCooldown(
            float baseHitCooldown,
            float passiveAttackSpeedBonus,
            float surgeAttackSpeedBonus)
        {
            float safeBase = SanitizeMin(baseHitCooldown, 0f, DefaultOrbitBaseHitCooldown);
            float safePassiveAs = SanitizeMin(passiveAttackSpeedBonus, 0f, 0f);
            float safeSurgeAs = SanitizeMin(surgeAttackSpeedBonus, 0f, 0f);

            float denominator = 1f + safePassiveAs + safeSurgeAs;
            if (denominator < 1f || float.IsNaN(denominator) || float.IsInfinity(denominator))
            {
                denominator = 1f;
            }

            float rawCooldown = safeBase / denominator;
            if (float.IsNaN(rawCooldown) || float.IsInfinity(rawCooldown))
            {
                return MinOrbitHitCooldown;
            }

            return Mathf.Max(MinOrbitHitCooldown, rawCooldown);
        }

        /// <summary>
        /// Pure GDD formula for <c>weapon_base_damage</c>:
        /// <c>tier1_damage * (1 + (weapon_level - 1) * per_level_damage_scale)</c>.
        /// Returns <c>0f</c> when <paramref name="weaponLevel"/> &lt;= <c>0</c>.
        /// </summary>
        public static float ComputeWeaponBaseDamage(
            float tier1Damage,
            int weaponLevel,
            float perLevelDamageScale = DefaultPerLevelDamageScale)
        {
            if (weaponLevel <= 0)
            {
                return 0f;
            }

            float safeTier1 = SanitizeMin(tier1Damage, 0f, 0f);
            float safeScale = SanitizeMin(perLevelDamageScale, 0f, DefaultPerLevelDamageScale);
            return safeTier1 * (1f + (weaponLevel - 1) * safeScale);
        }

        /// <summary>
        /// Pure GDD formula for <c>synergy_empowered</c>:
        /// <c>(weapon_level &gt;= max_upgrade_level) || (is_surge_active &amp;&amp; weapon_level &gt;= 2)</c>.
        /// </summary>
        public static bool EvaluateSynergyEmpowered(
            int weaponLevel,
            bool isSurgeActive,
            int maxUpgradeLevel = DefaultMaxLevel)
        {
            int effectiveMax = Mathf.Max(1, maxUpgradeLevel);
            return weaponLevel >= effectiveMax || (isSurgeActive && weaponLevel >= 2);
        }

        /// <summary>
        /// Creates a runtime-only <see cref="WeaponConfigSO"/> for automated tests and runtime fallbacks
        /// without mutating serialized project assets.
        /// </summary>
        public static WeaponConfigSO CreateRuntimeFallback(
            string id = LanternBoltId,
            string title = "Lantern Bolt",
            WeaponKind kind = WeaponKind.LanternBolt,
            bool verticalSlice = false,
            float cooldown = 0.9f,
            float baseDamage = 18.0f,
            float damageScalePerLevel = DefaultPerLevelDamageScale,
            float lv1CdReduction = DefaultLevel1CdReduction,
            float lv2CdReduction = DefaultLevel2CdReduction,
            float lv3CdReduction = DefaultLevel3CdReduction,
            int maxUpgradeLevel = DefaultMaxLevel,
            float targetRange = DefaultTargetingRange,
            float eliteRange = DefaultElitePriorityRange,
            float baseOrbitRadius = DefaultOrbitRadius,
            float synergyOrbitRadius = DefaultEmpoweredOrbitRadius,
            float knockback = 0f,
            string lv1Desc = null,
            string lv2Desc = null,
            string lv3Desc = null)
        {
            WeaponConfigSO config = CreateInstance<WeaponConfigSO>();
            config.weaponId = string.IsNullOrEmpty(id) ? LanternBoltId : id;
            config.displayName = string.IsNullOrEmpty(title) ? config.weaponId : title;
            config.weaponKind = kind;
            config.isVerticalSlice = verticalSlice;
            config.maxLevel = Mathf.Clamp(maxUpgradeLevel, 1, DefaultMaxLevel);
            config.baseCooldown = SanitizeMin(cooldown, 0.01f, 0.9f);
            config.level1CdReduction = SanitizeClamped(lv1CdReduction, 0f, 0.9f, DefaultLevel1CdReduction);
            config.level2CdReduction = SanitizeClamped(lv2CdReduction, 0f, 0.9f, DefaultLevel2CdReduction);
            config.level3CdReduction = SanitizeClamped(lv3CdReduction, 0f, 0.9f, DefaultLevel3CdReduction);
            config.tier1Damage = SanitizeMin(baseDamage, 0f, 18f);
            config.perLevelDamageScale = SanitizeMin(damageScalePerLevel, 0f, DefaultPerLevelDamageScale);
            config.targetingRange = SanitizeMin(targetRange, 0f, DefaultTargetingRange);
            config.elitePriorityRange = SanitizeMin(eliteRange, 0f, DefaultElitePriorityRange);
            config.orbitRadius = SanitizeMin(baseOrbitRadius, 0f, DefaultOrbitRadius);
            config.empoweredOrbitRadius = SanitizeMin(synergyOrbitRadius, config.orbitRadius, DefaultEmpoweredOrbitRadius);
            config.knockbackDistance = SanitizeMin(knockback, 0f, 0f);
            config.level1Description = lv1Desc ?? "Tier 1";
            config.level2Description = lv2Desc ?? "Tier 2";
            config.level3Description = lv3Desc ?? "Tier 3 (Awakening)";
            return config;
        }

        /// <summary>Creates the runtime fallback config for <c>Lantern Bolt</c> (MVP starter).</summary>
        public static WeaponConfigSO CreateLanternBoltFallback() =>
            CreateRuntimeFallback(
                id: LanternBoltId,
                title: "Lantern Bolt",
                kind: WeaponKind.LanternBolt,
                verticalSlice: false,
                cooldown: 0.9f,
                baseDamage: 18f,
                damageScalePerLevel: DefaultPerLevelDamageScale,
                lv1Desc: "Fires 1 bolt at the nearest enemy in 10u.",
                lv2Desc: "Fires 2 focused bolts (-15% CD).",
                lv3Desc: "Awakening: 3 piercing bolts + 1 split bolt.");

        /// <summary>Creates the runtime fallback config for <c>Pumpkin Orbit</c> (MVP).</summary>
        public static WeaponConfigSO CreatePumpkinOrbitFallback() =>
            CreateRuntimeFallback(
                id: PumpkinOrbitId,
                title: "Pumpkin Orbit",
                kind: WeaponKind.PumpkinOrbit,
                verticalSlice: false,
                cooldown: DefaultOrbitBaseHitCooldown,
                baseDamage: 14f,
                damageScalePerLevel: DefaultPerLevelDamageScale,
                lv1Desc: "2 orbiting pumpkins (2.2u radius, 0.50s hit-CD).",
                lv2Desc: "3 orbiting pumpkins.",
                lv3Desc: "Awakening: 4 pumpkins, +35% spin, 2.7u radius.");

        /// <summary>Creates the runtime fallback config for <c>Reaper Scythe</c> (Vertical Slice).</summary>
        public static WeaponConfigSO CreateReaperScytheFallback() =>
            CreateRuntimeFallback(
                id: ReaperScytheId,
                title: "Reaper Scythe",
                kind: WeaponKind.ReaperScythe,
                verticalSlice: true,
                cooldown: 1.6f,
                baseDamage: 28f,
                damageScalePerLevel: DefaultPerLevelDamageScale,
                knockback: 0.25f,
                lv1Desc: "Throws 1 piercing scythe along facing direction.",
                lv2Desc: "+25% range & scythe size (-15% CD).",
                lv3Desc: "Awakening: Boomerang return tracks player position.");

        /// <summary>Creates the runtime fallback config for <c>Ember Nova</c> (Vertical Slice).</summary>
        public static WeaponConfigSO CreateEmberNovaFallback() =>
            CreateRuntimeFallback(
                id: EmberNovaId,
                title: "Ember Nova",
                kind: WeaponKind.EmberNova,
                verticalSlice: true,
                cooldown: 3.2f,
                baseDamage: 24f,
                damageScalePerLevel: DefaultPerLevelDamageScale,
                knockback: 0.4f,
                lv1Desc: "Radial 3.2u fire wave with 0.4u knockback.",
                lv2Desc: "Expands wave radius to 4.0u (-15% CD).",
                lv3Desc: "Awakening: Double pulse wave every cast.");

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
