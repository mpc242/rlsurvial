using System;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Core.Progression
{
    /// <summary>
    /// Sole <see cref="GameEventBus.OnEnemyKilled"/> subscriber routing XP drops to
    /// <see cref="ObjectPoolService.SpawnOrMergeGem(Vector2, int, out int, out PoolHandle, out PooledXpGem)"/>,
    /// driving pure-math zero-GC gem magnet attraction (<see cref="IXpTickable"/>), and coordinating
    /// the <c>xp_to_next_level</c> curve, <c>4+4</c> max Lv3 3-card rolls, Fallback cards, and sequential
    /// <see cref="RunStateManager"/> multi-level Draft orchestration (<c>Story 4-1</c>..<c>4-3</c>, <c>TR-xp-draft-001..003</c>).
    /// </summary>
    /// <remarks>
    /// Carries zero static mutable state and enforces <c>0</c> <c>Light2D</c> / <c>0</c> Box2D overhead on gems.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class XpDraftService : MonoBehaviour, IXpDraftService, IXpTickable, IRunLifecycleResettable
    {
        /// <summary>Maximum weapon slots supported in a single run build (<c>4</c>).</summary>
        public const int MaxWeaponSlots = 4;

        /// <summary>Maximum passive slots supported in a single run build (<c>4</c>).</summary>
        public const int MaxPassiveSlots = 4;

        /// <summary>Maximum upgrade level per weapon or passive (<c>Lv3</c>).</summary>
        public const int MaxUpgradeLevel = DraftCardDefinition.DefaultMaxUpgradeLevel;

        /// <summary>Target card count presented per regular Draft roll (<c>3</c>).</summary>
        public const int DraftCardChoiceCount = 3;

        /// <summary>HP restored by the MVP Heal Fallback card (<c>20</c> HP).</summary>
        public const int FallbackHealAmount = 20;

        /// <summary>Additive damage fraction granted per +8% Run Damage Fallback pick (<c>0.08f</c>).</summary>
        public const float FallbackDamageStep = 0.08f;

        /// <summary>Maximum total additive run damage bonus from Fallback cards (<c>2.0f</c>).</summary>
        public const float MaxFallbackDamageBonus = 2.0f;

        /// <summary>Meta Essence granted per Alpha-gated Fallback card (<c>15</c>).</summary>
        public const int FallbackEssenceAmount = 15;

        /// <summary>Post-draft invulnerability grace duration granted on resuming gameplay (<c>0.25s</c>).</summary>
        public const float PostDraftGraceSeconds = 0.25f;

        [Header("Dependencies")]
        [SerializeField]
        private ObjectPoolService poolService;

        [SerializeField]
        private Transform playerTransform;

        [SerializeField]
        private XpDraftConfigSO config;

        [SerializeField]
        private RunFeatureFlags featureFlags;

        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private MonoBehaviour healthServiceBehaviour;

        [SerializeField]
        private MonoBehaviour autoWeaponServiceBehaviour;

        [SerializeField]
        private Sprite smallTierSpriteOverride;

        [SerializeField]
        private Sprite largeTierSpriteOverride;

        private bool ownsRuntimeConfig;
        private bool ownsRuntimeFeatureFlags;
        private bool hasAppliedGemSprites;

        private IHealthDamageService healthService;
        private IAutoWeaponService autoWeaponService;

        private readonly List<DraftCardDefinition> ownedCandidates = new List<DraftCardDefinition>(16);
        private readonly List<DraftCardDefinition> newCandidates = new List<DraftCardDefinition>(16);
        private readonly List<DraftCardDefinition> rolledCards = new List<DraftCardDefinition>(DraftCardChoiceCount);
        private readonly List<DraftCardDefinition> activeDraftCards = new List<DraftCardDefinition>(DraftCardChoiceCount);
        private readonly HashSet<string> seenCardIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly System.Random defaultRng = new System.Random();

        private int currentLevel = 1;
        private int currentXp;
        private int xpToNextLevel = XpDraftConfigSO.DefaultBaseXpReq;
        private float passiveMagnetBonus;
        private float metaMagnetBonus;
        private float fallbackDamageBonus;
        private int pendingMetaEssence;
        private int pendingDraftCount;
        private bool isDraftOpen;
        private Vector2 fallbackPlayerPosition;

        /// <inheritdoc />
        public event Action<IReadOnlyList<DraftCardDefinition>, int> OnDraftPresented;

        /// <inheritdoc />
        public event Action OnDraftClosed;

        /// <inheritdoc />
        public event Action OnDraftAborted;

        /// <inheritdoc />
        public int CurrentXp => currentXp;

        /// <inheritdoc />
        public int CurrentLevel => currentLevel;

        /// <inheritdoc />
        public int XpToNextLevel => xpToNextLevel;

        /// <inheritdoc />
        public float FallbackDamageBonus =>
            autoWeaponService != null ? Mathf.Clamp(autoWeaponService.FallbackDamageBonus, 0f, MaxFallbackDamageBonus) : fallbackDamageBonus;

        /// <inheritdoc />
        public int PendingMetaEssence => pendingMetaEssence;

        /// <inheritdoc />
        public int PendingDraftCount => pendingDraftCount;

        /// <inheritdoc />
        public bool IsDraftOpen => isDraftOpen;

        /// <inheritdoc />
        public IReadOnlyList<DraftCardDefinition> ActiveDraftCards => activeDraftCards;

        /// <inheritdoc />
        public float EffectivePickupRadius
        {
            get
            {
                XpDraftConfigSO activeConfig = ResolveConfig();
                return ComputeEffectivePickupRadius(
                    activeConfig.BasePickupRadius,
                    activeConfig.MaxPickupRadius,
                    passiveMagnetBonus,
                    metaMagnetBonus);
            }
        }

        /// <summary>Current passive XP magnet bonus fraction (<c>[0, 1]</c>).</summary>
        public float PassiveMagnetBonus => passiveMagnetBonus;

        /// <summary>Current meta XP magnet bonus fraction (<c>[0, 0.5]</c>).</summary>
        public float MetaMagnetBonus => metaMagnetBonus;

        private void Awake()
        {
            ResolveConfig();
            ResolveFeatureFlags();
            ResolveDraftCollaborators();
            xpToNextLevel = ComputeXpToNextLevel(currentLevel);
            ApplyGemSpritesToPool();
        }

        private void Start()
        {
            if (!hasAppliedGemSprites)
            {
                ApplyGemSpritesToPool();
            }
        }

        private void OnEnable()
        {
            SubscribeToBusEvents();
        }

        private void OnDisable()
        {
            UnsubscribeFromBusEvents();
        }

        private void OnDestroy()
        {
            UnsubscribeFromBusEvents();
            OnDraftPresented = null;
            OnDraftClosed = null;
            OnDraftAborted = null;

            if (ownsRuntimeConfig && config != null)
            {
                DestroyScriptableAsset(config);
                config = null;
                ownsRuntimeConfig = false;
            }

            if (ownsRuntimeFeatureFlags && featureFlags != null)
            {
                DestroyScriptableAsset(featureFlags);
                featureFlags = null;
                ownsRuntimeFeatureFlags = false;
            }
        }

        /// <inheritdoc />
        public void Configure(
            ObjectPoolService targetPoolService,
            Transform targetPlayerTransform = null,
            XpDraftConfigSO targetConfig = null,
            Sprite smallSpriteOverride = null,
            Sprite largeSpriteOverride = null)
        {
            if (poolService != targetPoolService)
            {
                poolService = targetPoolService;
                hasAppliedGemSprites = false;
            }

            if (targetPlayerTransform != null)
            {
                playerTransform = targetPlayerTransform;
            }

            if (targetConfig != null)
            {
                if (ownsRuntimeConfig && config != null && config != targetConfig)
                {
                    DestroyScriptableAsset(config);
                }

                config = targetConfig;
                ownsRuntimeConfig = false;
                hasAppliedGemSprites = false;
            }

            if (smallSpriteOverride != null)
            {
                smallTierSpriteOverride = smallSpriteOverride;
                hasAppliedGemSprites = false;
            }

            if (largeSpriteOverride != null)
            {
                largeTierSpriteOverride = largeSpriteOverride;
                hasAppliedGemSprites = false;
            }

            ResolveConfig();
            xpToNextLevel = ComputeXpToNextLevel(currentLevel);
            ApplyGemSpritesToPool();
            if (isActiveAndEnabled)
            {
                SubscribeToBusEvents();
            }
        }

        /// <inheritdoc />
        public void ConfigureDraftDependencies(
            IHealthDamageService targetHealthService,
            IAutoWeaponService targetAutoWeaponService,
            RunFeatureFlags targetFeatureFlags = null,
            RunStateManager targetRunStateManager = null)
        {
            healthService = targetHealthService;
            autoWeaponService = targetAutoWeaponService;
            if (targetRunStateManager != null)
            {
                runStateManager = targetRunStateManager;
            }

            if (targetFeatureFlags != null)
            {
                if (ownsRuntimeFeatureFlags && featureFlags != null && featureFlags != targetFeatureFlags)
                {
                    DestroyScriptableAsset(featureFlags);
                }

                featureFlags = targetFeatureFlags;
                ownsRuntimeFeatureFlags = false;
            }
            else
            {
                ResolveFeatureFlags();
            }

            if (isActiveAndEnabled)
            {
                SubscribeToBusEvents();
            }
        }

        /// <inheritdoc />
        public void SetMagnetBonuses(float passiveBonus, float metaBonus)
        {
            passiveMagnetBonus = Mathf.Clamp01(passiveBonus);
            metaMagnetBonus = Mathf.Clamp(metaBonus, 0f, 0.5f);
        }

        /// <summary>
        /// Updates the passive XP magnet bonus fraction (<c>[0, 1]</c>) while preserving <see cref="MetaMagnetBonus"/>.
        /// </summary>
        /// <param name="passiveBonus">Additive passive magnet bonus fraction (e.g. <c>0.50f</c> for Soul Magnet Lv2).</param>
        public void SetPassiveMagnetBonus(float passiveBonus)
        {
            passiveMagnetBonus = float.IsNaN(passiveBonus) || float.IsInfinity(passiveBonus)
                ? 0f
                : Mathf.Clamp01(passiveBonus);
        }

        /// <inheritdoc />
        public void SetPlayerPosition(Vector2 position)
        {
            fallbackPlayerPosition = position;
        }

        /// <inheritdoc />
        public void AddXp(int amount)
        {
            if (amount <= 0)
            {
                return;
            }

            ResolveDraftCollaborators();

            if (runStateManager == null)
            {
                currentXp += amount;
                GameEventBus.RaiseXpChanged(new XpChangedEvent(currentXp, xpToNextLevel, currentLevel, amount));
                return;
            }

            if (IsPlayerDead())
            {
                AbortDraftQueue(triggerDefeat: true);
                return;
            }

            if (IsRunBlockedFromDrafting())
            {
                AbortDraftQueue(triggerDefeat: false);
                return;
            }

            currentXp += amount;
            while (currentXp >= xpToNextLevel)
            {
                currentXp -= xpToNextLevel;
                currentLevel++;
                xpToNextLevel = ComputeXpToNextLevel(currentLevel);
                pendingDraftCount++;
            }

            GameEventBus.RaiseXpChanged(new XpChangedEvent(currentXp, xpToNextLevel, currentLevel, amount));

            if (pendingDraftCount > 0 && !isDraftOpen)
            {
                OpenNextDraftFromQueue();
            }
        }

        /// <summary>
        /// Directly sets the player's run level (<c>1..99</c>) for Admin Tool testing without opening a Draft popup.
        /// </summary>
        public void SetLevelAdmin(int targetLevel)
        {
            int clamped = Mathf.Clamp(targetLevel, 1, 99);
            currentLevel = clamped;
            currentXp = 0;
            xpToNextLevel = ComputeXpToNextLevel(currentLevel);
            GameEventBus.RaiseXpChanged(new XpChangedEvent(currentXp, xpToNextLevel, currentLevel, 0));
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            bool wasDraftOpen = isDraftOpen;
            currentLevel = 1;
            currentXp = 0;
            passiveMagnetBonus = 0f;
            fallbackDamageBonus = 0f;
            pendingMetaEssence = 0;
            pendingDraftCount = 0;
            isDraftOpen = false;
            activeDraftCards.Clear();
            xpToNextLevel = ComputeXpToNextLevel(1);
            fallbackPlayerPosition = Vector2.zero;

            if (wasDraftOpen)
            {
                OnDraftClosed?.Invoke();
            }
        }

        /// <summary>
        /// Rolls up to 3 non-duplicate level-up choices enforcing the <c>4+4</c> max Lv3 slot cap,
        /// guaranteeing <c>&gt;= 1</c> owned upgrade when eligible, and appending MVP/Alpha Fallback cards
        /// whenever fewer than <c>3</c> regular candidates remain (<c>Story 4-2</c>, <c>TR-xp-draft-002</c>).
        /// </summary>
        public IReadOnlyList<DraftCardDefinition> RollDraftCards(int? randomSeed = null)
        {
            ResolveDraftCollaborators();
            int ownedWeapons = autoWeaponService != null ? autoWeaponService.OwnedWeaponCount : 0;
            int ownedPassives = autoWeaponService != null ? autoWeaponService.OwnedPassiveCount : 0;
            IReadOnlyList<DraftCardDefinition> source = autoWeaponService != null ? autoWeaponService.GetEligibleUpgrades() : null;
            return RollDraftCards(ownedWeapons, ownedPassives, source, randomSeed);
        }

        /// <inheritdoc />
        public IReadOnlyList<DraftCardDefinition> RollDraftCards(
            int ownedWeaponCount,
            int ownedPassiveCount,
            IReadOnlyList<DraftCardDefinition> candidateSource = null,
            int? randomSeed = null)
        {
            ownedCandidates.Clear();
            newCandidates.Clear();
            rolledCards.Clear();
            seenCardIds.Clear();

            int clampedWeapons = Mathf.Clamp(ownedWeaponCount, 0, MaxWeaponSlots);
            int clampedPassives = Mathf.Clamp(ownedPassiveCount, 0, MaxPassiveSlots);

            if (candidateSource != null)
            {
                for (int i = 0; i < candidateSource.Count; i++)
                {
                    DraftCardDefinition candidate = candidateSource[i];
                    if (!IsEligibleRegularCandidate(candidate, clampedWeapons, clampedPassives))
                    {
                        continue;
                    }

                    if (!seenCardIds.Add(candidate.CardId))
                    {
                        continue;
                    }

                    if (candidate.IsOwned)
                    {
                        ownedCandidates.Add(candidate);
                    }
                    else
                    {
                        newCandidates.Add(candidate);
                    }
                }
            }

            System.Random rng = randomSeed.HasValue ? new System.Random(randomSeed.Value) : defaultRng;

            // Guarantee >= 1 owned upgrade card whenever any owned item below Lv3 is eligible (Pillar 3).
            if (ownedCandidates.Count > 0)
            {
                int ownedIndex = rng.Next(0, ownedCandidates.Count);
                rolledCards.Add(ownedCandidates[ownedIndex]);
                RemoveSwapBack(ownedCandidates, ownedIndex);
            }

            // Merge remaining owned + new candidates cleanly inside ownedCandidates without allocating a new list.
            for (int i = 0; i < newCandidates.Count; i++)
            {
                ownedCandidates.Add(newCandidates[i]);
            }

            while (rolledCards.Count < DraftCardChoiceCount && ownedCandidates.Count > 0)
            {
                int pickIndex = rng.Next(0, ownedCandidates.Count);
                rolledCards.Add(ownedCandidates[pickIndex]);
                RemoveSwapBack(ownedCandidates, pickIndex);
            }

            // Fill remaining slots (or present 2 clean MVP Fallback cards when 0 regular upgrades exist).
            AppendFallbackCardsIfNeeded();
            return rolledCards;
        }

        /// <inheritdoc />
        public void ApplyDraftChoice(DraftCardDefinition card)
        {
            ResolveDraftCollaborators();

            switch (card.Kind)
            {
                case DraftCardKind.WeaponUpgrade:
                case DraftCardKind.PassiveUpgrade:
                    autoWeaponService?.ApplyUpgradeChoice(card.CardId);
                    break;

                case DraftCardKind.FallbackHeal:
                    healthService?.ApplyHeal(FallbackHealAmount);
                    break;

                case DraftCardKind.FallbackDamage:
                    fallbackDamageBonus = Mathf.Clamp(fallbackDamageBonus + FallbackDamageStep, 0f, MaxFallbackDamageBonus);
                    autoWeaponService?.ApplyFallbackDamageBonus(FallbackDamageStep);
                    break;

                case DraftCardKind.FallbackEssence:
                    if (ResolveFeatureFlags().MetaProgressionEnabled)
                    {
                        pendingMetaEssence += FallbackEssenceAmount;
                    }

                    break;
            }
        }

        /// <inheritdoc />
        public bool TrySelectDraftCard(int cardIndex, int? nextRollSeed = null)
        {
            ResolveDraftCollaborators();

            if (!isDraftOpen || cardIndex < 0 || cardIndex >= activeDraftCards.Count)
            {
                return false;
            }

            if (IsPlayerDead())
            {
                AbortDraftQueue(triggerDefeat: true);
                return false;
            }

            if (IsRunBlockedFromDrafting())
            {
                AbortDraftQueue(triggerDefeat: false);
                return false;
            }

            if (runStateManager != null && !runStateManager.IsDraftInputUnlocked)
            {
                return false;
            }

            DraftCardDefinition chosen = activeDraftCards[cardIndex];
            ApplyDraftChoice(chosen);

            if (IsPlayerDead())
            {
                AbortDraftQueue(triggerDefeat: true);
                return false;
            }

            if (IsRunBlockedFromDrafting())
            {
                AbortDraftQueue(triggerDefeat: false);
                return false;
            }

            pendingDraftCount = Mathf.Max(0, pendingDraftCount - 1);
            if (pendingDraftCount > 0)
            {
                runStateManager?.ResetDraftInputGuard();
                PresentCurrentDraftCards(nextRollSeed);
                return true;
            }

            isDraftOpen = false;
            activeDraftCards.Clear();
            OnDraftClosed?.Invoke();
            runStateManager?.NotifyDraftFinished();
            healthService?.ActivatePostDraftGrace(PostDraftGraceSeconds);
            return true;
        }

        /// <summary>
        /// Evaluates clamped magnet attraction radius:
        /// <c>clamp(base * (1 + passive + meta), base, max)</c> within <c>[2.5, 6.5]</c>u.
        /// </summary>
        public static float ComputeEffectivePickupRadius(
            float baseRadius,
            float maxRadius,
            float passiveBonus,
            float metaBonus)
        {
            float sanitizedBase = Mathf.Clamp(baseRadius, 1.5f, 4.0f);
            float sanitizedMax = Mathf.Clamp(maxRadius, sanitizedBase, XpDraftConfigSO.DefaultMaxPickupRadius);
            float multiplier = 1f + Mathf.Max(0f, passiveBonus) + Mathf.Max(0f, metaBonus);
            return Mathf.Clamp(sanitizedBase * multiplier, sanitizedBase, sanitizedMax);
        }

        /// <summary>
        /// Evaluates current pull speed for an attracted gem:
        /// <c>min(maxPullSpeed, basePullSpeed + pullAccel * elapsed)</c> (<c>8.0 -&gt; 22.0</c> u/s).
        /// </summary>
        public static float ComputeGemPullSpeed(
            float basePullSpeed,
            float pullAccel,
            float maxPullSpeed,
            float pullElapsedTime)
        {
            float elapsed = Mathf.Max(0f, pullElapsedTime);
            return Mathf.Min(maxPullSpeed, basePullSpeed + pullAccel * elapsed);
        }

        /// <summary>
        /// Pure curve helper evaluating <c>xp_to_next_level</c> for <paramref name="level"/> with safe floor <c>&gt;= 10</c>.
        /// </summary>
        public static int EvaluateXpToNextLevel(int level, int baseXpReq, int linearXpStep, float curveXpCoeff)
        {
            int clampedLevel = Mathf.Max(1, level);
            int clampedBase = Mathf.Max(5, baseXpReq);
            int clampedStep = Mathf.Max(0, linearXpStep);
            float clampedCoeff = Mathf.Max(0f, curveXpCoeff);
            int levelOffset = clampedLevel - 1;

            float raw = clampedBase + levelOffset * clampedStep + Mathf.Pow(levelOffset, 1.35f) * clampedCoeff;
            return Mathf.Max(10, Mathf.RoundToInt(raw));
        }

        /// <summary>
        /// Computes XP required to advance from <paramref name="level"/> using the active config curve (minimum <c>10</c>).
        /// </summary>
        public int ComputeXpToNextLevel(int level)
        {
            XpDraftConfigSO activeConfig = ResolveConfig();
            return EvaluateXpToNextLevel(level, activeConfig.BaseXpReq, activeConfig.LinearXpStep, activeConfig.CurveXpCoeff);
        }

        /// <inheritdoc />
        public void TickXp(float dt)
        {
            float stepDt = SimulationCoordinator.ClampDeltaTime(dt);
            if (stepDt <= 0f || poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            XpDraftConfigSO activeConfig = ResolveConfig();
            float effectiveRadius = ComputeEffectivePickupRadius(
                activeConfig.BasePickupRadius,
                activeConfig.MaxPickupRadius,
                passiveMagnetBonus,
                metaMagnetBonus);

            float pickupRadiusSqr = effectiveRadius * effectiveRadius;
            float collectRadius = activeConfig.GemCollectRadius;
            float collectRadiusSqr = collectRadius * collectRadius;
            float basePullSpeed = activeConfig.GemBasePullSpeed;
            float pullAccel = activeConfig.GemPullAccel;
            float maxPullSpeed = activeConfig.GemMaxPullSpeed;

            Vector2 playerPos = ResolvePlayerPosition();

            // Iterate backwards so swap-back removal in ObjectPoolService.Release(handle) preserves unvisited slots cleanly.
            for (int i = poolService.ActiveGemCount - 1; i >= 0; i--)
            {
                if (!poolService.TryGetActiveGemAt(i, out PooledXpGem gem, out PoolHandle handle) || gem == null)
                {
                    continue;
                }

                Vector3 pos3 = gem.transform.position;
                Vector2 gemPos = new Vector2(pos3.x, pos3.y);
                float dx = playerPos.x - gemPos.x;
                float dy = playerPos.y - gemPos.y;
                float sqrDist = dx * dx + dy * dy;

                if (!gem.IsAttracted && sqrDist <= pickupRadiusSqr)
                {
                    gem.BeginAttraction();
                }

                if (!gem.IsAttracted)
                {
                    continue;
                }

                if (sqrDist <= collectRadiusSqr)
                {
                    CollectGem(gem, handle);
                    continue;
                }

                float speed = ComputeGemPullSpeed(basePullSpeed, pullAccel, maxPullSpeed, gem.PullElapsedTime);
                Vector2 nextPos = Vector2.MoveTowards(gemPos, playerPos, speed * stepDt);
                gem.transform.position = new Vector3(nextPos.x, nextPos.y, pos3.z);
                gem.AdvancePullElapsed(stepDt);

                float postDx = playerPos.x - nextPos.x;
                float postDy = playerPos.y - nextPos.y;
                if (postDx * postDx + postDy * postDy <= collectRadiusSqr)
                {
                    CollectGem(gem, handle);
                }
            }
        }

        private void CollectGem(PooledXpGem gem, PoolHandle handle)
        {
            int xpGained = gem.XpAmount;
            if (poolService.Release(handle) && xpGained > 0)
            {
                AddXp(xpGained);
            }
        }

        private void HandleEnemyKilled(EnemyKilledEvent killedEvent)
        {
            if (poolService == null || !poolService.IsInitialized || killedEvent.XpValue <= 0)
            {
                return;
            }

            if (!hasAppliedGemSprites)
            {
                ApplyGemSpritesToPool();
            }

            poolService.SpawnOrMergeGem(
                killedEvent.Position,
                killedEvent.XpValue,
                out int directOverflowXp,
                out _,
                out PooledXpGem primaryGem);

            if (primaryGem != null && primaryGem.SmallTierSprite == null)
            {
                ResolveTierSprites(out Sprite smallSprite, out Sprite largeSprite);
                if (smallSprite != null || largeSprite != null)
                {
                    primaryGem.ConfigureTierSprites(smallSprite, largeSprite);
                }
            }

            if (directOverflowXp > 0)
            {
                AddXp(directOverflowXp);
            }
        }

        private void SubscribeToBusEvents()
        {
            GameEventBus.OnEnemyKilled -= HandleEnemyKilled;
            GameEventBus.OnEnemyKilled += HandleEnemyKilled;
            GameEventBus.OnPlayerDied -= HandlePlayerDied;
            GameEventBus.OnPlayerDied += HandlePlayerDied;
        }

        private void UnsubscribeFromBusEvents()
        {
            GameEventBus.OnEnemyKilled -= HandleEnemyKilled;
            GameEventBus.OnPlayerDied -= HandlePlayerDied;
        }

        private void HandlePlayerDied()
        {
            AbortDraftQueue(triggerDefeat: true);
        }

        private bool IsPlayerDead()
        {
            return (healthService != null && healthService.IsDead)
                || (runStateManager != null && runStateManager.CurrentPhase == RunPhase.Defeat);
        }

        private bool IsRunBlockedFromDrafting()
        {
            return runStateManager != null
                && (runStateManager.CurrentPhase == RunPhase.Victory || runStateManager.CurrentPhase == RunPhase.Title);
        }

        private void OpenNextDraftFromQueue(int? randomSeed = null)
        {
            if (IsPlayerDead())
            {
                AbortDraftQueue(triggerDefeat: true);
                return;
            }

            if (runStateManager == null || IsRunBlockedFromDrafting())
            {
                AbortDraftQueue(triggerDefeat: false);
                return;
            }

            runStateManager.RequestDraftPause();
            if (runStateManager.CurrentPhase != RunPhase.Drafting)
            {
                AbortDraftQueue(triggerDefeat: IsPlayerDead());
                return;
            }

            isDraftOpen = true;
            PresentCurrentDraftCards(randomSeed);
        }

        private void PresentCurrentDraftCards(int? randomSeed = null)
        {
            activeDraftCards.Clear();
            IReadOnlyList<DraftCardDefinition> nextRoll = RollDraftCards(randomSeed);
            for (int i = 0; i < nextRoll.Count; i++)
            {
                activeDraftCards.Add(nextRoll[i]);
            }

            OnDraftPresented?.Invoke(activeDraftCards, pendingDraftCount);
        }

        private void AbortDraftQueue(bool triggerDefeat)
        {
            bool hadDraft = isDraftOpen || pendingDraftCount > 0;
            pendingDraftCount = 0;
            isDraftOpen = false;
            activeDraftCards.Clear();

            if (triggerDefeat)
            {
                runStateManager?.TriggerDefeat();
            }

            if (hadDraft)
            {
                OnDraftAborted?.Invoke();
                OnDraftClosed?.Invoke();
            }
        }

        private XpDraftConfigSO ResolveConfig()
        {
            if (config == null)
            {
                config = XpDraftConfigSO.CreateRuntimeDefault(smallTierSpriteOverride, largeTierSpriteOverride);
                ownsRuntimeConfig = true;
            }

            return config;
        }

        private void ResolveTierSprites(out Sprite smallSprite, out Sprite largeSprite)
        {
            XpDraftConfigSO activeConfig = ResolveConfig();
            smallSprite = smallTierSpriteOverride != null ? smallTierSpriteOverride : activeConfig.SmallTierGemSprite;
            largeSprite = largeTierSpriteOverride != null ? largeTierSpriteOverride : activeConfig.LargeTierGemSprite;
        }

        private void ApplyGemSpritesToPool()
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            ResolveTierSprites(out Sprite smallSprite, out Sprite largeSprite);
            if (smallSprite != null || largeSprite != null)
            {
                poolService.ConfigureGemTierSprites(smallSprite, largeSprite);
                hasAppliedGemSprites = true;
            }
        }

        private Vector2 ResolvePlayerPosition()
        {
            if (playerTransform != null)
            {
                Vector3 pos = playerTransform.position;
                return new Vector2(pos.x, pos.y);
            }

            return fallbackPlayerPosition;
        }

        private RunFeatureFlags ResolveFeatureFlags()
        {
            if (featureFlags == null)
            {
                featureFlags = RunFeatureFlags.CreateRuntimeInstance();
                ownsRuntimeFeatureFlags = true;
            }

            return featureFlags;
        }

        private void ResolveDraftCollaborators()
        {
            if (healthService == null && healthServiceBehaviour is IHealthDamageService resolvedHealth)
            {
                healthService = resolvedHealth;
            }

            if (autoWeaponService == null && autoWeaponServiceBehaviour is IAutoWeaponService resolvedWeapon)
            {
                autoWeaponService = resolvedWeapon;
            }
        }

        private static bool IsEligibleRegularCandidate(
            DraftCardDefinition candidate,
            int ownedWeaponCount,
            int ownedPassiveCount)
        {
            if (string.IsNullOrEmpty(candidate.CardId) || candidate.IsFallback)
            {
                return false;
            }

            int effectiveMax = candidate.MaxLevel > 0 ? Mathf.Min(candidate.MaxLevel, MaxUpgradeLevel) : MaxUpgradeLevel;
            if (candidate.CurrentLevel >= effectiveMax || candidate.NextLevel > effectiveMax)
            {
                return false;
            }

            if (!candidate.IsOwned)
            {
                if (candidate.Category == UpgradeSlotCategory.Weapon && ownedWeaponCount >= MaxWeaponSlots)
                {
                    return false;
                }

                if (candidate.Category == UpgradeSlotCategory.Passive && ownedPassiveCount >= MaxPassiveSlots)
                {
                    return false;
                }
            }

            return true;
        }

        private static void RemoveSwapBack(List<DraftCardDefinition> list, int index)
        {
            int lastIndex = list.Count - 1;
            if (index < lastIndex)
            {
                list[index] = list[lastIndex];
            }

            list.RemoveAt(lastIndex);
        }

        private void AppendFallbackCardsIfNeeded()
        {
            if (rolledCards.Count >= DraftCardChoiceCount)
            {
                return;
            }

            DraftCardDefinition healCard = DraftCardDefinition.CreateFallbackHeal20();
            if (seenCardIds.Add(healCard.CardId))
            {
                rolledCards.Add(healCard);
            }

            if (rolledCards.Count < DraftCardChoiceCount)
            {
                DraftCardDefinition damageCard = DraftCardDefinition.CreateFallbackDamageBonus8Pct();
                if (seenCardIds.Add(damageCard.CardId))
                {
                    rolledCards.Add(damageCard);
                }
            }

            if (rolledCards.Count < DraftCardChoiceCount && ResolveFeatureFlags().MetaProgressionEnabled)
            {
                DraftCardDefinition essenceCard = DraftCardDefinition.CreateFallbackEssence15();
                if (seenCardIds.Add(essenceCard.CardId))
                {
                    rolledCards.Add(essenceCard);
                }
            }
        }

        private static void DestroyScriptableAsset(ScriptableObject asset)
        {
            if (Application.isPlaying)
            {
                Destroy(asset);
            }
            else
            {
                DestroyImmediate(asset);
            }
        }
    }
}
