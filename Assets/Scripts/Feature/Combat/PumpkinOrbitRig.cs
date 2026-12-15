using LastSpark.Foundation.Pooling;
using UnityEngine;
using UnityEngine.Rendering;

namespace LastSpark.Feature.Combat
{
    /// <summary>
    /// Unpooled fixed <c>4</c>-child orbiting rig for <c>Pumpkin Orbit</c> (<c>Story 6-2</c>,
    /// <c>TR-combat-001</c>, <c>TR-combat-002</c>, <c>ADR-0006</c>).
    /// Operates strictly outside the <c>80</c>-slot projectile pool with <c>0</c> <c>AcquireProjectile</c> calls,
    /// toggling <c>0/2/3/4</c> child orbs active for <c>Lv0/1/2/3</c>, scaling angular speed and
    /// per-enemy <c>hit-CD &gt;= 0.20s</c> by Attack Speed, and maintaining <c>0 B/frame</c> steady-state GC.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PumpkinOrbitRig : MonoBehaviour
    {
        /// <summary>Maximum fixed child orb slots pre-created on the rig (<c>4</c>).</summary>
        public const int MaxOrbSlots = 4;

        /// <summary>Default base angular speed in degrees per second (<c>180 deg/s</c>).</summary>
        public const float DefaultBaseAngularSpeedDeg = 180f;

        /// <summary>Lv3 Awakening angular speed multiplier bonus (<c>+35%</c>).</summary>
        public const float DefaultLv3SpeedBonus = 0.35f;

        /// <summary>Default orb overlap detection radius in world units (<c>0.45u</c>).</summary>
        public const float DefaultOrbHitRadius = 0.45f;

        private const int OverlapBufferSize = 128;
        private const int CooldownCapacity = 256;
        private const float TwoPi = Mathf.PI * 2f;

        private struct OrbitCooldownEntry
        {
            public EntityId EnemyId;
            public uint GenerationId;
            public float RemainingCooldown;
        }

        [Header("Orbit Tuning")]
        [SerializeField]
        [Min(1f)]
        private float baseAngularSpeedDeg = DefaultBaseAngularSpeedDeg;

        [SerializeField]
        [Min(0f)]
        private float lv3AngularSpeedBonus = DefaultLv3SpeedBonus;

        [SerializeField]
        [Min(0.05f)]
        private float orbHitRadius = DefaultOrbHitRadius;

        [Header("Orbit Visual Presentation (Story 6-3, 0 Light2D)")]
        [SerializeField]
        private Sprite normalOrbSprite;

        [SerializeField]
        private Sprite empoweredOrbSprite;

        [SerializeField]
        private Material sharedUnlitMaterial;

        [SerializeField]
        private int orbSortingOrder = 8;

        private readonly Transform[] orbTransforms = new Transform[MaxOrbSlots];
        private readonly SpriteRenderer[] orbSpriteRenderers = new SpriteRenderer[MaxOrbSlots];
        private readonly TrailRenderer[] orbTrailRenderers = new TrailRenderer[MaxOrbSlots];
        private readonly Sprite[] defaultOrbSprites = new Sprite[MaxOrbSlots];
        private readonly Material[] defaultOrbSpriteMaterials = new Material[MaxOrbSlots];
        private readonly Material[] defaultOrbTrailMaterials = new Material[MaxOrbSlots];
        private readonly Collider2D[] overlapBuffer = new Collider2D[OverlapBufferSize];
        private readonly OrbitCooldownEntry[] hitCooldowns = new OrbitCooldownEntry[CooldownCapacity];

        private bool orbsInitialized;
        private int activeOrbCount;
        private float currentRadius = WeaponConfigSO.DefaultOrbitRadius;
        private float currentAngularSpeedDeg = DefaultBaseAngularSpeedDeg;
        private float effectiveHitCooldown = WeaponConfigSO.DefaultOrbitBaseHitCooldown;
        private float currentAngleRad;
        private int cooldownCount;

        /// <summary>Number of currently active child orbs (<c>0</c>, <c>2</c>, <c>3</c>, or <c>4</c>).</summary>
        public int ActiveOrbCount => activeOrbCount;

        /// <summary>Fixed pre-created child orb count (<c>4</c>).</summary>
        public int ChildOrbSlotCount => MaxOrbSlots;

        /// <summary>Current orbit radius in world units (<c>2.2u</c> base or <c>2.7u</c> empowered).</summary>
        public float CurrentRadius => currentRadius;

        /// <summary>Current angular velocity in degrees per second including Lv3 and Attack Speed scaling.</summary>
        public float CurrentAngularSpeedDeg => currentAngularSpeedDeg;

        /// <summary>Current effective per-enemy hit cooldown in seconds (<c>&gt;= 0.20s</c>).</summary>
        public float EffectiveHitCooldown => effectiveHitCooldown;

        /// <summary>Current base orbit angle in radians (<c>[0, 2pi)</c>).</summary>
        public float CurrentAngleRad => currentAngleRad;

        /// <summary>Orb overlap hit radius in world units.</summary>
        public float OrbHitRadius => orbHitRadius > 0f ? orbHitRadius : DefaultOrbHitRadius;

        /// <summary>Number of enemies currently tracked on per-enemy hit cooldown.</summary>
        public int ActiveCooldownEntryCount => cooldownCount;

        private void Awake()
        {
            EnsureOrbsCreated();
        }

        /// <summary>
        /// Ensures the fixed <c>4</c> unpooled child orb transforms exist once and starts them inactive.
        /// Safe to call repeatedly with zero allocations once initialized.
        /// </summary>
        public void EnsureOrbsCreated()
        {
            if (orbsInitialized)
            {
                return;
            }

            for (int i = 0; i < MaxOrbSlots; i++)
            {
                Transform child = orbTransforms[i];
                if (child == null)
                {
                    string orbName = $"PumpkinOrb_{i}";
                    Transform existing = transform.Find(orbName);
                    if (existing != null)
                    {
                        child = existing;
                    }
                    else
                    {
                        var orbGo = new GameObject(orbName);
                        child = orbGo.transform;
                        child.SetParent(transform, false);
                    }

                    orbTransforms[i] = child;
                }

                if (!child.TryGetComponent(out SpriteRenderer orbRenderer))
                {
                    orbRenderer = child.gameObject.AddComponent<SpriteRenderer>();
                }

                orbRenderer.shadowCastingMode = ShadowCastingMode.Off;
                orbRenderer.receiveShadows = false;
                orbRenderer.sortingOrder = orbSortingOrder;
                if (sharedUnlitMaterial != null)
                {
                    orbRenderer.sharedMaterial = sharedUnlitMaterial;
                }

                defaultOrbSprites[i] = normalOrbSprite != null ? normalOrbSprite : orbRenderer.sprite;
                if (normalOrbSprite != null)
                {
                    orbRenderer.sprite = normalOrbSprite;
                }

                orbSpriteRenderers[i] = orbRenderer;
                defaultOrbSpriteMaterials[i] = orbRenderer.sharedMaterial;

                if (!child.TryGetComponent(out TrailRenderer orbTrail))
                {
                    orbTrail = child.gameObject.AddComponent<TrailRenderer>();
                }

                orbTrail.time = 0.22f;
                orbTrail.widthMultiplier = WeaponConfigSO.DefaultBaseTrailWidth;
                orbTrail.minVertexDistance = 0.08f;
                orbTrail.shadowCastingMode = ShadowCastingMode.Off;
                orbTrail.receiveShadows = false;
                orbTrail.sortingOrder = orbSortingOrder - 1;
                if (sharedUnlitMaterial != null)
                {
                    orbTrail.sharedMaterial = sharedUnlitMaterial;
                }

                orbTrail.Clear();
                orbTrail.enabled = i < activeOrbCount;
                orbTrailRenderers[i] = orbTrail;
                defaultOrbTrailMaterials[i] = orbTrail.sharedMaterial;

                child.localPosition = Vector3.zero;
                child.localRotation = Quaternion.identity;
                child.localScale = Vector3.one;
                child.gameObject.SetActive(i < activeOrbCount);
            }

            orbsInitialized = true;
        }

        /// <summary>
        /// Returns the cached <see cref="SpriteRenderer"/> for child orb <paramref name="orbIndex"/> (<c>0..3</c>).
        /// </summary>
        public SpriteRenderer GetOrbSpriteRenderer(int orbIndex)
        {
            if (orbIndex < 0 || orbIndex >= MaxOrbSlots)
            {
                return null;
            }

            EnsureOrbsCreated();
            return orbSpriteRenderers[orbIndex];
        }

        /// <summary>
        /// Returns the cached <see cref="TrailRenderer"/> for child orb <paramref name="orbIndex"/> (<c>0..3</c>).
        /// </summary>
        public TrailRenderer GetOrbTrailRenderer(int orbIndex)
        {
            if (orbIndex < 0 || orbIndex >= MaxOrbSlots)
            {
                return null;
            }

            EnsureOrbsCreated();
            return orbTrailRenderers[orbIndex];
        }

        /// <summary>
        /// Synchronizes child orb sprites, shared unlit materials, and Ember-to-Inferno trail colors
        /// cleanly without cloning per-instance materials or creating GC allocations.
        /// </summary>
        public void SyncWeaponPresentation(WeaponConfigSO config, bool isSynergyEmpowered)
        {
            EnsureOrbsCreated();

            Sprite resolvedSprite = config != null ? config.ResolveVisualSprite(isSynergyEmpowered) : null;
            if (resolvedSprite == null)
            {
                resolvedSprite = isSynergyEmpowered
                    ? (empoweredOrbSprite != null ? empoweredOrbSprite : normalOrbSprite)
                    : normalOrbSprite;
            }

            Material resolvedMat = config != null && config.SharedUnlitMaterial != null
                ? config.SharedUnlitMaterial
                : sharedUnlitMaterial;
            float targetWidth = config != null
                ? (isSynergyEmpowered ? config.EmpoweredTrailWidth : config.BaseTrailWidth)
                : (isSynergyEmpowered ? WeaponConfigSO.DefaultEmpoweredTrailWidth : WeaponConfigSO.DefaultBaseTrailWidth);

            for (int i = 0; i < MaxOrbSlots; i++)
            {
                SpriteRenderer sr = orbSpriteRenderers[i];
                if (sr != null)
                {
                    Material targetSpriteMat = resolvedMat != null ? resolvedMat : defaultOrbSpriteMaterials[i];
                    if (targetSpriteMat != null)
                    {
                        sr.sharedMaterial = targetSpriteMat;
                    }

                    sr.sortingOrder = orbSortingOrder;
                    if (resolvedSprite != null)
                    {
                        sr.sprite = resolvedSprite;
                        sr.color = Color.white;
                    }
                    else
                    {
                        sr.sprite = defaultOrbSprites[i];
                        sr.color = isSynergyEmpowered
                            ? WeaponConfigSO.InfernoEmpoweredColor
                            : WeaponConfigSO.EmberBaseColor;
                    }
                }

                TrailRenderer tr = orbTrailRenderers[i];
                if (tr != null)
                {
                    Material targetTrailMat = resolvedMat != null ? resolvedMat : defaultOrbTrailMaterials[i];
                    if (targetTrailMat != null)
                    {
                        tr.sharedMaterial = targetTrailMat;
                    }

                    tr.sortingOrder = orbSortingOrder - 1;
                    tr.time = config != null ? config.TrailTimeSeconds : 0.22f;
                    tr.widthMultiplier = targetWidth;

                    if (isSynergyEmpowered)
                    {
                        tr.startColor = WeaponConfigSO.InfernoEmpoweredColor;
                        tr.endColor = new Color(
                            WeaponConfigSO.InfernoEmpoweredColor.r,
                            WeaponConfigSO.InfernoEmpoweredColor.g,
                            WeaponConfigSO.InfernoEmpoweredColor.b,
                            0.18f);
                    }
                    else
                    {
                        tr.startColor = WeaponConfigSO.EmberCoreColor;
                        tr.endColor = new Color(
                            WeaponConfigSO.EmberBaseColor.r,
                            WeaponConfigSO.EmberBaseColor.g,
                            WeaponConfigSO.EmberBaseColor.b,
                            0.14f);
                    }

                    tr.enabled = i < activeOrbCount;
                }
            }
        }

        /// <summary>
        /// Returns the world-space position of child orb <paramref name="orbIndex"/> (<c>0..3</c>).
        /// </summary>
        public Vector2 GetOrbWorldPosition(int orbIndex)
        {
            if (!orbsInitialized || orbIndex < 0 || orbIndex >= MaxOrbSlots || orbTransforms[orbIndex] == null)
            {
                return transform.position;
            }

            Vector3 pos = orbTransforms[orbIndex].position;
            return new Vector2(pos.x, pos.y);
        }

        /// <summary>
        /// Synchronizes active orb count (<c>0/2/3/4</c>), orbit radius (<c>2.2u</c> vs <c>2.7u</c>),
        /// angular velocity, and per-enemy <c>hit-CD &gt;= 0.20s</c> without allocating heap memory.
        /// </summary>
        public void SyncConfiguration(
            int weaponLevel,
            bool isSynergyEmpowered,
            float baseOrbitRadius,
            float empoweredOrbitRadius,
            float baseHitCooldown,
            float passiveAttackSpeedBonus,
            float surgeAttackSpeedBonus)
        {
            EnsureOrbsCreated();

            int targetOrbs;
            if (weaponLevel <= 0)
            {
                targetOrbs = 0;
            }
            else if (weaponLevel == 1)
            {
                targetOrbs = 2;
            }
            else if (weaponLevel == 2)
            {
                targetOrbs = 3;
            }
            else
            {
                targetOrbs = MaxOrbSlots;
            }

            activeOrbCount = targetOrbs;
            currentRadius = isSynergyEmpowered
                ? Mathf.Max(0.1f, empoweredOrbitRadius)
                : Mathf.Max(0.1f, baseOrbitRadius);

            effectiveHitCooldown = WeaponConfigSO.ComputeEffectiveOrbitHitCooldown(
                baseHitCooldown,
                passiveAttackSpeedBonus,
                surgeAttackSpeedBonus);

            float safePassiveAs = IsFiniteNonNegative(passiveAttackSpeedBonus) ? passiveAttackSpeedBonus : 0f;
            float safeSurgeAs = IsFiniteNonNegative(surgeAttackSpeedBonus) ? surgeAttackSpeedBonus : 0f;
            float attackSpeedMultiplier = Mathf.Max(1f, 1f + safePassiveAs + safeSurgeAs);
            float safeBaseDeg = IsFinitePositive(baseAngularSpeedDeg) ? baseAngularSpeedDeg : DefaultBaseAngularSpeedDeg;
            float safeLv3Bonus = IsFiniteNonNegative(lv3AngularSpeedBonus) ? lv3AngularSpeedBonus : DefaultLv3SpeedBonus;
            float levelMultiplier = weaponLevel >= 3 ? (1f + safeLv3Bonus) : 1f;
            currentAngularSpeedDeg = safeBaseDeg * levelMultiplier * attackSpeedMultiplier;

            for (int i = 0; i < MaxOrbSlots; i++)
            {
                Transform orb = orbTransforms[i];
                if (orb != null)
                {
                    bool active = i < activeOrbCount;
                    orb.gameObject.SetActive(active);
                    if (orbTrailRenderers[i] != null)
                    {
                        if (!active)
                        {
                            orbTrailRenderers[i].Clear();
                        }

                        orbTrailRenderers[i].enabled = active;
                    }
                }
            }

            UpdateOrbPositions();
        }

        /// <summary>
        /// Advances orb rotation around <paramref name="playerPosition"/>, ticks per-enemy hit cooldowns,
        /// and applies Pumpkin Orbit hits via <paramref name="weaponManager"/> with <c>0 B</c> steady-state GC.
        /// Never calls <see cref="Physics2D.SyncTransforms"/>.
        /// </summary>
        public void TickOrbit(
            float dt,
            Vector2 playerPosition,
            AutoWeaponManager weaponManager,
            ContactFilter2D enemyContactFilter)
        {
            EnsureOrbsCreated();
            transform.position = new Vector3(playerPosition.x, playerPosition.y, 0f);

            TickHitCooldowns(dt);

            if (activeOrbCount <= 0 || weaponManager == null)
            {
                return;
            }

            if (dt > 0f)
            {
                currentAngleRad += currentAngularSpeedDeg * Mathf.Deg2Rad * dt;
                if (currentAngleRad >= TwoPi)
                {
                    currentAngleRad %= TwoPi;
                }
            }

            UpdateOrbPositions();

            float hitRadius = OrbHitRadius;
            for (int orbIdx = 0; orbIdx < activeOrbCount; orbIdx++)
            {
                Transform orb = orbTransforms[orbIdx];
                if (orb == null || !orb.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Vector3 orbPos3 = orb.position;
                Vector2 orbPos2 = new Vector2(orbPos3.x, orbPos3.y);
                int hitCount = Physics2D.OverlapCircle(orbPos2, hitRadius, enemyContactFilter, overlapBuffer);
                int clampedHits = hitCount < overlapBuffer.Length ? hitCount : overlapBuffer.Length;

                for (int h = 0; h < clampedHits; h++)
                {
                    Collider2D col = overlapBuffer[h];
                    if (col == null || !col.enabled || !col.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    if (!col.TryGetComponent(out PooledEnemy enemy))
                    {
                        enemy = col.GetComponentInParent<PooledEnemy>();
                    }

                    if (enemy == null || enemy.IsPooled || enemy.IsDead || !enemy.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    EntityId enemyId = enemy.gameObject.GetEntityId();
                    uint enemyGeneration = enemy.GenerationId;
                    if (IsEnemyOnCooldown(enemyId, enemyGeneration))
                    {
                        continue;
                    }

                    weaponManager.ApplyWeaponDamage(WeaponConfigSO.PumpkinOrbitId, enemy);
                    if (!enemy.IsDead && !enemy.IsPooled && enemy.gameObject.activeInHierarchy && enemy.GenerationId == enemyGeneration)
                    {
                        RecordEnemyCooldown(enemyId, enemyGeneration, effectiveHitCooldown);
                    }
                }
            }
        }

        /// <summary>
        /// Clears active orbs, orbit angle, and per-enemy hit cooldowns for <c>ResetRun()</c>.
        /// </summary>
        public void ResetRig()
        {
            EnsureOrbsCreated();
            activeOrbCount = 0;
            currentRadius = WeaponConfigSO.DefaultOrbitRadius;
            currentAngularSpeedDeg = IsFinitePositive(baseAngularSpeedDeg) ? baseAngularSpeedDeg : DefaultBaseAngularSpeedDeg;
            effectiveHitCooldown = WeaponConfigSO.DefaultOrbitBaseHitCooldown;
            currentAngleRad = 0f;
            cooldownCount = 0;

            SyncWeaponPresentation(null, isSynergyEmpowered: false);
            for (int i = 0; i < MaxOrbSlots; i++)
            {
                Transform orb = orbTransforms[i];
                if (orb != null)
                {
                    orb.localPosition = Vector3.zero;
                    orb.gameObject.SetActive(false);
                }

                if (orbTrailRenderers[i] != null)
                {
                    orbTrailRenderers[i].Clear();
                    orbTrailRenderers[i].enabled = false;
                }
            }
        }

        private void UpdateOrbPositions()
        {
            if (activeOrbCount <= 0)
            {
                return;
            }

            float angleStep = TwoPi / activeOrbCount;
            for (int i = 0; i < activeOrbCount; i++)
            {
                Transform orb = orbTransforms[i];
                if (orb == null)
                {
                    continue;
                }

                float angle = currentAngleRad + i * angleStep;
                float x = Mathf.Cos(angle) * currentRadius;
                float y = Mathf.Sin(angle) * currentRadius;
                orb.localPosition = new Vector3(x, y, 0f);
            }
        }

        private void TickHitCooldowns(float dt)
        {
            if (dt <= 0f || cooldownCount <= 0)
            {
                return;
            }

            for (int i = cooldownCount - 1; i >= 0; i--)
            {
                float next = hitCooldowns[i].RemainingCooldown - dt;
                if (next <= 0.0001f)
                {
                    int lastIndex = --cooldownCount;
                    hitCooldowns[i] = hitCooldowns[lastIndex];
                    hitCooldowns[lastIndex] = default;
                }
                else
                {
                    hitCooldowns[i].RemainingCooldown = next;
                }
            }
        }

        private bool IsEnemyOnCooldown(EntityId enemyId, uint generationId)
        {
            for (int i = 0; i < cooldownCount; i++)
            {
                if (hitCooldowns[i].EnemyId == enemyId && hitCooldowns[i].GenerationId == generationId)
                {
                    return true;
                }
            }

            return false;
        }

        private void RecordEnemyCooldown(EntityId enemyId, uint generationId, float cooldownSeconds)
        {
            if (enemyId == EntityId.None || cooldownSeconds <= 0f)
            {
                return;
            }

            for (int i = 0; i < cooldownCount; i++)
            {
                if (hitCooldowns[i].EnemyId == enemyId)
                {
                    hitCooldowns[i].GenerationId = generationId;
                    hitCooldowns[i].RemainingCooldown = cooldownSeconds;
                    return;
                }
            }

            if (cooldownCount < hitCooldowns.Length)
            {
                hitCooldowns[cooldownCount++] = new OrbitCooldownEntry
                {
                    EnemyId = enemyId,
                    GenerationId = generationId,
                    RemainingCooldown = cooldownSeconds
                };
            }
        }

        private static bool IsFiniteNonNegative(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;
        }

        private static bool IsFinitePositive(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;
        }
    }
}
