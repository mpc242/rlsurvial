using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode.Admin
{
    /// <summary>
    /// EditMode unit tests verifying all runtime hooks exposed for the Unity Editor Admin Tool:
    /// Monster Config 1 vs Config 2 profiles, Weapon/Passive/Bonus-Stat level stepping &amp; removal,
    /// pace milestone time-jumping, Boss Phase 1/2 switching, Full Heal, God Mode, and No-Cooldown Surge.
    /// </summary>
    public sealed class AdminToolRuntimeHooksTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                if (spawnedObjects[i] != null)
                {
                    Object.DestroyImmediate(spawnedObjects[i]);
                }
            }

            spawnedObjects.Clear();
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
        }

        [Test]
        public void MonsterPacingProfiles_Config1CurrentVsConfig2Original_MatchExactMultipliersAndUpdateActiveEnemies()
        {
            // Config 1 (Current): 0.60 / 0.62 / 0.64 / 0.66, no post-Lv15 scaling
            WaveDirector.GetPaceMultipliers(1, 1, MonsterPacingConfigProfile.Config1Current, out float c1r1, out float c1h1, out float c1s1, out float c1k1);
            WaveDirector.GetPaceMultipliers(4, 20, MonsterPacingConfigProfile.Config1Current, out float c1r4, out float c1h4, out float c1s4, out float c1k4);
            Assert.AreEqual(0.60f, c1r1, 0.0001f);
            Assert.AreEqual(0.60f, c1h1, 0.0001f);
            Assert.AreEqual(0.60f, c1s1, 0.0001f);
            Assert.AreEqual(1.00f, c1k1, 0.0001f);
            Assert.AreEqual(0.66f, c1r4, 0.0001f);
            Assert.AreEqual(0.66f, c1h4, 0.0001f);
            Assert.AreEqual(0.66f, c1s4, 0.0001f);
            Assert.AreEqual(0.40f, c1k4, 0.0001f);

            // Config 2 (Original): 0.82/1.20/1.50/1.85 spawn, 0.78/1.15/1.65/2.45 HP, 0.94/1.08/1.20/1.32 speed + Lv15+ scaling
            WaveDirector.GetPaceMultipliers(1, 1, MonsterPacingConfigProfile.Config2Original, out float c2r1, out float c2h1, out float c2s1, out float c2k1);
            WaveDirector.GetPaceMultipliers(2, 5, MonsterPacingConfigProfile.Config2Original, out float c2r2, out float c2h2, out float c2s2, out float c2k2);
            WaveDirector.GetPaceMultipliers(3, 10, MonsterPacingConfigProfile.Config2Original, out float c2r3, out float c2h3, out float c2s3, out float c2k3);
            WaveDirector.GetPaceMultipliers(4, 15, MonsterPacingConfigProfile.Config2Original, out float c2r4, out float c2h4, out float c2s4, out float c2k4);
            WaveDirector.GetPaceMultipliers(4, 20, MonsterPacingConfigProfile.Config2Original, out _, out float c2h4Lv20, out float c2s4Lv20, out _);

            Assert.AreEqual(0.82f, c2r1, 0.0001f);
            Assert.AreEqual(0.78f, c2h1, 0.0001f);
            Assert.AreEqual(0.94f, c2s1, 0.0001f);
            Assert.AreEqual(1.00f, c2k1, 0.0001f);

            Assert.AreEqual(1.20f, c2r2, 0.0001f);
            Assert.AreEqual(1.15f, c2h2, 0.0001f);
            Assert.AreEqual(1.08f, c2s2, 0.0001f);
            Assert.AreEqual(0.85f, c2k2, 0.0001f);

            Assert.AreEqual(1.50f, c2r3, 0.0001f);
            Assert.AreEqual(1.65f, c2h3, 0.0001f);
            Assert.AreEqual(1.20f, c2s3, 0.0001f);
            Assert.AreEqual(0.60f, c2k3, 0.0001f);

            Assert.AreEqual(1.85f, c2r4, 0.0001f);
            Assert.AreEqual(2.45f, c2h4, 0.0001f);
            Assert.AreEqual(1.32f, c2s4, 0.0001f);
            Assert.AreEqual(0.40f, c2k4, 0.0001f);

            Assert.AreEqual(2.45f + 5 * 0.05f, c2h4Lv20, 0.0001f);
            Assert.AreEqual(1.32f + 5 * 0.012f, c2s4Lv20, 0.0001f);

            // Live profile toggle updates existing active regular enemies immediately
            WaveDirector director = CreateWaveHarness(out ObjectPoolService pool, out _);
            PooledEnemy activeEnemy = pool.AcquireEnemy(new Vector2(6f, 0f));
            Assert.IsNotNull(activeEnemy);

            director.SetMonsterPacingProfile(MonsterPacingConfigProfile.Config2Original);
            Assert.AreEqual(MonsterPacingConfigProfile.Config2Original, director.ActiveMonsterPacingProfile);
            Assert.AreEqual(0.94f, activeEnemy.RuntimeSpeedMultiplier, 0.0001f);

            director.SetMonsterPacingProfile(MonsterPacingConfigProfile.Config1Current);
            Assert.AreEqual(0.60f, activeEnemy.RuntimeSpeedMultiplier, 0.0001f);
        }

        [Test]
        public void LoadoutAndBonusStatsAdmin_IncrementClampsAtMaxAndDecrementAtLv1RemovesCleanly()
        {
            var host = new GameObject("AdminLoadoutHost");
            spawnedObjects.Add(host);

            var health = host.AddComponent<HealthDamageService>();
            health.Configure(targetMaxHp: 100, initialHp: 100);

            var movement = host.AddComponent<PlayerMovement>();
            var xp = host.AddComponent<XpDraftService>();
            var flags = RunFeatureFlags.CreateRuntimeInstance(verticalSliceWeaponsEnabled: true);
            spawnedObjects.Add(flags);

            var weapons = host.AddComponent<AutoWeaponManager>();
            weapons.Configure(targetHealthService: health, targetFeatureFlags: flags);
            weapons.ConfigureRuntimeCombat(targetPlayerMovement: movement, targetXpDraftService: xp);

            int loadoutChangedCount = 0;
            weapons.OnLoadoutChanged += () => loadoutChangedCount++;

            // Weapon: starts unowned -> +1 -> Lv1 -> Lv3 (clamped) -> decrement to 0 removes cleanly
            Assert.AreEqual(0, weapons.GetWeaponLevel(WeaponConfigSO.ReaperScytheId));
            weapons.SetWeaponLevelAdmin(WeaponConfigSO.ReaperScytheId, 1);
            Assert.AreEqual(1, weapons.GetWeaponLevel(WeaponConfigSO.ReaperScytheId));
            weapons.SetWeaponLevelAdmin(WeaponConfigSO.ReaperScytheId, 5);
            Assert.AreEqual(3, weapons.GetWeaponLevel(WeaponConfigSO.ReaperScytheId));
            weapons.SetWeaponLevelAdmin(WeaponConfigSO.ReaperScytheId, 0);
            Assert.AreEqual(0, weapons.GetWeaponLevel(WeaponConfigSO.ReaperScytheId));
            Assert.IsFalse(weapons.IsWeaponOwned(WeaponConfigSO.ReaperScytheId));

            // Passive: Blood Ember Lv1..3 adjusts MaxHP & Armor, removing at 0 restores baseline
            weapons.SetPassiveLevelAdmin(PassiveConfigSO.BloodEmberId, 2);
            Assert.AreEqual(2, weapons.GetPassiveLevel(PassiveConfigSO.BloodEmberId));
            Assert.AreEqual(130, health.MaxHp);
            Assert.AreEqual(4, health.FlatArmor);

            weapons.SetPassiveLevelAdmin(PassiveConfigSO.BloodEmberId, 0);
            Assert.AreEqual(0, weapons.GetPassiveLevel(PassiveConfigSO.BloodEmberId));
            Assert.AreEqual(100, health.MaxHp);
            Assert.AreEqual(0, health.FlatArmor);

            // Bonus stats & level
            weapons.SetFallbackDamageStacksAdmin(3);
            Assert.AreEqual(3, weapons.FallbackDamageStacks);
            Assert.AreEqual(0.24f, weapons.FallbackDamageBonus, 0.0001f);

            weapons.SetAdminBonusStatStacks(moveSpeedStacks: 2, attackSpeedStacks: 3, maxHpStacks: 2, flatArmorStacks: 3, magnetStacks: 2);
            Assert.AreEqual(0.20f, movement.PassiveSpeedBonus, 0.0001f);
            Assert.AreEqual(0.30f, weapons.PassiveAttackSpeedBonus, 0.0001f);
            Assert.AreEqual(140, health.MaxHp);
            Assert.AreEqual(6, health.FlatArmor);
            Assert.AreEqual(0.50f, xp.PassiveMagnetBonus, 0.0001f);

            xp.SetLevelAdmin(12);
            Assert.AreEqual(12, xp.CurrentLevel);
            Assert.IsFalse(xp.IsDraftOpen);
            Assert.Greater(loadoutChangedCount, 0);

            // ResetRun clears all admin bonus stats
            weapons.ResetRun();
            Assert.AreEqual(0, weapons.FallbackDamageStacks);
            Assert.AreEqual(0, weapons.AdminMoveSpeedBonusStacks);
            Assert.AreEqual(0, weapons.AdminMaxHpBonusStacks);
            Assert.AreEqual(100, health.MaxHp);
        }

        [Test]
        public void PaceMilestoneJumpAndBossPhaseAdmin_SwitchCleanlyWithoutSnapBack()
        {
            WaveDirector director = CreateWaveHarness(out ObjectPoolService pool, out _);
            PooledEnemy activeEnemy = pool.AcquireEnemy(new Vector2(6f, 0f));
            Assert.IsNotNull(activeEnemy);

            // Raise player level high first (Lv12 normally forces Pace Tier 3)
            GameEventBus.RaiseXpChanged(new XpChangedEvent(0, 100, 12, 0));

            // Jump to 3:30 (Mốc 3) then back to 0:00 (Mốc 1) — must stay at Mốc 1 even at Lv12
            director.JumpToPaceMilestoneAdmin(210f);
            Assert.AreEqual(210f, director.ElapsedSeconds, 0.001f);
            Assert.AreEqual(3, director.CurrentPaceTier);
            Assert.AreEqual(0.64f, activeEnemy.RuntimeSpeedMultiplier, 0.0001f);

            director.JumpToPaceMilestoneAdmin(0f);
            Assert.AreEqual(0f, director.ElapsedSeconds, 0.001f);
            Assert.AreEqual(1, director.CurrentPaceTier);
            director.TickWave(0.1f);
            Assert.AreEqual(1, director.CurrentPaceTier);

            // Boss Phase 2 auto-spawns Boss and activates Phase 2 enraged visual/speed/HP<=50%
            Assert.IsTrue(director.SetBossPhaseAdmin(2));
            Assert.IsTrue(director.IsBossActive);
            Assert.IsNotNull(director.ActiveBoss);
            Assert.AreEqual(2, director.BossPhase);
            Assert.IsTrue(director.ActiveBoss.IsBossPhase2Enraged);
            Assert.LessOrEqual(director.ActiveBoss.CurrentHp, director.ActiveBoss.MaxHp * 0.5f + 0.01f);

            // Switching back to Phase 1 restores Phase 1 visual, normal speed, full HP, and stays Phase 1 on TickWave
            Assert.IsTrue(director.SetBossPhaseAdmin(1));
            Assert.AreEqual(1, director.BossPhase);
            Assert.IsFalse(director.ActiveBoss.IsBossPhase2Enraged);
            Assert.AreEqual(1.0f, director.ActiveBoss.RuntimeSpeedMultiplier, 0.0001f);
            Assert.Greater(director.ActiveBoss.CurrentHp, director.ActiveBoss.MaxHp * 0.5f);
            director.TickWave(0.1f);
            Assert.AreEqual(1, director.BossPhase);
        }

        [Test]
        public void PlayerCheatsAdmin_HealFullGodModeAndNoCooldownSurgeWorkEndToEnd()
        {
            var host = new GameObject("AdminPlayerCheatHost");
            spawnedObjects.Add(host);

            var health = host.AddComponent<HealthDamageService>();
            health.Configure(targetMaxHp: 100, initialHp: 45);

            var surge = host.AddComponent<LastBreathSurgeController>();
            surge.Configure(health);

            // Heal Full
            int healed = health.HealFullAdmin();
            Assert.AreEqual(55, healed);
            Assert.AreEqual(100, health.CurrentHp);

            // God Mode blocks all damage; turning OFF resumes normal damage
            health.SetAdminGodMode(true);
            Assert.IsTrue(health.IsAdminGodMode);
            Assert.IsTrue(health.IsInvulnerable);
            Assert.IsFalse(health.ApplyPlayerHit(50, isTelegraphedBossHit: true));
            Assert.AreEqual(100, health.CurrentHp);

            health.SetAdminGodMode(false);
            Assert.IsFalse(health.IsAdminGodMode);
            Assert.IsTrue(health.ApplyPlayerHit(20, isTelegraphedBossHit: false));
            Assert.AreEqual(80, health.CurrentHp);

            // Activate Surge at 80% HP with NO cooldown on expiry
            Assert.IsTrue(surge.ActivateSurgeAdminNoCooldown());
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.Greater(surge.OverloadRemainingTimer, 4.5f);

            // Tick past 5.0s overload -> transitions directly to Ready (0s Cooldown)
            for (int i = 0; i < 120; i++)
            {
                surge.TickSurge(0.05f);
            }

            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.AreEqual(0f, surge.CooldownRemainingTimer, 0.0001f);
        }

        private WaveDirector CreateWaveHarness(out ObjectPoolService poolService, out RunStateManager stateManager)
        {
            var poolGo = new GameObject("PoolService_AdminTest");
            spawnedObjects.Add(poolGo);
            poolGo.SetActive(false);
            poolService = poolGo.AddComponent<ObjectPoolService>();
            PoolConfigSO poolConfig = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(poolConfig);
            poolService.Configure(poolConfig);
            poolGo.SetActive(true);
            poolService.InitializePools();

            var arenaGo = new GameObject("Arena_AdminTest");
            spawnedObjects.Add(arenaGo);
            var arena = arenaGo.AddComponent<ArenaBounds>();

            var playerGo = new GameObject("Player_AdminTest");
            spawnedObjects.Add(playerGo);

            var lifecycleGo = new GameObject("Lifecycle_AdminTest");
            spawnedObjects.Add(lifecycleGo);
            var lifecycle = lifecycleGo.AddComponent<RunLifecycleController>();
            lifecycle.Configure(poolService);

            var stateGo = new GameObject("RunState_AdminTest");
            spawnedObjects.Add(stateGo);
            stateManager = stateGo.AddComponent<RunStateManager>();
            stateManager.Configure(null, null);
            stateManager.StartPlaying();
            lifecycle.RegisterResettable(stateManager);

            var coordinatorGo = new GameObject("Coordinator_AdminTest");
            spawnedObjects.Add(coordinatorGo);
            var coordinator = coordinatorGo.AddComponent<SimulationCoordinator>();
            coordinator.Configure(stateManager);

            WaveDirectorConfigSO dirConfig = WaveDirectorConfigSO.CreateRuntimeDefault(480f);
            spawnedObjects.Add(dirConfig);

            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(
                bossModeEnabled: true,
                pumpkinGhoulEnabled: true,
                metaProgressionEnabled: false,
                verticalSliceWeaponsEnabled: true);
            spawnedObjects.Add(flags);

            var directorGo = new GameObject("WaveDirector_AdminTest");
            spawnedObjects.Add(directorGo);
            WaveDirector director = directorGo.AddComponent<WaveDirector>();
            director.Configure(
                customDirectorConfig: dirConfig,
                customFeatureFlags: flags,
                targetPoolService: poolService,
                targetCoordinator: coordinator,
                targetRunStateManager: stateManager,
                targetLifecycleController: lifecycle,
                targetArenaBounds: arena,
                targetPlayerTransform: playerGo.transform);

            return director;
        }
    }
}
