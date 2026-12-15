using System.Collections;
using System.Collections.Generic;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode.XpDraft
{
    /// <summary>
    /// PlayMode integration suite for Story 4-1 (<c>TR-xp-draft-001</c>, <c>ADR-0002</c>, <c>ADR-0004</c>):
    /// sole <see cref="GameEventBus.OnEnemyKilled"/> drop routing into <see cref="ObjectPoolService.SpawnOrMergeGem"/>,
    /// <c>80</c>-gem cap merging, <c>[2.5, 6.5]</c>u magnet attraction accelerating <c>8.0 -&gt; 22.0</c> u/s,
    /// 2-tier sprites (&lt; 10 vs &gt;= 10 XP) with <c>0</c> <see cref="Light2D"/> / physics components, and <c>0 B</c> main-thread GC.
    /// </summary>
    public sealed class XpGemMagnetAndMergeTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private int observedEnemyKilledCount;
        private int observedXpChangedCount;
        private XpChangedEvent lastXpChanged;

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ClearAllListeners();
            observedEnemyKilledCount = 0;
            observedXpChangedCount = 0;
            lastXpChanged = default;
        }

        [TearDown]
        public void TearDown()
        {
            GameEventBus.ClearAllListeners();

            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                Object target = spawnedObjects[i];
                if (target != null)
                {
                    Object.DestroyImmediate(target);
                }
            }

            spawnedObjects.Clear();
        }

        /// <summary>
        /// AC-1 Drop Listener &amp; Eviction Separation: verifies <see cref="XpDraftService"/> is idempotently
        /// wired as the <see cref="GameEventBus.OnEnemyKilled"/> drop listener and regular-enemy pool eviction never drops gems.
        /// </summary>
        [UnityTest]
        public IEnumerator HandleEnemyKilled_SingleDropAndEviction_SpawnsOneGemAndIgnoresEviction()
        {
            CreateHarness(
                out ObjectPoolService poolService,
                out XpDraftService xpService,
                out _,
                out _,
                out _,
                out _,
                out _);

            // Re-configure redundantly to ensure subscription stays single-shot.
            xpService.Configure(poolService);
            GameEventBus.OnEnemyKilled += HandleEnemyKilled;
            yield return null;

            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Bat, new Vector2(5f, 3f), 4));

            Assert.AreEqual(1, observedEnemyKilledCount);
            Assert.AreEqual(1, poolService.ActiveGemCount, "One kill must spawn exactly one gem.");
            Assert.IsTrue(poolService.TryGetActiveGemAt(0, out PooledXpGem gem, out _));
            Assert.AreEqual(4, gem.XpAmount);
            Assert.AreEqual(new Vector2(5f, 3f), (Vector2)gem.transform.position);

            // Fill regular enemies to 115 cap and acquire 116th regular enemy to trigger farthest eviction.
            EnemyConfigSO batConfig = EnemyConfigSO.CreateRuntimeInstance(EnemyType.Bat, 20f, 3f, 5, xp: 3, priority: false);
            spawnedObjects.Add(batConfig);

            for (int i = 0; i < PoolConfigSO.DefaultMaxActiveEnemies - PoolConfigSO.DefaultEliteReservedSlots; i++)
            {
                poolService.AcquireEnemy(batConfig, new Vector2(i + 1f, 0f));
            }

            int gemsBeforeEviction = poolService.ActiveGemCount;
            poolService.AcquireEnemy(batConfig, new Vector2(0.5f, 0f));

            Assert.AreEqual(1, observedEnemyKilledCount, "Eviction must never emit GameEventBus.OnEnemyKilled.");
            Assert.AreEqual(gemsBeforeEviction, poolService.ActiveGemCount, "Eviction must never drop XP gems.");
        }

        /// <summary>
        /// AC-1 Merge Cap 80 &amp; Tier Upgrade: verifies at <c>80/80</c> active gems, dropping <c>5</c> XP near a <c>12</c> XP gem
        /// preserves <c>80</c> active slots and upgrades that gem to <c>17</c> XP, and merging <c>9</c> into <c>1</c> (<c>10</c> XP) flips sprites.
        /// </summary>
        [UnityTest]
        public IEnumerator SpawnOrMergeGem_At80ActiveCap_MergesNearestGemWithoutExceeding80()
        {
            CreateHarness(
                out ObjectPoolService poolService,
                out XpDraftService _,
                out _,
                out _,
                out _,
                out Sprite smallSprite,
                out Sprite largeSprite);
            yield return null;

            // Fill 79 distant 1-XP gems and 1 nearby 12-XP gem at (10, 0).
            for (int i = 0; i < 79; i++)
            {
                GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Bat, new Vector2(-40f - i, 20f), 1));
            }

            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Skeleton, new Vector2(10f, 0f), 12));
            Assert.AreEqual(80, poolService.ActiveGemCount);
            Assert.IsTrue(poolService.TryGetActiveGemAt(79, out PooledXpGem target12Gem, out _));
            Assert.AreEqual(12, target12Gem.XpAmount);
            Assert.AreSame(largeSprite, target12Gem.SpriteRenderer.sprite);

            // Drop 5 XP next to (10, 0) via OnEnemyKilled -> must merge 12 + 5 = 17 XP and keep 80 active gems.
            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Bat, new Vector2(10.2f, 0.1f), 5));

            Assert.AreEqual(80, poolService.ActiveGemCount);
            Assert.AreEqual(17, target12Gem.XpAmount);
            Assert.AreSame(largeSprite, target12Gem.SpriteRenderer.sprite);

            // Also verify < 10 XP gem transitions to >= 10 large sprite on merge.
            Assert.IsTrue(poolService.TryGetActiveGemAt(0, out PooledXpGem shardGem, out _));
            Assert.AreSame(smallSprite, shardGem.SpriteRenderer.sprite);
            shardGem.TryAddXp(9);
            Assert.AreEqual(10, shardGem.XpAmount);
            Assert.AreSame(largeSprite, shardGem.SpriteRenderer.sprite);
        }

        /// <summary>
        /// AC-2 Magnet Pickup &amp; 22.0 u/s Catch-Up: verifies <see cref="XpDraftService.EffectivePickupRadius"/> clamps to
        /// <c>[2.5, 6.5]</c>u, a gem within <c>2.5</c>u enters <c>Attracted</c>, accelerates up to <c>22.0</c> u/s,
        /// catches a player fleeing at max <c>11.0</c> u/s, collects at <c>&lt;= 0.4</c>u, adds XP, and returns to pool.
        /// </summary>
        [UnityTest]
        public IEnumerator TickXp_PlayerMovingAt11Ups_AttractedGemAcceleratesUpTo22UpsAndCollects()
        {
            CreateHarness(
                out ObjectPoolService poolService,
                out XpDraftService xpService,
                out SimulationCoordinator coordinator,
                out _,
                out Transform playerTransform,
                out _,
                out _);

            GameEventBus.OnXpChanged += HandleXpChanged;
            yield return null;

            // Verify magnet radius clamping across passive/meta bonuses [2.5, 6.5]u.
            Assert.AreEqual(2.5f, xpService.EffectivePickupRadius, 0.001f);
            xpService.SetMagnetBonuses(passiveBonus: 0.4f, metaBonus: 0.1f);
            Assert.AreEqual(3.75f, xpService.EffectivePickupRadius, 0.001f);
            xpService.SetMagnetBonuses(passiveBonus: 1.0f, metaBonus: 0.5f);
            Assert.AreEqual(6.25f, xpService.EffectivePickupRadius, 0.001f);
            Assert.AreEqual(6.5f, XpDraftService.ComputeEffectivePickupRadius(3.0f, 6.5f, 1.0f, 0.5f), 0.001f);
            xpService.SetMagnetBonuses(passiveBonus: 0f, metaBonus: 0f);
            Assert.AreEqual(2.5f, xpService.EffectivePickupRadius, 0.001f);

            // Verify formula progression 8.0 -> 16.4 (@0.3s) -> 22.0 (@0.5s).
            Assert.AreEqual(8.0f, XpDraftService.ComputeGemPullSpeed(8f, 28f, 22f, 0f), 0.001f);
            Assert.AreEqual(16.4f, XpDraftService.ComputeGemPullSpeed(8f, 28f, 22f, 0.3f), 0.001f);
            Assert.AreEqual(22.0f, XpDraftService.ComputeGemPullSpeed(8f, 28f, 22f, 0.5f), 0.001f);

            // Spawn gem 2.4u behind player along -X while player flees toward +X at max 11.0 u/s.
            playerTransform.position = Vector3.zero;
            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Skeleton, new Vector2(-2.4f, 0f), 15));
            Assert.AreEqual(1, poolService.ActiveGemCount);
            Assert.IsTrue(poolService.TryGetActiveGemAt(0, out PooledXpGem gem, out _));

            const float dt = 0.05f;
            float elapsed = 0f;
            bool wasAttracted = false;

            // Up to 1.5s simulation should be more than enough once speed climbs past 11.0 u/s to 22.0 u/s.
            while (poolService.ActiveGemCount > 0 && elapsed < 1.5f)
            {
                coordinator.StepSimulation(dt, bypassStateCheck: true);
                elapsed += dt;

                if (gem.IsAttracted)
                {
                    wasAttracted = true;
                }

                if (poolService.ActiveGemCount > 0)
                {
                    playerTransform.position += new Vector3(11.0f * dt, 0f, 0f);
                }
            }

            Assert.IsTrue(wasAttracted, "Gem within <= 2.5u must transition to Attracted.");
            Assert.AreEqual(0, poolService.ActiveGemCount, "Attracted gem must overtake 11.0 u/s player and return to pool.");
            Assert.AreEqual(15, xpService.CurrentXp);
            Assert.AreEqual(1, observedXpChangedCount);
            Assert.AreEqual(15, lastXpChanged.CurrentXp);
            Assert.AreEqual(15, lastXpChanged.DeltaXp);
        }

        /// <summary>
        /// AC-3 2-Tier Sprites &amp; Zero Light2D/Box2D: verifies &lt; 10 vs &gt;= 10 XP tier assignment and confirms
        /// every pooled gem instance across all 80 slots carries 0 Light2D, 0 Collider2D, and 0 Rigidbody2D components.
        /// </summary>
        [UnityTest]
        public IEnumerator PooledXpGem_TwoTierVisuals_HaveZeroLight2DAndZeroPhysicsComponents()
        {
            CreateHarness(
                out ObjectPoolService poolService,
                out XpDraftService _,
                out _,
                out _,
                out _,
                out Sprite smallSprite,
                out Sprite largeSprite);
            yield return null;

            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Bat, new Vector2(-1f, 0f), 9));
            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.PumpkinGhoul, new Vector2(1f, 0f), 10));

            Assert.AreEqual(2, poolService.ActiveGemCount);
            Assert.IsTrue(poolService.TryGetActiveGemAt(0, out PooledXpGem gem9, out PoolHandle handle9));
            Assert.IsTrue(poolService.TryGetActiveGemAt(1, out PooledXpGem gem10, out _));

            Assert.IsFalse(gem9.IsLargeTier);
            Assert.AreSame(smallSprite, gem9.SpriteRenderer.sprite);

            Assert.IsTrue(gem10.IsLargeTier);
            Assert.AreSame(largeSprite, gem10.SpriteRenderer.sprite);

            // Releasing resets attraction/XP/default sprite cleanly.
            gem9.BeginAttraction();
            gem9.AdvancePullElapsed(0.25f);
            Assert.IsTrue(poolService.Release(handle9));
            Assert.IsFalse(gem9.IsAttracted);
            Assert.AreEqual(0f, gem9.PullElapsedTime, 0.0001f);
            Assert.AreEqual(0, gem9.XpAmount);
            Assert.AreSame(smallSprite, gem9.SpriteRenderer.sprite);

            // Re-spawn 80 gems and inspect every pooled GameObject in the scene hierarchy for forbidden components.
            PooledXpGem[] allGems = Object.FindObjectsByType<PooledXpGem>(FindObjectsInactive.Include);

            Assert.GreaterOrEqual(allGems.Length, PoolConfigSO.DefaultMaxActiveGems);
            for (int i = 0; i < allGems.Length; i++)
            {
                PooledXpGem g = allGems[i];
                Assert.AreEqual(0, g.GetComponentsInChildren<Light2D>(true).Length,
                    $"Gem '{g.name}' must carry 0 Light2D components (ADR-0004).");
                Assert.AreEqual(0, g.GetComponentsInChildren<Collider2D>(true).Length,
                    $"Gem '{g.name}' must carry 0 Collider2D components (ADR-0001).");
                Assert.AreEqual(0, g.GetComponentsInChildren<Rigidbody2D>(true).Length,
                    $"Gem '{g.name}' must carry 0 Rigidbody2D components (ADR-0001).");
            }
        }

        /// <summary>
        /// Zero-GC Guardrail &amp; Run Reset: verifies ticking 80 active gems inside <see cref="SimulationCoordinator"/>
        /// incurs 0 B main-thread GC allocations and resets cleanly via <see cref="RunLifecycleController.ResetRun"/>.
        /// </summary>
        [UnityTest]
        public IEnumerator TickXp_With80ActiveGems_AllocatesZeroBytesOnMainThreadAndResetsRun()
        {
            CreateHarness(
                out ObjectPoolService poolService,
                out XpDraftService xpService,
                out SimulationCoordinator coordinator,
                out RunLifecycleController lifecycle,
                out Transform playerTransform,
                out _,
                out _);
            yield return null;

            playerTransform.position = Vector3.zero;
            for (int i = 0; i < PoolConfigSO.DefaultMaxActiveGems; i++)
            {
                // Place 20 gems within attraction radius (2.0u) and 60 gems outside (12..24u).
                Vector2 pos = i < 20
                    ? new Vector2(1.8f, 0.05f * i)
                    : new Vector2(12f + i * 0.2f, -4f);
                GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Bat, pos, 2));
            }

            Assert.AreEqual(80, poolService.ActiveGemCount);

            // Warm up delegate & main-thread execution once before profiling.
            coordinator.StepSimulation(0.02f, bypassStateCheck: true);

            Recorder gcRecorder = Recorder.Get("GC.Alloc");
            gcRecorder.enabled = false;
            gcRecorder.FilterToCurrentThread();
            gcRecorder.enabled = true;
            try
            {
                coordinator.StepSimulation(0.02f, bypassStateCheck: true);
            }
            finally
            {
                gcRecorder.enabled = false;
            }

            int mainThreadAllocBlocks = gcRecorder.sampleBlockCount;
            Assert.AreEqual(0, mainThreadAllocBlocks,
                $"Expected 0 main-thread GC.Alloc blocks during TickXp with 80 gems, observed {mainThreadAllocBlocks}.");

            // ResetRun releases all gems and resets XpDraftService counters cleanly.
            lifecycle.ResetRun();
            Assert.AreEqual(0, poolService.ActiveGemCount);
            Assert.AreEqual(0, xpService.CurrentXp);
            Assert.AreEqual(1, xpService.CurrentLevel);
            Assert.AreEqual(10, xpService.XpToNextLevel);
        }

        private void CreateHarness(
            out ObjectPoolService poolService,
            out XpDraftService xpService,
            out SimulationCoordinator coordinator,
            out RunLifecycleController lifecycle,
            out Transform playerTransform,
            out Sprite smallSprite,
            out Sprite largeSprite)
        {
            smallSprite = CreateSolidTestSprite(8, new Color32(46, 196, 182, 255), "SmallGem");
            largeSprite = CreateSolidTestSprite(12, new Color32(245, 196, 66, 255), "LargeGem");

            var poolHost = new GameObject("ObjectPoolService_XpTest");
            spawnedObjects.Add(poolHost);
            poolHost.SetActive(false);

            poolService = poolHost.AddComponent<ObjectPoolService>();
            PoolConfigSO poolConfig = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(poolConfig);
            poolService.Configure(poolConfig);
            poolHost.SetActive(true);
            poolService.InitializePools();

            var playerHost = new GameObject("Player_XpTest");
            spawnedObjects.Add(playerHost);
            playerTransform = playerHost.transform;
            var movement = playerHost.AddComponent<PlayerMovement>();

            var stateHost = new GameObject("RunStateManager_XpTest");
            spawnedObjects.Add(stateHost);
            var stateManager = stateHost.AddComponent<RunStateManager>();
            stateManager.Configure(movement);
            stateManager.StartPlaying();

            var coordHost = new GameObject("SimulationCoordinator_XpTest");
            spawnedObjects.Add(coordHost);
            coordinator = coordHost.AddComponent<SimulationCoordinator>();
            coordinator.Configure(stateManager);

            XpDraftConfigSO xpConfig = XpDraftConfigSO.CreateRuntimeDefault(smallSprite, largeSprite);
            spawnedObjects.Add(xpConfig);

            var xpHost = new GameObject("XpDraftService_XpTest");
            spawnedObjects.Add(xpHost);
            xpService = xpHost.AddComponent<XpDraftService>();
            xpService.Configure(poolService, playerTransform, xpConfig);

            coordinator.RegisterXp(xpService);

            var lifecycleHost = new GameObject("RunLifecycle_XpTest");
            spawnedObjects.Add(lifecycleHost);
            lifecycle = lifecycleHost.AddComponent<RunLifecycleController>();
            lifecycle.Configure(poolService);
            lifecycle.RegisterResettable(xpService);
        }

        private Sprite CreateSolidTestSprite(int size, Color32 color, string name)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = color;
            }

            tex.SetPixels32(pixels);
            tex.filterMode = FilterMode.Point;
            tex.Apply();
            spawnedObjects.Add(tex);

            Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 16f);
            sprite.name = name;
            spawnedObjects.Add(sprite);
            return sprite;
        }

        private void HandleEnemyKilled(EnemyKilledEvent evt)
        {
            observedEnemyKilledCount++;
        }

        private void HandleXpChanged(XpChangedEvent evt)
        {
            observedXpChangedCount++;
            lastXpChanged = evt;
        }
    }
}
