using System;
using System.Collections.Generic;
using System.Reflection;
using LastSpark.Core.Lifecycle;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode.Pooling
{
    /// <summary>
    /// EditMode verification suite for Story 1-2 (<c>TR-pooling-002</c>):
    /// <see cref="IPoolable"/> deterministic state reset, <see cref="PoolHandle"/> <c>GenerationId</c>
    /// double-release and stale-handle guards, Unity 6.6 <see cref="EntityId"/> lookups,
    /// <c>SubsystemRegistration</c> static cleanup on <see cref="GameEventBus"/>,
    /// and <see cref="RunLifecycleController"/> <c>ResetRun</c> / <c>ReleaseAll</c> teardown.
    /// </summary>
    public sealed class ObjectPoolContractTests
    {
        private readonly List<Object> createdObjects = new List<Object>();

        private sealed class FakeResettable : IRunLifecycleResettable
        {
            public int ResetCount { get; private set; }

            public void OnRunReset()
            {
                ResetCount++;
            }
        }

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
        /// AC-1: Verifies that an enemy reduced to 0 HP with hit-flash material, non-zero velocity,
        /// flipX, and invulnerability resets cleanly on release and re-acquire at a new coordinate.
        /// </summary>
        [Test]
        public void AcquireEnemy_PreviouslyDamagedMidFlashWithVelocity_ResetsAllStateAndPosition()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedPoolService(enemies: 4, eliteReserved: 1, projectiles: 2, gems: 2, vfx: 2);
            Material defaultMat = CreateTestMaterial("M_DefaultEnemy");
            Material flashMat = CreateTestMaterial("M_SpriteHitFlash");

            PooledEnemy firstEnemy = service.AcquireEnemy(new Vector2(-3f, 4f), defaultMat);
            Assert.IsNotNull(firstEnemy);
            Assert.IsTrue(service.TryGetHandle(firstEnemy.gameObject, out PoolHandle firstHandle));

            firstEnemy.TakeDamage(firstEnemy.MaxHp);
            firstEnemy.SetInvulnerable(true);
            firstEnemy.SetHitFlash(true, flashMat);
            firstEnemy.Rb2D.linearVelocity = new Vector2(7.5f, -4.25f);
            firstEnemy.SpriteRenderer.flipX = true;
            firstEnemy.SpriteRenderer.color = Color.red;
            firstEnemy.transform.localScale = new Vector3(1.5f, 1.5f, 1f);
            firstEnemy.transform.rotation = Quaternion.Euler(0f, 0f, 35f);

            Assert.AreEqual(0f, firstEnemy.CurrentHp, 0.001f);
            Assert.IsTrue(firstEnemy.IsDead);
            Assert.IsTrue(firstEnemy.IsHitFlashActive);
            Assert.AreSame(flashMat, firstEnemy.SpriteRenderer.sharedMaterial);

            // Release mid-flash first to verify OnRelease resets material/collider/velocity immediately.
            bool released = service.Release(firstHandle);
            Assert.IsTrue(released);
            Assert.IsFalse(firstEnemy.IsHitFlashActive);
            Assert.AreSame(defaultMat, firstEnemy.SpriteRenderer.sharedMaterial);
            Assert.AreEqual(Vector2.zero, firstEnemy.Rb2D.linearVelocity);
            Assert.IsFalse(firstEnemy.EnemyCollider.enabled);
            Assert.IsFalse(firstEnemy.SpriteRenderer.enabled);
            Assert.IsFalse(firstEnemy.gameObject.activeSelf);

            // Drain remaining slots so the next AcquireEnemy is guaranteed to reuse the released slot,
            // or verify all acquired slots satisfy clean reset state.
            Vector2 spawnPos = new Vector2(12.5f, -6.75f);

            // Act
            PooledEnemy reacquired = service.AcquireEnemy(spawnPos, defaultMat);

            // Assert
            Assert.IsNotNull(reacquired);
            Assert.IsTrue(reacquired.gameObject.activeSelf);
            Assert.IsFalse(reacquired.IsPooled);
            Assert.AreEqual(reacquired.MaxHp, reacquired.CurrentHp, 0.001f);
            Assert.IsFalse(reacquired.IsDead);
            Assert.IsFalse(reacquired.IsInvulnerable);
            Assert.IsFalse(reacquired.IsHitFlashActive);
            Assert.AreEqual(Vector2.zero, reacquired.Rb2D.linearVelocity);
            Assert.AreSame(defaultMat, reacquired.SpriteRenderer.sharedMaterial);
            Assert.AreEqual(Color.white, reacquired.SpriteRenderer.color);
            Assert.IsFalse(reacquired.SpriteRenderer.flipX);
            Assert.IsTrue(reacquired.SpriteRenderer.enabled);
            Assert.IsTrue(reacquired.EnemyCollider.enabled);
            Assert.AreEqual(Vector3.one, reacquired.transform.localScale);
            Assert.AreEqual(Quaternion.identity, reacquired.transform.rotation);
            Assert.AreEqual(spawnPos, (Vector2)reacquired.transform.position);
        }

        /// <summary>
        /// AC-1 (Edge Case): Verifies a prefabbed <see cref="PooledEnemy"/> with <see cref="TrailRenderer"/>
        /// clears trail geometry and restores default material synchronously when released mid-flash.
        /// </summary>
        [Test]
        public void PooledEnemy_MidFlashReleaseWithTrail_RestoresDefaultMaterialAndDisablesTrail()
        {
            // Arrange
            Material defaultMat = CreateTestMaterial("M_DefaultPrefab");
            Material flashMat = CreateTestMaterial("M_HitFlashPrefab");

            var enemyTemplate = new GameObject("EnemyTemplate");
            enemyTemplate.SetActive(false);
            createdObjects.Add(enemyTemplate);

            var templateRenderer = enemyTemplate.AddComponent<SpriteRenderer>();
            templateRenderer.sharedMaterial = defaultMat;
            enemyTemplate.AddComponent<CircleCollider2D>();
            var templateRb = enemyTemplate.AddComponent<Rigidbody2D>();
            templateRb.gravityScale = 0f;
            enemyTemplate.AddComponent<TrailRenderer>();
            enemyTemplate.AddComponent<PooledEnemy>();

            ObjectPoolService service = CreateInitializedPoolService(
                enemies: 1, eliteReserved: 0, projectiles: 1, gems: 1, vfx: 1,
                enemyPrefab: enemyTemplate);

            Assert.IsTrue(service.TryAcquireEnemy(new Vector2(2f, 3f), out PoolHandle handle, out PooledEnemy enemy));
            TrailRenderer enemyTrail = enemy.GetComponent<TrailRenderer>();
            Assert.IsNotNull(enemyTrail);
            Assert.IsTrue(enemyTrail.enabled);
            enemy.SetHitFlash(true, flashMat);
            enemy.TakeDamage(5f);

            // Act
            bool released = service.Release(handle);

            // Assert
            Assert.IsTrue(released);
            Assert.AreSame(defaultMat, enemy.SpriteRenderer.sharedMaterial);
            Assert.IsFalse(enemy.IsHitFlashActive);
            Assert.IsFalse(enemyTrail.enabled);
            Assert.AreEqual(0, enemyTrail.positionCount);
            Assert.AreEqual(enemy.MaxHp, enemy.CurrentHp, 0.001f);

            // Re-acquire the exact single slot and verify trail/collider/material are cleanly restored.
            PooledEnemy reacquired = service.AcquireEnemy(new Vector2(-8f, 1f));
            Assert.AreSame(enemy, reacquired);
            Assert.IsTrue(enemyTrail.enabled);
            Assert.AreSame(defaultMat, reacquired.SpriteRenderer.sharedMaterial);
            Assert.AreEqual(new Vector2(-8f, 1f), (Vector2)reacquired.transform.position);
        }

        /// <summary>
        /// AC-2: Verifies calling <see cref="ObjectPoolService.Release"/> twice consecutively with the same handle
        /// decrements active count once on the first call and behaves as a safe no-op on the second call.
        /// </summary>
        [Test]
        public void Release_CalledTwiceConsecutively_DecrementsActiveOnceAndNoOpsSecond()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedPoolService(enemies: 3, eliteReserved: 1, projectiles: 2, gems: 2, vfx: 2);
            Assert.IsTrue(service.TryAcquireEnemy(Vector2.zero, out PoolHandle handle, out PooledEnemy enemy));
            Assert.AreEqual(1, service.ActiveEnemyCount);
            Assert.AreEqual(2, service.AvailableEnemyCount);

            // Act
            bool firstRelease = service.Release(handle);
            bool secondRelease = service.Release(handle);

            // Assert
            Assert.IsTrue(firstRelease, "First release of an active handle must succeed.");
            Assert.IsFalse(secondRelease, "Second release of the same handle must be a safe no-op.");
            Assert.AreEqual(0, service.ActiveEnemyCount);
            Assert.AreEqual(3, service.AvailableEnemyCount);
            Assert.IsTrue(enemy.IsPooled);
            Assert.IsFalse(enemy.gameObject.activeSelf);
        }

        /// <summary>
        /// AC-2 (Edge Case): Verifies a stale <see cref="PoolHandle"/> from an earlier generation
        /// is rejected after the same slot has been released and re-acquired.
        /// </summary>
        [Test]
        public void Release_StaleHandleFromPriorGeneration_IsRejectedWithoutAffectingReacquiredInstance()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedPoolService(enemies: 1, eliteReserved: 0, projectiles: 1, gems: 1, vfx: 1);
            Assert.IsTrue(service.TryAcquireEnemy(new Vector2(1f, 1f), out PoolHandle staleHandle, out PooledEnemy firstEnemy));
            Assert.IsTrue(service.Release(staleHandle));

            Assert.IsTrue(service.TryAcquireEnemy(new Vector2(5f, 5f), out PoolHandle freshHandle, out PooledEnemy reacquiredEnemy));
            Assert.AreSame(firstEnemy, reacquiredEnemy);
            Assert.AreEqual(staleHandle.Id, freshHandle.Id, "Same EntityId slot was reused.");
            Assert.Greater(freshHandle.GenerationId, staleHandle.GenerationId, "GenerationId must increment on re-acquire.");

            // Act
            bool staleRelease = service.Release(staleHandle);

            // Assert
            Assert.IsFalse(staleRelease, "Stale handle from prior generation must be ignored.");
            Assert.AreEqual(1, service.ActiveEnemyCount);
            Assert.AreEqual(0, service.AvailableEnemyCount);
            Assert.IsTrue(service.IsHandleActive(freshHandle));
            Assert.IsFalse(service.IsHandleActive(staleHandle));
            Assert.IsTrue(reacquiredEnemy.gameObject.activeSelf);
        }

        /// <summary>
        /// AC-2 (Edge Case): Verifies invalid or default <see cref="PoolHandle"/> values are safely ignored.
        /// </summary>
        [Test]
        public void Release_InvalidHandle_ReturnsFalseAndLeavesCountsUnchanged()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedPoolService(enemies: 2, eliteReserved: 0, projectiles: 2, gems: 2, vfx: 2);
            service.Acquire(PoolCategory.Projectile, Vector2.zero, out _);

            // Act
            bool invalidResult = service.Release(PoolHandle.Invalid);
            bool defaultResult = service.Release(default);

            // Assert
            Assert.IsFalse(invalidResult);
            Assert.IsFalse(defaultResult);
            Assert.AreEqual(1, service.ActiveProjectileCount);
            Assert.AreEqual(1, service.AvailableProjectileCount);
        }

        /// <summary>
        /// AC-3: Verifies <see cref="ObjectPoolService"/> keys handles and lookups by Unity 6.6 <see cref="EntityId"/>
        /// (<c>Object.GetEntityId()</c>) and rejects lookups once released.
        /// </summary>
        [Test]
        public void ObjectPoolService_EntityIdLookup_MatchesObjectGetEntityIdAndClearsWhenReleased()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedPoolService(enemies: 2, eliteReserved: 0, projectiles: 2, gems: 2, vfx: 2);
            GameObject projectile = service.Acquire(PoolCategory.Projectile, new Vector2(3f, -2f), out PoolHandle handle);

            // Act & Assert
            Assert.IsNotNull(projectile);
            Assert.IsTrue(handle.IsValid);
            Assert.IsTrue(handle.Id.IsValid());
            Assert.AreEqual(projectile.GetEntityId(), handle.Id);

            Assert.IsTrue(service.TryGetPooledObject(handle, out GameObject resolved));
            Assert.AreSame(projectile, resolved);

            Assert.IsTrue(service.TryGetHandle(projectile, out PoolHandle resolvedHandle));
            Assert.AreEqual(handle, resolvedHandle);

            Assert.IsTrue(service.Release(handle));
            Assert.IsFalse(service.TryGetPooledObject(handle, out _));
            Assert.IsFalse(service.TryGetHandle(projectile, out PoolHandle clearedHandle));
            Assert.AreEqual(PoolHandle.Invalid, clearedHandle);
        }

        /// <summary>
        /// AC-3: Verifies <see cref="GameEventBus"/> decorates its static reset hook with
        /// <see cref="RuntimeInitializeLoadType.SubsystemRegistration"/> and clears all listeners on reset.
        /// </summary>
        [Test]
        public void GameEventBus_SubsystemRegistrationReset_ClearsAllStaticListeners()
        {
            // Arrange
            int enemyKilledCalls = 0;
            int runResetCalls = 0;
            int playerDiedCalls = 0;

            GameEventBus.OnEnemyKilled += _ => enemyKilledCalls++;
            GameEventBus.OnRunReset += () => runResetCalls++;
            GameEventBus.OnPlayerDied += () => playerDiedCalls++;

            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Bat, Vector2.one, 2));
            GameEventBus.RaiseRunReset();
            GameEventBus.RaisePlayerDied();

            Assert.AreEqual(1, enemyKilledCalls);
            Assert.AreEqual(1, runResetCalls);
            Assert.AreEqual(1, playerDiedCalls);

            // Act: Verify SubsystemRegistration attribute exists and invoke reset.
            MethodInfo resetHook = typeof(GameEventBus).GetMethod(
                "OnSubsystemRegistration",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(resetHook, "GameEventBus must declare a static SubsystemRegistration hook.");

            var attr = resetHook.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>();
            Assert.IsNotNull(attr);
            Assert.AreEqual(RuntimeInitializeLoadType.SubsystemRegistration, attr.loadType);

            resetHook.Invoke(null, null);

            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Skeleton, Vector2.zero, 3));
            GameEventBus.RaiseRunReset();
            GameEventBus.RaisePlayerDied();

            // Assert
            Assert.AreEqual(1, enemyKilledCalls, "Stale OnEnemyKilled listener must be cleared on SubsystemRegistration.");
            Assert.AreEqual(1, runResetCalls, "Stale OnRunReset listener must be cleared on SubsystemRegistration.");
            Assert.AreEqual(1, playerDiedCalls, "Stale OnPlayerDied listener must be cleared on SubsystemRegistration.");
        }

        /// <summary>
        /// AC-3: Verifies <see cref="RunLifecycleController.ResetRun"/> returns all active entities across
        /// all four pool categories, disables enemy colliders, preserves ScriptableObject config assets,
        /// notifies resettables, and raises <see cref="GameEventBus.OnRunReset"/>.
        /// </summary>
        [Test]
        public void RunLifecycleController_ResetRun_ReleasesAllCategoriesDisablesCollidersAndRaisesRunReset()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedPoolService(enemies: 4, eliteReserved: 1, projectiles: 3, gems: 3, vfx: 2);
            EnemyConfigSO batConfig = EnemyConfigSO.CreateRuntimeInstance(EnemyType.Bat, hp: 18f);
            createdObjects.Add(batConfig);

            var lifecycleHost = new GameObject("RunLifecycleController_TestHost");
            createdObjects.Add(lifecycleHost);
            var lifecycle = lifecycleHost.AddComponent<RunLifecycleController>();
            lifecycle.Configure(service);

            var resettable = new FakeResettable();
            lifecycle.RegisterResettable(resettable);

            int runResetRaised = 0;
            GameEventBus.OnRunReset += () => runResetRaised++;

            Assert.IsTrue(service.TryAcquireEnemy(new Vector2(2f, 2f), out PoolHandle enemyHandle1, out PooledEnemy enemy1, batConfig));
            Assert.IsTrue(service.TryAcquireEnemy(new Vector2(-2f, 2f), out PoolHandle enemyHandle2, out PooledEnemy enemy2, batConfig));
            GameObject proj = service.Acquire(PoolCategory.Projectile, Vector2.right, out PoolHandle projHandle);
            GameObject gem = service.Acquire(PoolCategory.Gem, Vector2.up, out PoolHandle gemHandle);
            GameObject vfx = service.Acquire(PoolCategory.Vfx, Vector2.down, out PoolHandle vfxHandle);

            Assert.AreEqual(5, service.TotalActiveCount);
            Assert.IsTrue(enemy1.EnemyCollider.enabled);
            Assert.IsTrue(enemy2.EnemyCollider.enabled);

            // Act
            lifecycle.ResetRun();

            // Assert
            Assert.AreEqual(0, service.TotalActiveCount);
            Assert.AreEqual(service.TotalPrewarmedCount, service.TotalAvailableCount);
            Assert.AreEqual(0, service.ActiveEnemyCount);
            Assert.AreEqual(0, service.ActiveProjectileCount);
            Assert.AreEqual(0, service.ActiveGemCount);
            Assert.AreEqual(0, service.ActiveVfxCount);

            Assert.IsFalse(enemy1.gameObject.activeSelf);
            Assert.IsFalse(enemy2.gameObject.activeSelf);
            Assert.IsFalse(enemy1.EnemyCollider.enabled);
            Assert.IsFalse(enemy2.EnemyCollider.enabled);
            Assert.IsFalse(proj.activeSelf);
            Assert.IsFalse(gem.activeSelf);
            Assert.IsFalse(vfx.activeSelf);

            Assert.IsFalse(service.IsHandleActive(enemyHandle1));
            Assert.IsFalse(service.IsHandleActive(enemyHandle2));
            Assert.IsFalse(service.IsHandleActive(projHandle));
            Assert.IsFalse(service.IsHandleActive(gemHandle));
            Assert.IsFalse(service.IsHandleActive(vfxHandle));

            Assert.AreEqual(1, resettable.ResetCount);
            Assert.AreEqual(1, lifecycle.RunResetCount);
            Assert.AreEqual(1, runResetRaised);
            Assert.AreEqual(18f, batConfig.MaxHp, 0.001f, "EnemyConfigSO must remain unmutated.");
        }

        /// <summary>
        /// AC-3: Verifies <see cref="RunLifecycleController.ReleaseAll"/> clears all active instances
        /// without invoking <see cref="GameEventBus.OnRunReset"/>.
        /// </summary>
        [Test]
        public void RunLifecycleController_ReleaseAll_DrainsAllActivePoolsWithoutRaisingRunReset()
        {
            // Arrange
            ObjectPoolService service = CreateInitializedPoolService(enemies: 2, eliteReserved: 0, projectiles: 2, gems: 2, vfx: 2);
            var lifecycleHost = new GameObject("RunLifecycleController_ReleaseAllHost");
            createdObjects.Add(lifecycleHost);
            var lifecycle = lifecycleHost.AddComponent<RunLifecycleController>();
            lifecycle.Configure(service);

            int runResetRaised = 0;
            GameEventBus.OnRunReset += () => runResetRaised++;

            PooledEnemy enemy = service.AcquireEnemy(Vector2.one);
            service.Acquire(PoolCategory.Projectile, Vector2.zero, out _);
            service.Acquire(PoolCategory.Gem, Vector2.zero, out _);
            service.Acquire(PoolCategory.Vfx, Vector2.zero, out _);
            Assert.AreEqual(4, service.TotalActiveCount);

            // Act
            lifecycle.ReleaseAll();

            // Assert
            Assert.AreEqual(0, service.TotalActiveCount);
            Assert.AreEqual(service.TotalPrewarmedCount, service.TotalAvailableCount);
            Assert.IsFalse(enemy.EnemyCollider.enabled);
            Assert.IsFalse(enemy.gameObject.activeSelf);
            Assert.AreEqual(0, runResetRaised);
        }

        private ObjectPoolService CreateInitializedPoolService(
            int enemies,
            int eliteReserved,
            int projectiles,
            int gems,
            int vfx,
            GameObject enemyPrefab = null)
        {
            PoolConfigSO config = PoolConfigSO.CreateRuntimeInstance(enemies, eliteReserved, projectiles, gems, vfx, 1.0f);
            createdObjects.Add(config);

            var host = new GameObject("ObjectPoolService_EditModeTestHost");
            host.SetActive(false);
            createdObjects.Add(host);

            var service = host.AddComponent<ObjectPoolService>();
            service.Configure(config, enemy: enemyPrefab);
            service.InitializePools();
            return service;
        }

        private Material CreateTestMaterial(string materialName)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Lit-Default");
            }

            if (shader == null)
            {
                shader = Shader.Find("Hidden/InternalErrorShader");
            }

            var mat = new Material(shader) { name = materialName };
            createdObjects.Add(mat);
            return mat;
        }
    }
}
