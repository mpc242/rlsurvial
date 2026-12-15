using System.Collections.Generic;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode.Pooling
{
    /// <summary>
    /// EditMode verification suite for Story 1-3 (<c>TR-pooling-003</c>):
    /// regular enemy cap (115) &amp; Elite/Boss reservation (5), Boss priority eviction without emitting
    /// <see cref="GameEventBus.OnEnemyKilled"/>, FIFO recycling for 80 projectiles / 40 VFX,
    /// and XP Soul Gem merge overflow (9999 cap, spill, and direct XP fallback across 80 gems).
    /// </summary>
    public sealed class PoolExhaustionPolicyTests
    {
        private readonly List<Object> createdObjects = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            GameEventBus.ResetStaticState();

            for (int i = createdObjects.Count - 1; i >= 0; i--)
            {
                if (createdObjects[i] != null)
                {
                    Object.DestroyImmediate(createdObjects[i]);
                }
            }

            createdObjects.Clear();
        }

        /// <summary>
        /// AC-1: Verifies that at the 115 regular enemy cap, regular acquisitions return <c>null</c>/<c>false</c>
        /// while all 5 reserved Elite/Boss priority slots can be acquired concurrently up to 120 active enemies.
        /// </summary>
        [Test]
        public void AcquireEnemy_At115RegularCap_ReturnsNullForRegularAndAllows5PrioritySlots()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, priority: false);
            EnemyConfigSO eliteConfig = CreateEnemyConfig(EnemyType.ElitePumpkinLord, priority: true);

            for (int i = 0; i < 115; i++)
            {
                Assert.IsTrue(
                    service.TryAcquireEnemy(new Vector2(i * 0.25f, 0f), out _, out PooledEnemy regular, batConfig),
                    $"Regular enemy {i} should acquire within 115 cap.");
                Assert.IsNotNull(regular);
            }

            Assert.AreEqual(115, service.ActiveRegularEnemyCount);
            Assert.AreEqual(0, service.ActivePriorityEnemyCount);
            Assert.AreEqual(115, service.ActiveEnemyCount);
            Assert.AreEqual(5, service.AvailableEnemyCount);

            // Act: Regular requests must be rejected at 115 cap.
            PooledEnemy rejectedDefault = service.AcquireEnemy(Vector2.zero);
            PooledEnemy rejectedExplicit = service.AcquireEnemy(Vector2.zero, isPriority: false);
            bool rejectedTry = service.TryAcquireEnemy(Vector2.zero, out PoolHandle rejectedHandle, out PooledEnemy rejectedTryEnemy, batConfig);
            GameObject rejectedGeneric = service.Acquire(PoolCategory.Enemy, Vector2.zero, out PoolHandle rejectedGenericHandle);

            // Assert regular rejection
            Assert.IsNull(rejectedDefault);
            Assert.IsNull(rejectedExplicit);
            Assert.IsFalse(rejectedTry);
            Assert.IsNull(rejectedTryEnemy);
            Assert.AreEqual(PoolHandle.Invalid, rejectedHandle);
            Assert.IsNull(rejectedGeneric);
            Assert.AreEqual(PoolHandle.Invalid, rejectedGenericHandle);
            Assert.AreEqual(115, service.ActiveRegularEnemyCount);
            Assert.AreEqual(115, service.ActiveEnemyCount);

            // Act & Assert: All 5 reserved priority slots succeed concurrently (116..120).
            for (int p = 0; p < 5; p++)
            {
                bool acquiredPriority = service.TryAcquireEnemy(
                    eliteConfig,
                    new Vector2(10f + p, 2f),
                    Vector2.zero,
                    out PoolHandle eliteHandle,
                    out PooledEnemy elite);

                Assert.IsTrue(acquiredPriority, $"Priority slot {p + 1}/5 must succeed.");
                Assert.IsNotNull(elite);
                Assert.IsTrue(eliteHandle.IsValid);
                Assert.AreEqual(115 + p + 1, service.ActiveEnemyCount);
                Assert.AreEqual(p + 1, service.ActivePriorityEnemyCount);
            }

            Assert.AreEqual(115, service.ActiveRegularEnemyCount);
            Assert.AreEqual(5, service.ActivePriorityEnemyCount);
            Assert.AreEqual(120, service.ActiveEnemyCount);
            Assert.AreEqual(0, service.AvailableEnemyCount);
        }

        /// <summary>
        /// AC-2: Verifies that when 120/120 enemy slots are occupied (115 regular + 5 Elites, with an Elite
        /// placed farther from camera center than any regular enemy), a Boss priority spawn evicts the
        /// farthest regular enemy rather than the farther Elite, emits 0 <see cref="GameEventBus.OnEnemyKilled"/>
        /// events, and maintains 120 active enemies.
        /// </summary>
        [Test]
        public void AcquireEnemy_BossAt120Full_EvictsFarthestRegularBeforeFartherEliteWithoutOnEnemyKilled()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, priority: false);
            EnemyConfigSO eliteConfig = CreateEnemyConfig(EnemyType.ElitePumpkinLord, priority: true);
            EnemyConfigSO bossConfig = CreateEnemyConfig(EnemyType.LordOfShadows, priority: true);

            Vector2 cameraCenter = new Vector2(2f, -1f);
            int enemyKilledCount = 0;
            GameEventBus.OnEnemyKilled += _ => enemyKilledCount++;

            PoolHandle farthestRegularHandle = PoolHandle.Invalid;
            PooledEnemy farthestRegularEnemy = null;
            PoolHandle nearestRegularHandle = PoolHandle.Invalid;

            for (int i = 0; i < 115; i++)
            {
                Vector2 pos = i == 77
                    ? cameraCenter + new Vector2(35f, 0f)
                    : cameraCenter + new Vector2(i * 0.1f, 1f);

                Assert.IsTrue(service.TryAcquireEnemy(batConfig, pos, cameraCenter, out PoolHandle handle, out PooledEnemy enemy));
                if (i == 77)
                {
                    farthestRegularHandle = handle;
                    farthestRegularEnemy = enemy;
                }
                else if (i == 0)
                {
                    nearestRegularHandle = handle;
                }
            }

            PoolHandle fartherEliteHandle = PoolHandle.Invalid;
            for (int e = 0; e < 5; e++)
            {
                Vector2 elitePos = e == 2
                    ? cameraCenter + new Vector2(120f, 0f) // Intentionally much farther than farthest regular (35u)
                    : cameraCenter + new Vector2(4f + e, -2f);

                Assert.IsTrue(service.TryAcquireEnemy(eliteConfig, elitePos, cameraCenter, out PoolHandle eliteHandle, out _));
                if (e == 2)
                {
                    fartherEliteHandle = eliteHandle;
                }
            }

            Assert.AreEqual(120, service.ActiveEnemyCount);
            Assert.AreEqual(115, service.ActiveRegularEnemyCount);
            Assert.AreEqual(5, service.ActivePriorityEnemyCount);

            // Act
            Vector2 bossSpawnPos = cameraCenter + new Vector2(8f, 0f);
            bool bossAcquired = service.TryAcquireEnemy(
                bossConfig,
                bossSpawnPos,
                cameraCenter,
                out PoolHandle bossHandle,
                out PooledEnemy bossEnemy);

            // Assert
            Assert.IsTrue(bossAcquired);
            Assert.IsNotNull(bossEnemy);
            Assert.IsTrue(bossHandle.IsValid);
            Assert.AreEqual(EnemyType.LordOfShadows, bossEnemy.EnemyType);
            Assert.AreEqual(bossSpawnPos, (Vector2)bossEnemy.transform.position);
            Assert.AreSame(farthestRegularEnemy, bossEnemy, "Boss must reuse the farthest regular enemy's slot.");
            Assert.AreEqual(farthestRegularHandle.Id, bossHandle.Id);
            Assert.Greater(bossHandle.GenerationId, farthestRegularHandle.GenerationId);

            Assert.IsFalse(service.IsHandleActive(farthestRegularHandle), "Evicted regular handle must be invalidated.");
            Assert.IsTrue(service.IsHandleActive(nearestRegularHandle), "Closer regular enemy must remain active.");
            Assert.IsTrue(service.IsHandleActive(fartherEliteHandle), "Farther Elite must NOT be evicted while regular enemies exist.");

            Assert.AreEqual(120, service.ActiveEnemyCount);
            Assert.AreEqual(114, service.ActiveRegularEnemyCount);
            Assert.AreEqual(6, service.ActivePriorityEnemyCount);
            Assert.AreEqual(0, service.AvailableEnemyCount);
            Assert.AreEqual(0, enemyKilledCount, "Pool eviction must NEVER emit GameEventBus.OnEnemyKilled.");
        }

        /// <summary>
        /// AC-2 (Edge Case): Verifies that when zero regular enemies remain (119 Elites + 1 Boss),
        /// a priority spawn evicts the farthest Elite without ever evicting the Boss and without emitting
        /// <see cref="GameEventBus.OnEnemyKilled"/>.
        /// </summary>
        [Test]
        public void AcquireEnemy_ZeroRegularWith119ElitesAnd1Boss_EvictsFarthestEliteNeverBoss()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            EnemyConfigSO eliteConfig = CreateEnemyConfig(EnemyType.ElitePumpkinLord, priority: true);
            EnemyConfigSO bossConfig = CreateEnemyConfig(EnemyType.LordOfShadows, priority: true);

            int enemyKilledCount = 0;
            GameEventBus.OnEnemyKilled += _ => enemyKilledCount++;

            // Place Boss extremely far so distance alone would pick it if Boss protection were missing.
            Assert.IsTrue(service.TryAcquireEnemy(bossConfig, new Vector2(500f, 0f), Vector2.zero, out PoolHandle bossHandle, out PooledEnemy firstBoss));

            PoolHandle farthestEliteHandle = PoolHandle.Invalid;
            PooledEnemy farthestElite = null;
            for (int i = 0; i < 119; i++)
            {
                Vector2 pos = i == 50 ? new Vector2(90f, 0f) : new Vector2(i * 0.2f, 1f);
                Assert.IsTrue(service.TryAcquireEnemy(eliteConfig, pos, Vector2.zero, out PoolHandle eliteHandle, out PooledEnemy elite));
                if (i == 50)
                {
                    farthestEliteHandle = eliteHandle;
                    farthestElite = elite;
                }
            }

            Assert.AreEqual(120, service.ActiveEnemyCount);
            Assert.AreEqual(0, service.ActiveRegularEnemyCount);
            Assert.AreEqual(120, service.ActivePriorityEnemyCount);

            // Act
            bool secondBossAcquired = service.TryAcquireEnemy(
                bossConfig,
                new Vector2(6f, 6f),
                Vector2.zero,
                out PoolHandle secondBossHandle,
                out PooledEnemy secondBoss);

            // Assert
            Assert.IsTrue(secondBossAcquired);
            Assert.AreSame(farthestElite, secondBoss);
            Assert.IsTrue(service.IsHandleActive(bossHandle), "Existing Boss must never be evicted.");
            Assert.AreEqual(EnemyType.LordOfShadows, firstBoss.EnemyType);
            Assert.IsFalse(service.IsHandleActive(farthestEliteHandle), "Farthest Elite handle must be invalidated.");
            Assert.IsTrue(service.IsHandleActive(secondBossHandle));
            Assert.AreEqual(120, service.ActiveEnemyCount);
            Assert.AreEqual(0, enemyKilledCount);
        }

        /// <summary>
        /// AC-2 (Edge Case): Verifies that if all 120 slots are occupied by Bosses, an additional priority
        /// request returns <c>null</c>/<c>false</c> safely without evicting any Boss.
        /// </summary>
        [Test]
        public void AcquireEnemy_All120Bosses_ReturnsNullSafelyWithoutEvictingBoss()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            EnemyConfigSO bossConfig = CreateEnemyConfig(EnemyType.LordOfShadows, priority: true);
            var bossHandles = new PoolHandle[120];

            for (int i = 0; i < 120; i++)
            {
                Assert.IsTrue(service.TryAcquireEnemy(bossConfig, new Vector2(i, 0f), Vector2.zero, out bossHandles[i], out _));
            }

            // Act
            bool acquired = service.TryAcquireEnemy(bossConfig, Vector2.zero, Vector2.zero, out PoolHandle failedHandle, out PooledEnemy failedEnemy);

            // Assert
            Assert.IsFalse(acquired);
            Assert.IsNull(failedEnemy);
            Assert.AreEqual(PoolHandle.Invalid, failedHandle);
            Assert.AreEqual(120, service.ActiveEnemyCount);
            for (int i = 0; i < 120; i++)
            {
                Assert.IsTrue(service.IsHandleActive(bossHandles[i]));
            }
        }

        /// <summary>
        /// AC-1 / AC-2: Verifies releasing regular and priority enemies updates split counts accurately
        /// and opens regular capacity back up.
        /// </summary>
        [Test]
        public void Release_RegularAndPriorityEnemies_UpdatesSplitCountsAndReopensCap()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, priority: false);
            EnemyConfigSO eliteConfig = CreateEnemyConfig(EnemyType.ElitePumpkinLord, priority: true);

            PoolHandle firstRegularHandle = PoolHandle.Invalid;
            for (int i = 0; i < 115; i++)
            {
                Assert.IsTrue(service.TryAcquireEnemy(batConfig, new Vector2(i, 0f), Vector2.zero, out PoolHandle h, out _));
                if (i == 0)
                {
                    firstRegularHandle = h;
                }
            }

            Assert.IsTrue(service.TryAcquireEnemy(eliteConfig, Vector2.one, Vector2.zero, out PoolHandle eliteHandle, out _));
            Assert.AreEqual(115, service.ActiveRegularEnemyCount);
            Assert.AreEqual(1, service.ActivePriorityEnemyCount);

            // Act
            Assert.IsTrue(service.Release(firstRegularHandle));
            Assert.IsTrue(service.Release(eliteHandle));

            // Assert
            Assert.AreEqual(114, service.ActiveRegularEnemyCount);
            Assert.AreEqual(0, service.ActivePriorityEnemyCount);
            Assert.AreEqual(114, service.ActiveEnemyCount);

            PooledEnemy replacement = service.AcquireEnemy(new Vector2(-4f, 3f));
            Assert.IsNotNull(replacement);
            Assert.AreEqual(115, service.ActiveRegularEnemyCount);
        }

        /// <summary>
        /// AC-3: Verifies that when all 80 projectiles are active, acquiring a new projectile recycles
        /// the oldest active projectile FIFO, invalidates its stale handle, and honors earlier out-of-order releases.
        /// </summary>
        [Test]
        public void AcquireProjectile_At80Cap_RecyclesOldestFifoAndInvalidatesStaleHandle()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            var handles = new PoolHandle[80];
            var projectiles = new PooledProjectile[80];

            for (int i = 0; i < 80; i++)
            {
                Assert.IsTrue(service.TryAcquireProjectile(new Vector2(i, 0f), out handles[i], out projectiles[i]));
                Assert.IsNotNull(projectiles[i]);
            }

            Assert.AreEqual(80, service.ActiveProjectileCount);
            Assert.AreEqual(0, service.AvailableProjectileCount);

            // Act: Acquire 81st projectile -> must recycle projectiles[0].
            Vector2 recycledPos = new Vector2(42f, -7f);
            Assert.IsTrue(service.TryAcquireProjectile(recycledPos, out PoolHandle recycledHandle0, out PooledProjectile recycled0));

            // Assert
            Assert.AreSame(projectiles[0], recycled0);
            Assert.AreEqual(handles[0].Id, recycledHandle0.Id);
            Assert.Greater(recycledHandle0.GenerationId, handles[0].GenerationId);
            Assert.IsFalse(service.IsHandleActive(handles[0]), "Old projectile handle must be invalidated on FIFO recycle.");
            Assert.IsFalse(service.Release(handles[0]), "Releasing stale recycled handle must no-op.");
            Assert.IsTrue(service.IsHandleActive(recycledHandle0));
            Assert.AreEqual(recycledPos, (Vector2)recycled0.transform.position);
            Assert.AreEqual(80, service.ActiveProjectileCount);
            Assert.AreEqual(0, service.AvailableProjectileCount);

            // Edge case: Release projectiles[1] out-of-order, re-acquire into free slot, then acquire again -> next oldest is projectiles[2].
            Assert.IsTrue(service.Release(handles[1]));
            Assert.AreEqual(79, service.ActiveProjectileCount);
            Assert.IsTrue(service.TryAcquireProjectile(new Vector2(99f, 99f), out _, out PooledProjectile reacquiredFromFree));
            Assert.AreSame(projectiles[1], reacquiredFromFree);

            Assert.IsTrue(service.TryAcquireProjectile(new Vector2(-5f, 11f), out PoolHandle recycledHandle2, out PooledProjectile recycled2));
            Assert.AreSame(projectiles[2], recycled2, "After projectiles[1] was released early, projectiles[2] is oldest active.");
            Assert.IsFalse(service.IsHandleActive(handles[2]));
            Assert.IsTrue(service.IsHandleActive(recycledHandle2));
            Assert.AreEqual(80, service.ActiveProjectileCount);
        }

        /// <summary>
        /// AC-3: Verifies that when all 40 VFX slots are active, acquiring a new VFX instance recycles
        /// the oldest active VFX FIFO, invalidates its stale handle, and keeps active count at 40.
        /// </summary>
        [Test]
        public void AcquireVfx_At40Cap_RecyclesOldestFifoAndInvalidatesStaleHandle()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            var handles = new PoolHandle[40];
            var vfxItems = new PooledVfx[40];

            for (int i = 0; i < 40; i++)
            {
                Assert.IsTrue(service.TryAcquireVfx(new Vector2(0f, i), out handles[i], out vfxItems[i]));
                Assert.IsNotNull(vfxItems[i]);
            }

            Assert.AreEqual(40, service.ActiveVfxCount);
            Assert.AreEqual(0, service.AvailableVfxCount);

            // Act
            Vector2 nextPos = new Vector2(-12f, 18f);
            Assert.IsTrue(service.TryAcquireVfx(nextPos, out PoolHandle recycledHandle, out PooledVfx recycledVfx));

            // Assert
            Assert.AreSame(vfxItems[0], recycledVfx);
            Assert.AreEqual(handles[0].Id, recycledHandle.Id);
            Assert.Greater(recycledHandle.GenerationId, handles[0].GenerationId);
            Assert.IsFalse(service.IsHandleActive(handles[0]));
            Assert.IsTrue(service.IsHandleActive(recycledHandle));
            Assert.AreEqual(nextPos, (Vector2)recycledVfx.transform.position);
            Assert.AreEqual(40, service.ActiveVfxCount);
            Assert.AreEqual(0, service.AvailableVfxCount);

            // Second FIFO recycle via Acquire(PoolCategory.Vfx) also recycles vfxItems[1].
            GameObject secondRecycled = service.Acquire(PoolCategory.Vfx, new Vector2(3f, -3f), out PoolHandle secondHandle);
            Assert.AreSame(vfxItems[1].gameObject, secondRecycled);
            Assert.IsFalse(service.IsHandleActive(handles[1]));
            Assert.IsTrue(service.IsHandleActive(secondHandle));
            Assert.AreEqual(40, service.ActiveVfxCount);
        }

        /// <summary>
        /// AC-3: Verifies that when 80/80 XP Soul Gems are active, <see cref="ObjectPoolService.SpawnOrMergeGem"/>
        /// merges 10 XP into the nearest non-full gem (12 XP -> 22 XP) without changing active gem count (80).
        /// </summary>
        [Test]
        public void SpawnOrMergeGem_At80CapNear12XpGem_MergesTo22AndPreserves80ActiveGems()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            var gems = new PooledXpGem[80];
            Vector2 mergeTargetPos = new Vector2(10f, 10f);

            for (int i = 0; i < 80; i++)
            {
                Vector2 pos = i == 30
                    ? new Vector2(10.5f, 10f) // Nearest to (10, 10)
                    : new Vector2(50f + i, 50f);

                int xp = i == 30 ? 12 : 5;
                Assert.IsTrue(service.SpawnOrMergeGem(pos, xp, out int initOverflow, out _, out gems[i]));
                Assert.AreEqual(0, initOverflow);
            }

            Assert.AreEqual(80, service.ActiveGemCount);
            Assert.AreEqual(0, service.AvailableGemCount);

            // Act
            bool merged = service.SpawnOrMergeGem(mergeTargetPos, 10, out int directOverflowXp, out _, out PooledXpGem updatedGem);

            // Assert
            Assert.IsTrue(merged);
            Assert.AreEqual(0, directOverflowXp);
            Assert.AreSame(gems[30], updatedGem);
            Assert.AreEqual(22, gems[30].XpAmount);
            Assert.AreEqual(5, gems[0].XpAmount, "Farther gems must remain untouched when nearest absorbs full XP.");
            Assert.AreEqual(80, service.ActiveGemCount);
        }

        /// <summary>
        /// AC-3: Verifies that when 80/80 XP Soul Gems are active and the nearest gem holds 9995 XP,
        /// incoming 10 XP caps that gem at 9999 XP and spills the remaining 6 XP into the next nearest non-full gem.
        /// </summary>
        [Test]
        public void SpawnOrMergeGem_At80CapNear9995XpGem_CapsAt9999AndSpills6ToNextNearestGem()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            var gems = new PooledXpGem[80];
            Vector2 dropPos = Vector2.zero;

            for (int i = 0; i < 80; i++)
            {
                Vector2 pos;
                int xp;
                if (i == 10)
                {
                    pos = new Vector2(0.5f, 0f); // Nearest
                    xp = 9995;
                }
                else if (i == 25)
                {
                    pos = new Vector2(2.0f, 0f); // Next nearest
                    xp = 100;
                }
                else
                {
                    pos = new Vector2(40f + i, 0f);
                    xp = 50;
                }

                Assert.IsTrue(service.SpawnOrMergeGem(pos, xp, out int initOverflow, out _, out gems[i]));
                Assert.AreEqual(0, initOverflow);
            }

            // Act
            bool merged = service.SpawnOrMergeGem(dropPos, 10, out int directOverflowXp, out _, out PooledXpGem primaryGem);

            // Assert
            Assert.IsTrue(merged);
            Assert.AreEqual(0, directOverflowXp);
            Assert.AreSame(gems[10], primaryGem);
            Assert.AreEqual(9999, gems[10].XpAmount, "Nearest gem must cap strictly at 9999 XP.");
            Assert.AreEqual(106, gems[25].XpAmount, "Remaining 6 XP must spill to next nearest non-full gem.");
            Assert.AreEqual(50, gems[0].XpAmount);
            Assert.AreEqual(80, service.ActiveGemCount);
        }

        /// <summary>
        /// AC-3 (Edge Case): Verifies that when all 80 XP Soul Gems are saturated at 9999 XP,
        /// <see cref="ObjectPoolService.SpawnOrMergeGem"/> returns full <paramref name="directOverflowXp"/>
        /// and raises <see cref="ObjectPoolService.OnDirectOverflowXp"/> without dropping any XP.
        /// </summary>
        [Test]
        public void SpawnOrMergeGem_All80GemsAt9999Cap_ReturnsFullDirectOverflowXpWithoutLosingXp()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            var gems = new PooledXpGem[80];

            for (int i = 0; i < 80; i++)
            {
                Assert.IsTrue(service.SpawnOrMergeGem(new Vector2(i, 0f), PooledXpGem.MaxGemXpCap, out int initOverflow, out _, out gems[i]));
                Assert.AreEqual(0, initOverflow);
                Assert.AreEqual(9999, gems[i].XpAmount);
            }

            int eventOverflowTotal = 0;
            service.OnDirectOverflowXp += xp => eventOverflowTotal += xp;

            // Act
            bool anyStored = service.SpawnOrMergeGem(
                new Vector2(5f, 5f),
                250,
                out int directOverflowXp,
                out PoolHandle handle,
                out PooledXpGem gem);

            // Assert
            Assert.IsFalse(anyStored);
            Assert.AreEqual(250, directOverflowXp);
            Assert.AreEqual(250, eventOverflowTotal);
            Assert.AreEqual(PoolHandle.Invalid, handle);
            Assert.IsNull(gem);
            Assert.AreEqual(80, service.ActiveGemCount);

            for (int i = 0; i < 80; i++)
            {
                Assert.AreEqual(9999, gems[i].XpAmount);
            }
        }

        /// <summary>
        /// AC-3 (Edge Case): Verifies partial spill + direct overflow when 79 gems are at 9999 XP
        /// and 1 gem is at 9995 XP (10 incoming -> 4 merged, 6 direct overflow).
        /// </summary>
        [Test]
        public void SpawnOrMergeGem_79GemsAt9999AndOneAt9995_Merges4AndReturns6DirectOverflow()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();
            PooledXpGem lastNonFullGem = null;

            for (int i = 0; i < 80; i++)
            {
                int xp = i == 79 ? 9995 : 9999;
                Assert.IsTrue(service.SpawnOrMergeGem(new Vector2(i, 0f), xp, out _, out _, out PooledXpGem gem));
                if (i == 79)
                {
                    lastNonFullGem = gem;
                }
            }

            // Act
            bool anyStored = service.SpawnOrMergeGem(new Vector2(79f, 0f), 10, out int directOverflowXp, out _, out PooledXpGem updated);

            // Assert
            Assert.IsTrue(anyStored);
            Assert.AreSame(lastNonFullGem, updated);
            Assert.AreEqual(9999, lastNonFullGem.XpAmount);
            Assert.AreEqual(6, directOverflowXp);
            Assert.AreEqual(80, service.ActiveGemCount);
        }

        /// <summary>
        /// AC-3 (Edge Case): Verifies non-positive XP drops are safely ignored without spawning or overflowing.
        /// </summary>
        [Test]
        public void SpawnOrMergeGem_NonPositiveIncomingXp_IsIgnoredSafely()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();

            // Act
            bool zeroResult = service.SpawnOrMergeGem(Vector2.zero, 0, out int zeroOverflow, out PoolHandle zeroHandle, out PooledXpGem zeroGem);
            bool negativeResult = service.SpawnOrMergeGem(Vector2.one, -15, out int negOverflow, out PoolHandle negHandle, out PooledXpGem negGem);

            // Assert
            Assert.IsFalse(zeroResult);
            Assert.IsFalse(negativeResult);
            Assert.AreEqual(0, zeroOverflow);
            Assert.AreEqual(0, negOverflow);
            Assert.AreEqual(PoolHandle.Invalid, zeroHandle);
            Assert.AreEqual(PoolHandle.Invalid, negHandle);
            Assert.IsNull(zeroGem);
            Assert.IsNull(negGem);
            Assert.AreEqual(0, service.ActiveGemCount);
        }

        /// <summary>
        /// Verifies pre-warmed XP Soul Gems carry <see cref="PooledXpGem"/> while maintaining zero
        /// <see cref="Rigidbody2D"/>, <see cref="Collider2D"/>, and <c>Light2D</c> components.
        /// </summary>
        [Test]
        public void PrewarmedGems_WithPooledXpGemComponent_HaveZeroPhysicsOrLight2DComponents()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedDefaultPoolService();

            // Act & Assert
            for (int i = 0; i < service.PrewarmedGemCount; i++)
            {
                GameObject gemObject = service.GetPooledInstanceAt(PoolCategory.Gem, i);
                Assert.IsNotNull(gemObject.GetComponent<PooledXpGem>(), $"Gem {i} must have PooledXpGem.");
                Assert.AreEqual(0, gemObject.GetComponentsInChildren<Rigidbody2D>(true).Length);
                Assert.AreEqual(0, gemObject.GetComponentsInChildren<Collider2D>(true).Length);

                Component[] components = gemObject.GetComponentsInChildren<Component>(true);
                for (int c = 0; c < components.Length; c++)
                {
                    Assert.AreNotEqual("Light2D", components[c].GetType().Name);
                }
            }
        }

        private ObjectPoolService CreateInitializedDefaultPoolService()
        {
            PoolConfigSO config = PoolConfigSO.CreateDefaultRuntimeInstance();
            createdObjects.Add(config);

            var host = new GameObject("ObjectPoolService_ExhaustionTestHost");
            host.SetActive(false);
            createdObjects.Add(host);

            var service = host.AddComponent<ObjectPoolService>();
            service.Configure(config);
            service.InitializePools();
            return service;
        }

        private EnemyConfigSO CreateEnemyConfig(EnemyType type, bool priority)
        {
            EnemyConfigSO cfg = EnemyConfigSO.CreateRuntimeInstance(type, priority: priority);
            createdObjects.Add(cfg);
            return cfg;
        }
    }
}
