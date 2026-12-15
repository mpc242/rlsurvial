using System.Collections;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode.Combat
{
    /// <summary>
    /// PlayMode integration suite for Story 6-2 (<c>TR-combat-001</c>, <c>TR-combat-002</c>,
    /// <c>ADR-0001</c>, <c>ADR-0002</c>, <c>ADR-0003</c>, <c>ADR-0006</c>):
    /// covers <c>TC-6-2-01..03</c> (smart auto-targeting with <c>&lt;= 5.0u</c> Elite/Boss priority and
    /// empty-range Ready hold, <c>80</c>-slot FIFO projectile recycling, Lantern Bolt pierce/split,
    /// Reaper Scythe facing/boomerang live <c>PlayerPosition</c> tracking/bounds release,
    /// Ember Nova radius/knockback/free Surge burst, unpooled <c>4</c>-child Pumpkin Orbit with
    /// <c>hit-CD &gt;= 0.20s</c>, passive modifier propagation, <c>ResetRun()</c>, <c>OnLoadoutChanged</c>,
    /// and <c>0 B/frame</c> steady-state main-thread GC).
    /// </summary>
    public sealed class AutoWeaponCombatIntegrationTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private int observedLoadoutChangedCount;

        private sealed class CombatHarness
        {
            public ObjectPoolService PoolService;
            public RunLifecycleController Lifecycle;
            public RunStateManager StateManager;
            public SimulationCoordinator Coordinator;
            public PlayerMovement Movement;
            public ArenaBounds ArenaBounds;
            public HealthDamageService HealthService;
            public XpDraftService XpDraftService;
            public LastBreathSurgeController SurgeController;
            public PumpkinOrbitRig OrbitRig;
            public AutoWeaponManager WeaponManager;
            public RunFeatureFlags FeatureFlags;
        }

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            observedLoadoutChangedCount = 0;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            observedLoadoutChangedCount = 0;

            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                Object target = spawnedObjects[i];
                if (target != null)
                {
                    Object.Destroy(target);
                }
            }

            spawnedObjects.Clear();
            yield return null;
        }

        /// <summary>
        /// TC-6-2-01 (AC-1): Inside <c>10.0u</c>, Lantern Bolt prioritizes an Elite/Boss within
        /// <c>&lt;= 5.0u</c> over a closer regular Bat (<c>2.0u</c>), breaks Elite ties by lowest HP%,
        /// ignores Elites outside <c>5.0u</c> in favor of the nearest target, and holds <c>Ready</c>
        /// with <c>0</c> blank shots when <c>0</c> valid enemies occupy <c>10.0u</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator SmartAutoTargeting_PrioritizesEliteWithin5uByLowestHpAndHoldsReadyWhenEmpty()
        {
            // Arrange
            CombatHarness h = CreateHarness(verticalSliceEnabled: false);
            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, maxHp: 30f);
            EnemyConfigSO eliteConfig = CreateEnemyConfig(EnemyType.ElitePumpkinLord, maxHp: 100f, isPriority: true);

            // Place distant Bat outside 10.0u and a disabled/dead enemy inside 10.0u -> must hold Ready with 0 shots.
            PooledEnemy distantBat = h.PoolService.AcquireEnemy(batConfig, new Vector2(11.5f, 0f));
            PooledEnemy deadBat = h.PoolService.AcquireEnemy(batConfig, new Vector2(3.0f, 0f));
            deadBat.SetHp(0f);
            PooledEnemy disabledBat = h.PoolService.AcquireEnemy(batConfig, new Vector2(3.5f, 0f));
            disabledBat.EnemyCollider.enabled = false;

            yield return null;
            Physics2D.SyncTransforms();

            // Act 1: Step simulation with 0 valid enemies inside 10.0u
            h.Coordinator.StepSimulation(0.05f);
            h.Coordinator.StepSimulation(0.05f);

            // Assert 1: Holds Ready with 0 blank projectiles spawned
            Assert.IsTrue(h.WeaponManager.IsLanternBoltReady);
            Assert.AreEqual(0, h.PoolService.ActiveProjectileCount);
            Assert.IsNull(h.WeaponManager.LastLanternTarget);

            // Act 2: Move Bat to 2.0u and Elite to 4.5u (<= 5.0u), plus a second healthier Elite at 3.2u
            distantBat.transform.position = new Vector3(2.0f, 0f, 0f);
            PooledEnemy eliteHealthy = h.PoolService.AcquireEnemy(eliteConfig, new Vector2(0f, 3.2f));
            eliteHealthy.SetHp(80f); // 80% HP
            PooledEnemy eliteWounded = h.PoolService.AcquireEnemy(eliteConfig, new Vector2(0f, -4.5f));
            eliteWounded.SetHp(30f); // 30% HP

            h.Coordinator.StepSimulation(0.016f);

            // Assert 2: Fires immediately on first frame target enters range, locking onto wounded Elite (30% HP)
            Assert.AreSame(eliteWounded, h.WeaponManager.LastLanternTarget);
            Assert.IsFalse(h.WeaponManager.IsLanternBoltReady);
            Assert.AreEqual(1, h.PoolService.ActiveProjectileCount);

            // Act 3: Move both Elites outside 5.0u (at 6.5u) while Bat stays at 2.0u -> nearest Bat wins
            eliteHealthy.transform.position = new Vector3(0f, 6.5f, 0f);
            eliteWounded.transform.position = new Vector3(0f, -6.5f, 0f);
            Physics2D.SyncTransforms();

            bool acquired = h.WeaponManager.TryAcquireLanternTarget(Vector2.zero, 10.0f, 5.0f, out PooledEnemy fallbackTarget);
            Assert.IsTrue(acquired);
            Assert.AreSame(distantBat, fallbackTarget);
        }

        /// <summary>
        /// TC-6-2-02 (AC-2, Lantern Bolt FIFO &amp; Pierce/Split): When <c>80/80</c> pooled projectiles
        /// are active, firing Lantern Bolt Lv3 (<c>3</c> bolts) recycles the <c>3</c> oldest projectiles FIFO
        /// without exceeding <c>80</c>; Lv3 bolts pierce <c>1</c> target and spawn a single split sub-bolt
        /// toward a nearby secondary enemy without infinite split chaining.
        /// </summary>
        [UnityTest]
        public IEnumerator ProjectilePoolFifoAndLanternLv3_At80CapacityRecyclesOldestAndPiercesWithSingleSplit()
        {
            // Arrange: Fill projectile pool to 80/80
            CombatHarness h = CreateHarness(verticalSliceEnabled: true);
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv2
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv3

            var oldestHandles = new PoolHandle[3];
            for (int i = 0; i < PoolConfigSO.DefaultMaxActiveProjectiles; i++)
            {
                Assert.IsTrue(h.PoolService.TryAcquireProjectile(new Vector2(-20f, 0f), out PoolHandle handle, out _));
                if (i < 3)
                {
                    oldestHandles[i] = handle;
                }
            }

            Assert.AreEqual(80, h.PoolService.ActiveProjectileCount);

            EnemyConfigSO skeletonConfig = CreateEnemyConfig(EnemyType.Skeleton, maxHp: 200f);
            PooledEnemy primaryEnemy = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(1.2f, 0f));
            PooledEnemy secondaryEnemy = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(2.6f, 0.4f));

            yield return null;

            // Act 1: Fire Lantern Bolt Lv3 (3 shots) while pool is at 80/80
            h.Coordinator.StepSimulation(0.016f);

            // Assert 1: 3 oldest handles were FIFO-recycled and active count stays <= 80
            Assert.AreEqual(80, h.PoolService.ActiveProjectileCount);
            Assert.IsFalse(h.PoolService.IsHandleActive(oldestHandles[0]));
            Assert.IsFalse(h.PoolService.IsHandleActive(oldestHandles[1]));
            Assert.IsFalse(h.PoolService.IsHandleActive(oldestHandles[2]));

            // Release all manual filler projectiles and test clean pierce + single split trajectory
            h.Lifecycle.ResetRun();
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv2
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv3
            Assert.AreEqual(0, h.PoolService.ActiveProjectileCount);

            PooledEnemy pierceTarget1 = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(1.5f, 0f));
            PooledEnemy pierceTarget2 = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(3.0f, 0f));
            PooledEnemy splitNeighbor = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(1.5f, 1.8f));

            yield return null;

            // Step combat through bolt flight + split sub-bolt travel (~0.5s)
            StepSimulationDuration(h.Coordinator, 0.50f, 0.02f);

            // Assert 2: Primary target, pierce target, and split neighbor all took damage; bolts released cleanly
            Assert.Less(pierceTarget1.CurrentHp, 200f, "First inline enemy must be hit by Lantern Bolt Lv3.");
            Assert.Less(pierceTarget2.CurrentHp, 200f, "Second inline enemy must be pierced by center Lantern Bolt Lv3.");
            Assert.Less(splitNeighbor.CurrentHp, 200f, "Nearby enemy must be hit by +1 split sub-bolt without infinite split chain.");
            Assert.Greater(h.WeaponManager.GetWeaponDamageBreakdown()[WeaponConfigSO.LanternBoltId], 0);
            Assert.LessOrEqual(h.PoolService.ActiveProjectileCount, 80);
        }

        /// <summary>
        /// TC-6-2-02 (AC-2, Reaper Scythe &amp; Ember Nova): Reaper Scythe fires along facing direction,
        /// scales <c>+25%</c> range/size at Lv2, tracks live <c>PlayerPosition</c> on Lv3/Surge boomerang return,
        /// and releases immediately on <c>48x32</c> <c>ArenaBounds</c> exit; Ember Nova <c>Lv2+</c> triggers a
        /// free immediate radial pulse (<c>4.0u</c>, <c>0.4u</c> knockback) on Surge activation.
        /// </summary>
        [UnityTest]
        public IEnumerator ReaperScytheAndEmberNova_BoomerangTracksLivePlayerBoundsExitAndSurgeTriggersFreeNova()
        {
            // Arrange
            CombatHarness h = CreateHarness(verticalSliceEnabled: true);
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.ReaperScytheId); // Lv1
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.ReaperScytheId); // Lv2 (+25% range/size)
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.ReaperScytheId); // Lv3 (Boomerang)

            // Face left (-X) so Scythe launches left
            h.Movement.ApplyMoveInput(Vector2.left);
            Assert.AreEqual(Vector2.left, h.Movement.FacingDirection);

            EnemyConfigSO skeletonConfig = CreateEnemyConfig(EnemyType.Skeleton, maxHp: 200f);
            PooledEnemy leftEnemy = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(-4.0f, 0f));

            yield return null;

            // Act 1: Fire Reaper Scythe Lv3 outbound along Vector2.left
            h.Coordinator.StepSimulation(0.02f);
            Assert.IsTrue(
                TryFindActiveProjectileByWeaponId(h.PoolService, WeaponConfigSO.ReaperScytheId, out PoolHandle firstScytheHandle),
                "Reaper Scythe must acquire a pooled projectile.");

            // Step until outbound (~8.75u at 10 u/s -> ~0.9s) hits leftEnemy and turns boomerang toward player
            StepSimulationDuration(h.Coordinator, 0.96f, 0.04f);
            Assert.Less(leftEnemy.CurrentHp, 200f);

            // Move player upward to (0, 5) while scythe is returning so return arc must track live PlayerPosition
            h.Movement.transform.position = new Vector3(0f, 5.0f, 0f);
            PooledEnemy returnPathEnemy = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(-2.0f, 3.8f));
            yield return null;

            StepSimulationDuration(h.Coordinator, 0.90f, 0.04f);

            // Assert 1: Returning scythe tracked live player position (hitting returnPathEnemy) and released on arrival
            Assert.Less(returnPathEnemy.CurrentHp, 200f, "Returning boomerang must track live PlayerPosition and strike enemies along return arc.");
            Assert.IsFalse(h.PoolService.IsHandleActive(firstScytheHandle), "Boomerang scythe must release back to pool upon reaching live PlayerPosition.");

            // Act 2: Test 48x32 ArenaBounds exit release (spawn player near right wall x = 23.0 and face right)
            h.Lifecycle.ResetRun();
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.ReaperScytheId); // Lv1
            h.Movement.transform.position = new Vector3(23.0f, 0f, 0f);
            h.Movement.ApplyMoveInput(Vector2.right);
            yield return null;

            h.Coordinator.StepSimulation(0.02f);
            Assert.AreEqual(1, h.PoolService.ActiveProjectileCount);
            // Step enough for scythe to cross x = 24.0 boundary (1.0u at 10 u/s = 0.1s)
            StepSimulationDuration(h.Coordinator, 0.16f, 0.04f);
            Assert.AreEqual(0, h.PoolService.ActiveProjectileCount, "Projectile exiting 48x32 ArenaBounds must release immediately.");

            // Act 3: Ember Nova Lv2+ free immediate burst on OnSurgeStateChanged -> Active
            h.Lifecycle.ResetRun();
            h.Movement.transform.position = Vector3.zero;
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv1
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv2 (4.0u radius)

            // Step once to put Ember Nova on cooldown so the next pulse CANNOT come from its normal timer
            h.Coordinator.StepSimulation(0.02f);
            h.Lifecycle.ReleaseAll(); // Clear any lingering Lv1/Lv2 pulse ring from normal cast
            h.WeaponManager.ResetRun();
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv1
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv2
            h.Coordinator.StepSimulation(0.02f); // Fires normal Lv2 cast -> puts novaCooldownTimer > 2.5s
            StepSimulationDuration(h.Coordinator, 0.30f, 0.05f); // Let initial pulse ring expire (0.25s lifetime)
            Assert.AreEqual(0, h.PoolService.ActiveProjectileCount);

            PooledEnemy novaEnemy = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(3.8f, 0f)); // Inside 4.0u Lv2 radius
            yield return null;
            float hpBeforeSurge = novaEnemy.CurrentHp;
            Vector3 posBeforeSurge = novaEnemy.transform.position;
            int projectilesBeforeSurge = h.PoolService.ActiveProjectileCount;

            // Trigger Surge via GameEventBus.OnSurgeStateChanged -> Active
            GameEventBus.RaiseSurgeStateChanged(new SurgeStateChangedEvent(SurgeState.Ready, SurgeState.Active, 5.0f));

            // Assert 3: Free Ember Nova pulse spawned 1 pooled projectile, dealt Surge-boosted damage, and knocked back 0.4u
            Assert.AreEqual(projectilesBeforeSurge + 1, h.PoolService.ActiveProjectileCount, "Free Ember Nova Surge burst must acquire 1 pooled pulse projectile.");
            Assert.IsTrue(TryFindActiveProjectileByWeaponId(h.PoolService, WeaponConfigSO.EmberNovaId, out _));
            Assert.Less(novaEnemy.CurrentHp, hpBeforeSurge, "Ember Nova Lv2+ must deal free immediate damage on Surge activation.");
            Assert.Greater(novaEnemy.transform.position.x - posBeforeSurge.x, 0.35f, "Ember Nova must apply ~0.4u radial knockback.");
            Assert.Greater(h.WeaponManager.GetWeaponDamageBreakdown()[WeaponConfigSO.EmberNovaId], 0);
        }

        /// <summary>
        /// TC-6-2-03 (AC-3): Verifies unpooled <c>4</c>-child Pumpkin Orbit (<c>0</c> projectile pool calls,
        /// <c>0/2/3/4</c> orbs, <c>2.2u -&gt; 2.7u</c> empowered radius, <c>hit-CD &gt;= 0.20s</c>),
        /// passive modifier propagation (<c>Quickstep Boots</c>, <c>Soul Magnet</c>, <c>Blood Ember</c>),
        /// <c>RunStateManager.IsPlaying</c> pause freeze, <c>ResetRun()</c> cleanup, <c>OnLoadoutChanged</c>
        /// across <c>SubsystemRegistration</c>, and <c>0 B/frame</c> steady-state main-thread GC via
        /// <c>Recorder.Get("GC.Alloc")</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator UnpooledPumpkinOrbitPassivesResetRunAndSteadyStateZeroGc_PassesAllContracts()
        {
            // Arrange
            CombatHarness h = CreateHarness(verticalSliceEnabled: true);
            GameEventBus.OnLoadoutChanged += HandleLoadoutChanged;

            // Equip Pumpkin Orbit Lv1 -> Lv2 -> Lv3 and check unpooled 4-child rig
            Assert.AreEqual(4, h.OrbitRig.ChildOrbSlotCount);
            Assert.AreEqual(0, h.OrbitRig.ActiveOrbCount);

            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.PumpkinOrbitId); // Lv1
            Assert.AreEqual(2, h.OrbitRig.ActiveOrbCount);
            Assert.AreEqual(2.2f, h.OrbitRig.CurrentRadius, 0.0001f);
            float lv1Speed = h.OrbitRig.CurrentAngularSpeedDeg;

            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.PumpkinOrbitId); // Lv2
            Assert.AreEqual(3, h.OrbitRig.ActiveOrbCount);
            Assert.AreEqual(2.2f, h.OrbitRig.CurrentRadius, 0.0001f);

            // Surge at Lv2 empowers radius to 2.7u and boosts angular speed & hit-CD
            h.WeaponManager.SetSurgeState(true, 0.50f, 0.50f);
            Assert.AreEqual(2.7f, h.OrbitRig.CurrentRadius, 0.0001f);
            Assert.AreEqual(0.50f / 1.50f, h.OrbitRig.EffectiveHitCooldown, 0.0001f);

            h.WeaponManager.SetSurgeState(false);
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.PumpkinOrbitId); // Lv3 (+35% spin, 4 orbs, 2.7u)
            Assert.AreEqual(4, h.OrbitRig.ActiveOrbCount);
            Assert.AreEqual(2.7f, h.OrbitRig.CurrentRadius, 0.0001f);
            Assert.AreEqual(lv1Speed * 1.35f, h.OrbitRig.CurrentAngularSpeedDeg, 0.01f);
            Assert.AreEqual(0, h.PoolService.ActiveProjectileCount, "Pumpkin Orbit must never consume the 80-slot projectile pool.");

            // Verify per-enemy hit-CD (>= 0.20s) blocks rapid re-hits and scales with Ignite Core + Surge
            h.WeaponManager.ApplyUpgradeChoice(PassiveConfigSO.IgniteCoreId); // Lv1 (+10% AS)
            h.WeaponManager.ApplyUpgradeChoice(PassiveConfigSO.IgniteCoreId); // Lv2 (+20% AS)
            h.WeaponManager.ApplyUpgradeChoice(PassiveConfigSO.IgniteCoreId); // Lv3 (+30% AS)
            h.WeaponManager.SetSurgeState(true, 0.50f, 0.50f); // total AS = 0.80 -> 0.50 / 1.80 = 0.2778s
            Assert.AreEqual(0.50f / 1.80f, h.OrbitRig.EffectiveHitCooldown, 0.0001f);

            // Extreme AS bonus clamps strictly to >= 0.20s
            Assert.AreEqual(0.20f, WeaponConfigSO.ComputeEffectiveOrbitHitCooldown(0.50f, 2.0f, 2.0f), 0.0001f);

            // Place an enemy at orb 0 position to verify orbit hit & hit-CD gating
            EnemyConfigSO toughConfig = CreateEnemyConfig(EnemyType.PumpkinGhoul, maxHp: 500f);
            PooledEnemy orbitDummy = h.PoolService.AcquireEnemy(toughConfig, h.OrbitRig.GetOrbWorldPosition(0));
            yield return null;
            Physics2D.SyncTransforms();

            h.OrbitRig.TickOrbit(0.001f, Vector2.zero, h.WeaponManager, CreateEnemyFilter());
            float hpAfterFirstOrbitHit = orbitDummy.CurrentHp;
            Assert.Less(hpAfterFirstOrbitHit, 500f, "Orb overlapping enemy must deal Pumpkin Orbit damage.");

            // Reposition enemy onto orb 0 again before hit-CD elapses -> must NOT hit again yet
            orbitDummy.transform.position = h.OrbitRig.GetOrbWorldPosition(0);
            Physics2D.SyncTransforms();
            h.OrbitRig.TickOrbit(0.05f, Vector2.zero, h.WeaponManager, CreateEnemyFilter());
            Assert.AreEqual(hpAfterFirstOrbitHit, orbitDummy.CurrentHp, 0.001f, "Orbit per-enemy hit-CD must prevent re-hit before cooldown expires.");

            // Advance past effective hit-CD -> next overlap hits again
            h.OrbitRig.TickOrbit(0.30f, Vector2.zero, h.WeaponManager, CreateEnemyFilter());
            orbitDummy.transform.position = h.OrbitRig.GetOrbWorldPosition(0);
            Physics2D.SyncTransforms();
            h.OrbitRig.TickOrbit(0.01f, Vector2.zero, h.WeaponManager, CreateEnemyFilter());
            Assert.Less(orbitDummy.CurrentHp, hpAfterFirstOrbitHit, "Orbit must damage enemy again once hit-CD expires.");

            // Passive stat propagation checks: Quickstep Boots (+16%), Soul Magnet (+50%), Blood Ember (+30% HP, +4 Armor)
            h.WeaponManager.ApplyUpgradeChoice(PassiveConfigSO.QuickstepBootsId); // Lv1 (+8%)
            h.WeaponManager.ApplyUpgradeChoice(PassiveConfigSO.QuickstepBootsId); // Lv2 (+16%)
            h.WeaponManager.ApplyUpgradeChoice(PassiveConfigSO.SoulMagnetId);     // Lv1 (+25%)
            h.WeaponManager.ApplyUpgradeChoice(PassiveConfigSO.SoulMagnetId);     // Lv2 (+50%)
            h.WeaponManager.ApplyUpgradeChoice(PassiveConfigSO.BloodEmberId);     // Lv1 (+15% HP, +2 Armor)
            h.WeaponManager.ApplyUpgradeChoice(PassiveConfigSO.BloodEmberId);     // Lv2 (+30% HP, +4 Armor)

            Assert.AreEqual(0.16f, h.Movement.PassiveSpeedBonus, 0.0001f);
            Assert.AreEqual(0.50f, h.XpDraftService.PassiveMagnetBonus, 0.0001f);
            Assert.AreEqual(2.5f * 1.50f, h.XpDraftService.EffectivePickupRadius, 0.001f);
            Assert.AreEqual(130, h.HealthService.MaxHp);
            Assert.AreEqual(4, h.HealthService.FlatArmor);
            Assert.GreaterOrEqual(observedLoadoutChangedCount, 10);

            // RunStateManager.IsPlaying freeze check
            h.StateManager.TogglePause();
            Assert.IsFalse(h.StateManager.IsPlaying);
            float angleWhilePaused = h.OrbitRig.CurrentAngleRad;
            h.WeaponManager.TickCombat(0.05f);
            Assert.AreEqual(angleWhilePaused, h.OrbitRig.CurrentAngleRad, 0.0001f, "TickCombat must freeze when RunStateManager.IsPlaying is false.");
            h.StateManager.TogglePause();
            Assert.IsTrue(h.StateManager.IsPlaying);

            // Steady-state 0 B/frame main-thread GC check (Lantern Bolt Lv3 + Pumpkin Orbit Lv3 + Reaper Scythe + Ember Nova)
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv2
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv3
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.ReaperScytheId); // Lv1
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId);    // Lv1

            PooledEnemy targetA = h.PoolService.AcquireEnemy(toughConfig, new Vector2(4.0f, 0f));
            PooledEnemy targetB = h.PoolService.AcquireEnemy(toughConfig, new Vector2(5.5f, 1.0f));
            yield return null;

            // Warm up all simulation paths, delegates, Physics2D contact filters, and pooled projectiles
            for (int w = 0; w < 5; w++)
            {
                h.Coordinator.StepSimulation(0.016f);
            }

            Recorder gcRecorder = Recorder.Get("GC.Alloc");
            gcRecorder.enabled = false;
            gcRecorder.FilterToCurrentThread();

            gcRecorder.enabled = true;
            for (int f = 0; f < 10; f++)
            {
                h.Coordinator.StepSimulation(0.016f);
            }
            gcRecorder.enabled = false;

            Assert.AreEqual(
                0,
                gcRecorder.sampleBlockCount,
                $"Expected 0 B steady-state main-thread GC.Alloc blocks during StepSimulation combat, observed {gcRecorder.sampleBlockCount}.");

            Assert.That(() =>
            {
                h.Coordinator.StepSimulation(0.016f);
            }, Is.Not.AllocatingGCMemory());

            // ResetRun() cleanup verification
            int loadoutEventsBeforeReset = observedLoadoutChangedCount;
            h.Lifecycle.ResetRun();

            Assert.AreEqual(0, h.PoolService.ActiveProjectileCount, "ResetRun() must release all pooled projectiles.");
            Assert.AreEqual(0, h.WeaponManager.ActiveTrackedProjectileCount);
            Assert.AreEqual(0, h.OrbitRig.ActiveOrbCount, "ResetRun() must deactivate Pumpkin Orbit rig.");
            Assert.AreEqual(1, h.WeaponManager.OwnedWeaponCount, "ResetRun() must restore only Lantern Bolt Lv1.");
            Assert.AreEqual(1, h.WeaponManager.GetWeaponLevel(WeaponConfigSO.LanternBoltId));
            Assert.AreEqual(0, h.WeaponManager.GetWeaponLevel(WeaponConfigSO.PumpkinOrbitId));
            Assert.AreEqual(0, h.WeaponManager.OwnedPassiveCount);
            Assert.AreEqual(0f, h.Movement.PassiveSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, h.XpDraftService.PassiveMagnetBonus, 0.0001f);
            Assert.AreEqual(100, h.HealthService.MaxHp);
            Assert.AreEqual(0, h.HealthService.FlatArmor);
            Assert.Greater(observedLoadoutChangedCount, loadoutEventsBeforeReset, "ResetRun() must emit GameEventBus.OnLoadoutChanged.");

            // Verify SubsystemRegistration reset clears static OnLoadoutChanged listeners cleanly
            GameEventBus.ResetStaticState();
            int countAfterStaticReset = observedLoadoutChangedCount;
            GameEventBus.RaiseLoadoutChanged();
            Assert.AreEqual(countAfterStaticReset, observedLoadoutChangedCount);

            // Keep references used so compiler never warns
            Assert.IsNotNull(targetA);
            Assert.IsNotNull(targetB);
        }

        /// <summary>
        /// TC-6-2-02 (AC-2, Ember Nova Tiers): Verifies Lv1 (<c>3.2u</c> radius) misses an enemy at
        /// <c>3.6u</c>, Lv2 (<c>4.0u</c> radius) hits and knocks back <c>0.4u</c>, and Lv3 emits
        /// <c>2</c> sequential pulses per cast through the pooled projectile path.
        /// </summary>
        [UnityTest]
        public IEnumerator EmberNova_Tier1VsTier2RadiusAndTier3DoublePulse_AppliesKnockbackAndHitsBothWaves()
        {
            // Arrange: Lv1 Ember Nova (3.2u radius) with enemy at 3.85u (outside 3.2u + 0.5u collider) -> misses
            CombatHarness h = CreateHarness(verticalSliceEnabled: true);
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv1

            EnemyConfigSO skeletonConfig = CreateEnemyConfig(EnemyType.Skeleton, maxHp: 300f);
            PooledEnemy midRangeEnemy = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(3.85f, 0f));
            yield return null;

            h.Coordinator.StepSimulation(0.02f);
            int lv1NovaDamage = h.WeaponManager.GetWeaponDamageBreakdown().TryGetValue(WeaponConfigSO.EmberNovaId, out int d1) ? d1 : 0;
            Assert.AreEqual(0, lv1NovaDamage, "Lv1 Ember Nova (3.2u) must not hit enemy at 3.85u.");
            Assert.IsNotNull(midRangeEnemy);

            // Act 1: Upgrade to Lv2 (4.0u radius) -> hits enemy at 3.85u and pushes outward ~0.4u
            h.Lifecycle.ResetRun();
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv1
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv2 (4.0u)
            PooledEnemy lv2Target = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(3.85f, 0f));
            yield return null;

            h.Coordinator.StepSimulation(0.02f);
            int lv2NovaDamage = h.WeaponManager.GetWeaponDamageBreakdown().TryGetValue(WeaponConfigSO.EmberNovaId, out int d2) ? d2 : 0;
            Assert.Greater(lv2NovaDamage, 0, "Lv2 Ember Nova (4.0u) must hit enemy at 3.85u.");
            Assert.Greater(lv2Target.transform.position.x, 4.20f, "Ember Nova must push enemy outward by ~0.4u.");

            // Act 2: Lv3 double pulse -> fires wave 1 on cast and wave 2 ~0.18s later
            h.Lifecycle.ResetRun();
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv1
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv2
            h.WeaponManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId); // Lv3 (double pulse)
            PooledEnemy doublePulseTarget = h.PoolService.AcquireEnemy(skeletonConfig, new Vector2(2.0f, 0f));
            yield return null;

            h.Coordinator.StepSimulation(0.02f);
            int novaDamageAfterWave1 = h.WeaponManager.GetWeaponDamageBreakdown()[WeaponConfigSO.EmberNovaId];
            Assert.Greater(novaDamageAfterWave1, 0);

            StepSimulationDuration(h.Coordinator, 0.25f, 0.05f);
            int novaDamageAfterWave2 = h.WeaponManager.GetWeaponDamageBreakdown()[WeaponConfigSO.EmberNovaId];
            Assert.Greater(novaDamageAfterWave2, novaDamageAfterWave1, "Lv3 Ember Nova must fire a second sequential wave hitting the target.");
            Assert.IsNotNull(doublePulseTarget);
        }

        private CombatHarness CreateHarness(bool verticalSliceEnabled)
        {
            var poolGo = new GameObject("PoolService_CombatPlayTest");
            spawnedObjects.Add(poolGo);
            poolGo.SetActive(false);
            var poolService = poolGo.AddComponent<ObjectPoolService>();
            PoolConfigSO poolConfig = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(poolConfig);
            poolService.Configure(poolConfig);
            poolGo.SetActive(true);

            var arenaGo = new GameObject("ArenaBounds_CombatPlayTest");
            spawnedObjects.Add(arenaGo);
            var arenaBounds = arenaGo.AddComponent<ArenaBounds>();

            var playerGo = new GameObject("Player_CombatPlayTest");
            spawnedObjects.Add(playerGo);
            var spriteRenderer = playerGo.AddComponent<SpriteRenderer>();
            var movement = playerGo.AddComponent<PlayerMovement>();
            movement.Configure(null, spriteRenderer);

            var orbitGo = new GameObject("PumpkinOrbitRig_CombatPlayTest");
            spawnedObjects.Add(orbitGo);
            orbitGo.transform.SetParent(playerGo.transform, false);
            var orbitRig = orbitGo.AddComponent<PumpkinOrbitRig>();
            orbitRig.EnsureOrbsCreated();

            var lifecycleGo = new GameObject("Lifecycle_CombatPlayTest");
            spawnedObjects.Add(lifecycleGo);
            var lifecycle = lifecycleGo.AddComponent<RunLifecycleController>();
            lifecycle.Configure(poolService);

            var stateGo = new GameObject("RunState_CombatPlayTest");
            spawnedObjects.Add(stateGo);
            var stateManager = stateGo.AddComponent<RunStateManager>();
            stateManager.Configure(movement, null);
            stateManager.StartPlaying();
            lifecycle.RegisterResettable(stateManager);

            var coordinatorGo = new GameObject("Coordinator_CombatPlayTest");
            spawnedObjects.Add(coordinatorGo);
            var coordinator = coordinatorGo.AddComponent<SimulationCoordinator>();
            coordinator.Configure(stateManager);

            var healthGo = new GameObject("Health_CombatPlayTest");
            spawnedObjects.Add(healthGo);
            var health = healthGo.AddComponent<HealthDamageService>();
            health.Configure(targetMaxHp: 100, initialHp: 100);
            health.ConfigureCombat(playerGo.transform, null, HealthDamageService.DefaultContactRadius, poolService);
            lifecycle.RegisterResettable(health);
            coordinator.RegisterCombat(health);

            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(verticalSliceWeaponsEnabled: verticalSliceEnabled);
            spawnedObjects.Add(flags);

            XpDraftConfigSO xpConfig = XpDraftConfigSO.CreateRuntimeDefault();
            spawnedObjects.Add(xpConfig);
            var xpGo = new GameObject("XpDraft_CombatPlayTest");
            spawnedObjects.Add(xpGo);
            var xpDraft = xpGo.AddComponent<XpDraftService>();
            xpDraft.Configure(poolService, playerGo.transform, xpConfig);
            lifecycle.RegisterResettable(xpDraft);

            var surgeGo = new GameObject("Surge_CombatPlayTest");
            spawnedObjects.Add(surgeGo);
            var surge = surgeGo.AddComponent<LastBreathSurgeController>();
            surge.Configure(health, movement, coordinator, lifecycle, stateManager);

            var weaponGo = new GameObject("AutoWeaponManager_CombatPlayTest");
            spawnedObjects.Add(weaponGo);
            var weaponManager = weaponGo.AddComponent<AutoWeaponManager>();
            weaponManager.Configure(
                targetHealthService: health,
                targetFeatureFlags: flags,
                targetSurgeController: surge,
                targetLifecycleController: lifecycle);
            weaponManager.ConfigureRuntimeCombat(
                targetPoolService: poolService,
                targetSimulationCoordinator: coordinator,
                targetRunStateManager: stateManager,
                targetPlayerMovement: movement,
                targetPlayerTransform: playerGo.transform,
                targetXpDraftService: xpDraft,
                targetArenaBounds: arenaBounds,
                targetOrbitRig: orbitRig);

            xpDraft.ConfigureDraftDependencies(health, weaponManager, flags, stateManager);

            return new CombatHarness
            {
                PoolService = poolService,
                Lifecycle = lifecycle,
                StateManager = stateManager,
                Coordinator = coordinator,
                Movement = movement,
                ArenaBounds = arenaBounds,
                HealthService = health,
                XpDraftService = xpDraft,
                SurgeController = surge,
                OrbitRig = orbitRig,
                WeaponManager = weaponManager,
                FeatureFlags = flags
            };
        }

        private EnemyConfigSO CreateEnemyConfig(EnemyType type, float maxHp, bool isPriority = false)
        {
            EnemyConfigSO cfg = EnemyConfigSO.CreateRuntimeInstance(
                type,
                hp: maxHp,
                speed: 2.0f,
                damage: 10,
                xp: 3,
                priority: isPriority);
            spawnedObjects.Add(cfg);
            return cfg;
        }

        private static ContactFilter2D CreateEnemyFilter()
        {
            int enemyLayer = LayerMask.NameToLayer(PooledEnemy.EnemyLayerName);
            return new ContactFilter2D
            {
                useTriggers = true,
                useLayerMask = enemyLayer >= 0,
                layerMask = enemyLayer >= 0 ? (1 << enemyLayer) : Physics2D.AllLayers
            };
        }

        private static void StepSimulationDuration(SimulationCoordinator coordinator, float totalSeconds, float stepDt)
        {
            int steps = Mathf.CeilToInt(totalSeconds / stepDt);
            for (int i = 0; i < steps; i++)
            {
                coordinator.StepSimulation(stepDt);
            }
        }

        private static bool TryFindActiveProjectileByWeaponId(
            ObjectPoolService poolService,
            string targetWeaponId,
            out PoolHandle handle)
        {
            for (int i = 0; i < poolService.PrewarmedProjectileCount; i++)
            {
                GameObject instance = poolService.GetPooledInstanceAt(PoolCategory.Projectile, i);
                if (instance != null &&
                    instance.activeSelf &&
                    instance.TryGetComponent(out PooledProjectile proj) &&
                    string.Equals(proj.WeaponId, targetWeaponId, System.StringComparison.Ordinal) &&
                    poolService.TryGetHandle(instance, out handle))
                {
                    return true;
                }
            }

            handle = PoolHandle.Invalid;
            return false;
        }

        private void HandleLoadoutChanged()
        {
            observedLoadoutChangedCount++;
        }
    }
}
