using System.Collections;
using System.Collections.Generic;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace Game.Tests.PlayMode.Pooling
{
    /// <summary>
    /// PlayMode verification suite for Story 1-1: <see cref="PoolConfigSO"/> defaults,
    /// <see cref="ObjectPoolService"/> 320-slot pre-warm in <c>Awake()</c>, XP gem component hygiene,
    /// and zero steady-state GC allocations.
    /// </summary>
    public sealed class ObjectPoolPrewarmTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                if (spawnedObjects[i] != null)
                {
                    Object.Destroy(spawnedObjects[i]);
                }
            }

            spawnedObjects.Clear();
            yield return null;
        }

        /// <summary>
        /// Verifies <see cref="PoolConfigSO"/> default runtime values match the 320-slot GDD/ADR baseline.
        /// </summary>
        [UnityTest]
        public IEnumerator PoolConfigSO_DefaultRuntimeInstance_MatchesBaselineSlotBudgets()
        {
            // Arrange
            PoolConfigSO config = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(config);

            yield return null;

            // Act & Assert
            Assert.AreEqual(120, config.MaxActiveEnemies, "MaxActiveEnemies must default to 120.");
            Assert.AreEqual(5, config.EliteReservedSlots, "EliteReservedSlots must default to 5.");
            Assert.AreEqual(115, config.RegularEnemyCap, "RegularEnemyCap must equal 120 - 5 = 115.");
            Assert.AreEqual(80, config.MaxActiveProjectiles, "MaxActiveProjectiles must default to 80.");
            Assert.AreEqual(80, config.MaxActiveGems, "MaxActiveGems must default to 80.");
            Assert.AreEqual(40, config.MaxActiveVfx, "MaxActiveVfx must default to 40.");
            Assert.AreEqual(1.0f, config.PrewarmRatio, 0.0001f, "PrewarmRatio must default to 1.0.");
            Assert.AreEqual(320, config.TotalPoolCeiling, "TotalPoolCeiling must equal 320.");
            Assert.AreEqual(320, config.TotalPrewarmCount, "TotalPrewarmCount must equal 320.");
        }

        /// <summary>
        /// Verifies <see cref="ObjectPoolService"/> pre-warms exactly 320 inactive instances
        /// across 4 dedicated child containers during <c>Awake()</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator ObjectPoolService_OnAwake_Prewarms320InactiveInstancesAcrossFourParents()
        {
            // Arrange
            var host = new GameObject("ObjectPoolService_TestHost");
            spawnedObjects.Add(host);

            // Act
            var service = host.AddComponent<ObjectPoolService>();
            yield return null;

            // Assert
            Assert.IsTrue(service.IsInitialized, "ObjectPoolService must initialize in Awake().");
            Assert.AreEqual(320, service.TotalPrewarmedCount, "Total pre-warmed instances must equal 320.");
            Assert.AreEqual(320, service.TotalAvailableCount, "All 320 pre-warmed instances must start available.");
            Assert.AreEqual(0, service.TotalActiveCount, "Zero instances may be active before combat starts.");

            Assert.AreEqual(120, service.PrewarmedEnemyCount);
            Assert.AreEqual(80, service.PrewarmedProjectileCount);
            Assert.AreEqual(80, service.PrewarmedGemCount);
            Assert.AreEqual(40, service.PrewarmedVfxCount);

            Assert.IsNotNull(service.EnemyParent);
            Assert.IsNotNull(service.ProjectileParent);
            Assert.IsNotNull(service.GemParent);
            Assert.IsNotNull(service.VfxParent);

            Assert.AreNotSame(service.EnemyParent, service.ProjectileParent);
            Assert.AreNotSame(service.EnemyParent, service.GemParent);
            Assert.AreNotSame(service.EnemyParent, service.VfxParent);
            Assert.AreNotSame(service.ProjectileParent, service.GemParent);
            Assert.AreNotSame(service.ProjectileParent, service.VfxParent);
            Assert.AreNotSame(service.GemParent, service.VfxParent);

            Assert.AreEqual(120, service.EnemyParent.childCount);
            Assert.AreEqual(80, service.ProjectileParent.childCount);
            Assert.AreEqual(80, service.GemParent.childCount);
            Assert.AreEqual(40, service.VfxParent.childCount);

            AssertAllSlotsInactiveAndParented(service, PoolCategory.Enemy, service.EnemyParent);
            AssertAllSlotsInactiveAndParented(service, PoolCategory.Projectile, service.ProjectileParent);
            AssertAllSlotsInactiveAndParented(service, PoolCategory.Gem, service.GemParent);
            AssertAllSlotsInactiveAndParented(service, PoolCategory.Vfx, service.VfxParent);
        }

        /// <summary>
        /// Verifies repeated <see cref="ObjectPoolService.InitializePools"/> invocations are idempotent
        /// and never allocate or parent duplicate 320-instance sets.
        /// </summary>
        [UnityTest]
        public IEnumerator InitializePools_RepeatedInvocation_DoesNotDuplicate320Instances()
        {
            // Arrange
            var host = new GameObject("ObjectPoolService_IdempotentHost");
            spawnedObjects.Add(host);
            var service = host.AddComponent<ObjectPoolService>();
            yield return null;

            // Act
            service.InitializePools();
            service.InitializePools();
            yield return null;

            // Assert
            Assert.AreEqual(320, service.TotalPrewarmedCount);
            Assert.AreEqual(320, service.TotalAvailableCount);
            Assert.AreEqual(0, service.TotalActiveCount);
            Assert.AreEqual(120, service.EnemyParent.childCount);
            Assert.AreEqual(80, service.ProjectileParent.childCount);
            Assert.AreEqual(80, service.GemParent.childCount);
            Assert.AreEqual(40, service.VfxParent.childCount);
        }

        /// <summary>
        /// Verifies all 80 pre-warmed XP Soul Gem instances carry zero <see cref="Rigidbody2D"/>,
        /// zero <see cref="Collider2D"/>, and zero <c>Light2D</c> components.
        /// </summary>
        [UnityTest]
        public IEnumerator PrewarmedGems_DefaultSetup_HaveZeroPhysicsOrLight2DComponents()
        {
            // Arrange
            var host = new GameObject("ObjectPoolService_GemHygieneHost");
            spawnedObjects.Add(host);
            var service = host.AddComponent<ObjectPoolService>();
            yield return null;

            // Act & Assert
            int gemCount = service.GetTotalCount(PoolCategory.Gem);
            Assert.AreEqual(80, gemCount);

            for (int i = 0; i < gemCount; i++)
            {
                GameObject gem = service.GetPooledInstanceAt(PoolCategory.Gem, i);
                Assert.IsNotNull(gem);
                Assert.AreEqual(0, gem.GetComponentsInChildren<Rigidbody2D>(true).Length,
                    $"Gem slot {i} must have 0 Rigidbody2D components.");
                Assert.AreEqual(0, gem.GetComponentsInChildren<Collider2D>(true).Length,
                    $"Gem slot {i} must have 0 Collider2D components.");

                Component[] components = gem.GetComponentsInChildren<Component>(true);
                for (int c = 0; c < components.Length; c++)
                {
                    Assert.AreNotEqual("Light2D", components[c].GetType().Name,
                        $"Gem slot {i} must have 0 Light2D components.");
                }
            }
        }

        /// <summary>
        /// Verifies steady-state pool inspection and idempotent initialization check allocate 0 B on the managed heap
        /// and preserve all 320 pre-warmed slots intact.
        /// </summary>
        [UnityTest]
        public IEnumerator ObjectPoolService_SteadyStateLookupAfterPrewarm_AllocatesZeroBytesAndPreservesCounts()
        {
            // Arrange
            var host = new GameObject("ObjectPoolService_ZeroAllocHost");
            spawnedObjects.Add(host);
            var service = host.AddComponent<ObjectPoolService>();
            yield return null;

            // Warm up JIT/methods before measuring GC allocation.
            int observedTotal = InspectAllSlotsZeroAlloc(service);
            Assert.AreEqual(320, observedTotal);

            // Act & Assert
            Assert.That(() =>
            {
                service.InitializePools();
                observedTotal = InspectAllSlotsZeroAlloc(service);
            }, Is.Not.AllocatingGCMemory());

            Assert.AreEqual(320, observedTotal);
            Assert.AreEqual(320, service.TotalPrewarmedCount);
            Assert.AreEqual(320, service.TotalAvailableCount);
            Assert.AreEqual(0, service.TotalActiveCount);
        }

        /// <summary>
        /// Verifies <see cref="ObjectPoolService"/> respects custom <see cref="PoolConfigSO"/> capacities
        /// rather than hardcoded slot counts.
        /// </summary>
        [UnityTest]
        public IEnumerator InitializePools_CustomPoolConfig_RespectsConfiguredSlotCounts()
        {
            // Arrange
            PoolConfigSO customConfig = PoolConfigSO.CreateRuntimeInstance(20, 4, 15, 10, 5, 1.0f);
            spawnedObjects.Add(customConfig);

            var host = new GameObject("ObjectPoolService_CustomConfigHost");
            host.SetActive(false);
            spawnedObjects.Add(host);

            var service = host.AddComponent<ObjectPoolService>();
            service.Configure(customConfig);

            // Act
            host.SetActive(true);
            yield return null;

            // Assert
            Assert.AreEqual(16, service.Config.RegularEnemyCap);
            Assert.AreEqual(50, service.TotalPrewarmedCount);
            Assert.AreEqual(20, service.PrewarmedEnemyCount);
            Assert.AreEqual(15, service.PrewarmedProjectileCount);
            Assert.AreEqual(10, service.PrewarmedGemCount);
            Assert.AreEqual(5, service.PrewarmedVfxCount);
            Assert.AreEqual(50, service.TotalAvailableCount);
            Assert.AreEqual(0, service.TotalActiveCount);
        }

        private static void AssertAllSlotsInactiveAndParented(
            ObjectPoolService service,
            PoolCategory category,
            Transform expectedParent)
        {
            int count = service.GetTotalCount(category);
            for (int i = 0; i < count; i++)
            {
                GameObject instance = service.GetPooledInstanceAt(category, i);
                Assert.IsNotNull(instance, $"Slot {i} in {category} must not be null.");
                Assert.IsFalse(instance.activeSelf, $"Slot {i} in {category} must start inactive (Pooled).");
                Assert.AreSame(expectedParent, instance.transform.parent,
                    $"Slot {i} in {category} must be parented to its category container.");
            }
        }

        private static int InspectAllSlotsZeroAlloc(ObjectPoolService service)
        {
            int total = 0;
            for (int c = 0; c < 4; c++)
            {
                var category = (PoolCategory)c;
                int count = service.GetTotalCount(category);
                int available = service.GetAvailableCount(category);
                int active = service.GetActiveCount(category);
                Transform parent = service.GetCategoryParent(category);

                if (parent != null && available == count && active == 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        GameObject instance = service.GetPooledInstanceAt(category, i);
                        if (instance != null && !instance.activeSelf)
                        {
                            total++;
                        }
                    }
                }
            }

            return total;
        }
    }
}
