using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Game.Tests.EditMode.Health
{
    /// <summary>
    /// EditMode verification suite for Story 3-3 (<c>TR-health-003</c>, <c>ADR-0002</c>, <c>ADR-0004</c>, <c>ADR-0006</c>):
    /// <c>player_max_hp</c> clamping (<c>[80, 370]</c>) with mid-run MaxHP delta addition, <c>ApplyHeal</c>
    /// clamping (<c>Overheal = 0</c>) and <c>Dead</c> heal lock, timed <c>0.08s</c> URP 2D SRP-Batcher
    /// <c>sharedMaterial</c> hit-flash restoration (expiry and mid-flash <c>OnRelease()</c>),
    /// <c>40</c>-slot FIFO pooled damage text VFX lifecycle, zero GC allocations, and zero
    /// <c>MaterialPropertyBlock</c> / <c>.material</c> usage across runtime scripts.
    /// </summary>
    public sealed class HealthClampAndVfxTests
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
        /// AC-1: Verifies <see cref="HealthDamageService.RecalculateMaxHp"/>, <see cref="HealthDamageService.SetMaxHp"/>,
        /// <see cref="HealthDamageService.Configure"/>, and <see cref="HealthDamageService.ResetRun"/> clamp
        /// <c>player_max_hp</c> strictly to <c>[80, 370]</c>.
        /// </summary>
        [Test]
        public void MaxHp_RecalculateConfigureAndResetRun_ClampStrictlyTo80And370()
        {
            // Arrange
            HealthDamageService service = CreateHealthService(maxHp: 50);
            Assert.AreEqual(80, service.MaxHp, "Configure(50) must clamp up to MinPlayerMaxHp (80).");
            Assert.AreEqual(80, service.CurrentHp);

            // Act & Assert: Lower and upper RecalculateMaxHp bounds
            int clampedMin = service.RecalculateMaxHp(baseHp: 50, passiveHpBonus: 0f, metaHpBonus: 0);
            Assert.AreEqual(80, clampedMin);
            Assert.AreEqual(80, service.MaxHp);

            int clampedMax = service.RecalculateMaxHp(baseHp: 200, passiveHpBonus: 0.6f, metaHpBonus: 200);
            Assert.AreEqual(370, clampedMax);
            Assert.AreEqual(370, service.MaxHp);

            // ResetRun preserves [80, 370] clamping even on large configured MaxHp
            service.Configure(targetMaxHp: 500);
            Assert.AreEqual(370, service.MaxHp);
            service.ResetRun();
            Assert.AreEqual(370, service.MaxHp);
            Assert.AreEqual(370, service.CurrentHp);
        }

        /// <summary>
        /// AC-1: Verifies mid-run <c>player_max_hp</c> increase (<c>100 -&gt; 130</c> while at <c>50/100</c>)
        /// adds the exact <c>+30</c> delta to <c>currentHp</c> (<c>80/130</c>) and emits <see cref="GameEventBus.OnHpChanged"/>.
        /// </summary>
        [Test]
        public void RecalculateMaxHp_MidRunIncreaseAt50Of100_AddsExactDeltaToCurrentHpAndEmitsOnHpChanged()
        {
            // Arrange
            HealthDamageService service = CreateHealthService(maxHp: 100, initialHp: 50);
            HpChangedEvent lastHp = default;
            int hpChangedCalls = 0;
            GameEventBus.OnHpChanged += evt =>
            {
                hpChangedCalls++;
                lastHp = evt;
            };

            // Act: base 100, +20% passive, +10 meta => 130 MaxHP
            int newMax = service.RecalculateMaxHp(baseHp: 100, passiveHpBonus: 0.2f, metaHpBonus: 10);

            // Assert
            Assert.AreEqual(130, newMax);
            Assert.AreEqual(130, service.MaxHp);
            Assert.AreEqual(80, service.CurrentHp);
            Assert.AreEqual(1, hpChangedCalls);
            Assert.AreEqual(new HpChangedEvent(80, 130), lastHp);

            // Edge case: downward SetMaxHp clamps currentHp below new ceiling cleanly
            service.ApplyHeal(40); // 120 / 130
            int shrunkMax = service.SetMaxHp(90, addPositiveDeltaToCurrent: false);
            Assert.AreEqual(90, shrunkMax);
            Assert.AreEqual(90, service.CurrentHp);

            // Edge case: SetMaxHp / RecalculateMaxHp while Dead never revives currentHp above 0
            service.Configure(targetMaxHp: 100, initialHp: 10);
            Assert.IsTrue(service.ApplyPlayerHit(25));
            Assert.IsTrue(service.IsDead);
            service.SetMaxHp(150);
            service.RecalculateMaxHp(baseHp: 120, passiveHpBonus: 0.2f, metaHpBonus: 20);
            Assert.AreEqual(0, service.CurrentHp);
            Assert.IsTrue(service.IsDead);
        }

        /// <summary>
        /// AC-1: Verifies <see cref="HealthDamageService.ApplyHeal"/> heals <c>20 -&gt; 50</c> on <c>ApplyHeal(30)</c>,
        /// caps at <c>100/100</c> (<c>Overheal = 0</c>) on <c>ApplyHeal(80)</c>, and honors the <c>30%</c> cap when
        /// <paramref name="allowAboveLowHpThreshold"/> is <c>false</c>.
        /// </summary>
        [Test]
        public void ApplyHeal_From20Of100_CapsAtMaxHpWithZeroOverhealAndHonorsLowHpCap()
        {
            // Arrange
            HealthDamageService service = CreateHealthService(maxHp: 100, initialHp: 20);
            HpChangedEvent lastHp = default;
            int hpChangedCalls = 0;
            GameEventBus.OnHpChanged += evt =>
            {
                hpChangedCalls++;
                lastHp = evt;
            };

            // Act 1: 20 + 30 -> 50
            int healed1 = service.ApplyHeal(30);
            Assert.AreEqual(30, healed1);
            Assert.AreEqual(50, service.CurrentHp);
            Assert.AreEqual(1, hpChangedCalls);
            Assert.AreEqual(new HpChangedEvent(50, 100), lastHp);

            // Act 2: 50 + 80 -> clamped to 100 (Overheal = 0)
            int healed2 = service.ApplyHeal(80);
            Assert.AreEqual(50, healed2);
            Assert.AreEqual(100, service.CurrentHp);
            Assert.AreEqual(2, hpChangedCalls);
            Assert.AreEqual(new HpChangedEvent(100, 100), lastHp);

            // Act 3: Full HP ignores extra heal
            int healed3 = service.ApplyHeal(25);
            Assert.AreEqual(0, healed3);
            Assert.AreEqual(100, service.CurrentHp);
            Assert.AreEqual(2, hpChangedCalls);

            // Act 4: Low-HP threshold cap (<= floor(100 * 0.30) = 30)
            service.Configure(targetMaxHp: 100, initialHp: 20);
            int lowCapHeal = service.ApplyHeal(25, allowAboveLowHpThreshold: false);
            Assert.AreEqual(10, lowCapHeal);
            Assert.AreEqual(30, service.CurrentHp);
        }

        /// <summary>
        /// AC-2: Verifies that once <c>currentHp</c> reaches <c>0</c> (<c>Dead</c>), calling
        /// <see cref="HealthDamageService.ApplyHeal"/> is rejected (<c>0</c> healed, <c>currentHp == 0</c>)
        /// until <see cref="HealthDamageService.ResetRun"/> restores alive run state.
        /// </summary>
        [Test]
        public void ApplyHeal_WhenDead_RejectsHealUntilResetRun()
        {
            // Arrange
            HealthDamageService service = CreateHealthService(maxHp: 100, initialHp: 10);
            Assert.IsTrue(service.ApplyPlayerHit(25, isTelegraphedBossHit: false));
            Assert.IsTrue(service.IsDead);
            Assert.AreEqual(0, service.CurrentHp);

            int hpChangedCalls = 0;
            GameEventBus.OnHpChanged += _ => hpChangedCalls++;

            // Act: Reject heals while Dead
            int sameFrameHeal = service.ApplyHeal(20);
            int subsequentHeal = service.ApplyHeal(100);

            // Assert
            Assert.AreEqual(0, sameFrameHeal);
            Assert.AreEqual(0, subsequentHeal);
            Assert.AreEqual(0, service.CurrentHp);
            Assert.IsTrue(service.IsDead);
            Assert.AreEqual(0, hpChangedCalls);

            // Act: ResetRun clears Dead state and restores healing
            ((IRunLifecycleResettable)service).OnRunReset();
            Assert.IsFalse(service.IsDead);
            Assert.AreEqual(100, service.CurrentHp);

            Assert.IsTrue(service.ApplyPlayerHit(25));
            Assert.AreEqual(75, service.CurrentHp);
            int postResetHeal = service.ApplyHeal(20);
            Assert.AreEqual(20, postResetHeal);
            Assert.AreEqual(95, service.CurrentHp);
        }

        /// <summary>
        /// AC-3: Verifies damaging a live <see cref="PooledEnemy"/> swaps <see cref="SpriteRenderer.sharedMaterial"/>
        /// to <c>M_SpriteHitFlash</c> for <c>0.08s</c>, restores <c>DefaultMaterial</c> via
        /// <see cref="HealthDamageService.TickCombat"/>, and spawns/expires a <c>0.40s</c> <see cref="PooledVfx"/> damage popup.
        /// </summary>
        [Test]
        public void ApplyEnemyDamage_LiveEnemy_SwapsSharedMaterialFor008sAndSpawns040sPooledVfx()
        {
            // Arrange
            ObjectPoolService poolService = CreateDefaultPoolService();
            Material defaultMat = CreateTestMaterial("M_DefaultEnemy");
            Material hitFlashMat = LoadProjectHitFlashMaterialOrFallback();
            EnemyConfigSO skeletonConfig = CreateEnemyConfig(EnemyType.Skeleton, maxHp: 60f);

            PooledEnemy enemy = poolService.AcquireEnemy(skeletonConfig, new Vector2(2f, 1f), Vector2.zero, defaultMat);
            Assert.IsNotNull(enemy);
            Assert.AreSame(defaultMat, enemy.SpriteRenderer.sharedMaterial);

            var serviceHost = new GameObject("HealthService_HitFlashHost");
            createdObjects.Add(serviceHost);
            var service = serviceHost.AddComponent<HealthDamageService>();
            service.Configure(targetMaxHp: 100, initialHp: 100);
            service.ConfigureCombat(serviceHost.transform, targetPoolService: poolService, targetHitFlashMaterial: hitFlashMat);

            // Act 1: Damage enemy (non-lethal 20 of 60 HP)
            DamageResult result = service.ApplyEnemyDamage(enemy, weaponBaseDamage: 20f);

            // Assert 1: Flash active with sharedMaterial == hitFlashMat and 1 VFX acquired
            Assert.AreEqual(new DamageResult(20, false), result);
            Assert.IsFalse(enemy.IsDead);
            Assert.IsTrue(enemy.IsHitFlashActive);
            Assert.AreEqual(PooledEnemy.DefaultHitFlashDuration, enemy.HitFlashTimer, 0.0001f);
            Assert.AreSame(hitFlashMat, enemy.SpriteRenderer.sharedMaterial);
            Assert.AreEqual(1, service.ActiveFlashingEnemyCount);
            Assert.AreEqual(1, poolService.ActiveVfxCount);

            GameObject vfxGo = FindFirstActiveVfx(poolService);
            Assert.IsNotNull(vfxGo);
            PooledVfx vfx = vfxGo.GetComponent<PooledVfx>();
            Assert.IsNotNull(vfx);
            Assert.IsTrue(vfx.IsDamagePopup);
            Assert.AreEqual(20, vfx.DamageAmount);
            Assert.AreEqual(PooledVfx.DefaultDamageTextDuration, vfx.RemainingLifetime, 0.0001f);

            // Act 2: Step 0.04s -> still flashing
            service.TickCombat(0.04f);
            Assert.IsTrue(enemy.IsHitFlashActive);
            Assert.AreEqual(0.04f, enemy.HitFlashTimer, 0.0001f);
            Assert.AreSame(hitFlashMat, enemy.SpriteRenderer.sharedMaterial);

            // Act 3: Step another 0.04s (total 0.08s) -> hit-flash expires & restores defaultMaterial
            service.TickCombat(0.04f);
            Assert.IsFalse(enemy.IsHitFlashActive);
            Assert.AreEqual(0f, enemy.HitFlashTimer, 0.0001f);
            Assert.AreSame(defaultMat, enemy.SpriteRenderer.sharedMaterial);
            Assert.AreEqual(0, service.ActiveFlashingEnemyCount);
            Assert.AreEqual(1, poolService.ActiveVfxCount, "Damage text VFX must still be active at 0.08s (< 0.40s).");

            // Act 4: Step remaining 0.32s (8 x 0.04s) -> VFX expires and releases back to pool
            for (int i = 0; i < 8; i++)
            {
                service.TickCombat(0.04f);
            }

            Assert.AreEqual(0, poolService.ActiveVfxCount);
            Assert.AreEqual(0, service.ActiveTrackedVfxCount);
            Assert.IsTrue(vfx.IsPooled);
            Assert.AreEqual(0, vfx.DamageAmount);
        }

        /// <summary>
        /// AC-3: Verifies that releasing a <see cref="PooledEnemy"/> mid-flash (either via <see cref="ObjectPoolService.Release"/>
        /// or lethal <see cref="HealthDamageService.ApplyEnemyDamage"/>) immediately restores <see cref="PooledEnemy.DefaultMaterial"/>
        /// and zeroes <see cref="PooledEnemy.HitFlashTimer"/>.
        /// </summary>
        [Test]
        public void PooledEnemy_ReleasedOrKilledMidFlash_ImmediatelyRestoresDefaultMaterialAndResetsTimer()
        {
            // Arrange
            ObjectPoolService poolService = CreateDefaultPoolService();
            Material defaultMat = CreateTestMaterial("M_DefaultEnemyRelease");
            Material hitFlashMat = LoadProjectHitFlashMaterialOrFallback();
            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, maxHp: 50f);

            // Case 1: Manual Release mid-flash
            Assert.IsTrue(poolService.TryAcquireEnemy(batConfig, Vector2.zero, Vector2.zero, out PoolHandle handle, out PooledEnemy enemy, defaultMat));
            enemy.TriggerHitFlash(hitFlashMat, PooledEnemy.DefaultHitFlashDuration);
            Assert.IsTrue(enemy.IsHitFlashActive);
            Assert.AreSame(hitFlashMat, enemy.SpriteRenderer.sharedMaterial);

            Assert.IsTrue(poolService.Release(handle));
            Assert.IsFalse(enemy.IsHitFlashActive);
            Assert.AreEqual(0f, enemy.HitFlashTimer, 0.0001f);
            Assert.AreSame(defaultMat, enemy.SpriteRenderer.sharedMaterial);

            // Case 2: Lethal ApplyEnemyDamage immediately releases and restores defaultMaterial
            var serviceHost = new GameObject("HealthService_LethalFlashHost");
            createdObjects.Add(serviceHost);
            var service = serviceHost.AddComponent<HealthDamageService>();
            service.Configure(targetMaxHp: 100, initialHp: 100);
            service.ConfigureCombat(serviceHost.transform, targetPoolService: poolService, targetHitFlashMaterial: hitFlashMat);

            PooledEnemy victim = poolService.AcquireEnemy(batConfig, new Vector2(3f, 0f), Vector2.zero, defaultMat);
            DamageResult lethalResult = service.ApplyEnemyDamage(victim, weaponBaseDamage: 60f);

            Assert.AreEqual(new DamageResult(60, true), lethalResult);
            Assert.IsTrue(victim.IsPooled);
            Assert.IsFalse(victim.IsHitFlashActive);
            Assert.AreEqual(0f, victim.HitFlashTimer, 0.0001f);
            Assert.AreSame(defaultMat, victim.SpriteRenderer.sharedMaterial);
            Assert.AreEqual(0, service.ActiveFlashingEnemyCount);
            Assert.AreEqual(1, poolService.ActiveVfxCount);
        }

        /// <summary>
        /// AC-3: Verifies that hitting enemies more than 40 times wraps the <c>40</c>-slot FIFO VFX pool cleanly,
        /// invalidates recycled oldest handles without exceptions, and executes hit-flash/VFX ticks with 0 B GC.
        /// </summary>
        [Test]
        public void ApplyEnemyDamage_Exceeding40VfxSlots_WrapsFifoAt40AndTicksWithZeroGc()
        {
            // Arrange
            ObjectPoolService poolService = CreateDefaultPoolService();
            Material defaultMat = CreateTestMaterial("M_DefaultFifo");
            Material hitFlashMat = LoadProjectHitFlashMaterialOrFallback();
            EnemyConfigSO tankConfig = CreateEnemyConfig(EnemyType.PumpkinGhoul, maxHp: 5000f);

            PooledEnemy target = poolService.AcquireEnemy(tankConfig, new Vector2(4f, 0f), Vector2.zero, defaultMat);
            Assert.IsNotNull(target);

            var serviceHost = new GameObject("HealthService_FifoVfxHost");
            createdObjects.Add(serviceHost);
            var service = serviceHost.AddComponent<HealthDamageService>();
            service.Configure(targetMaxHp: 100, initialHp: 100);
            service.ConfigureCombat(serviceHost.transform, targetPoolService: poolService, targetHitFlashMaterial: hitFlashMat);

            // Act: Inflict 45 hits (exceeds 40-slot VFX pool by 5)
            for (int i = 0; i < 45; i++)
            {
                DamageResult hit = service.ApplyEnemyDamage(target, weaponBaseDamage: 10f + i);
                Assert.AreEqual(10 + i, hit.ActualDamage);
                Assert.IsFalse(hit.Killed);
            }

            // Assert: VFX pool capped strictly at 40 active slots with FIFO wrap
            Assert.AreEqual(40, poolService.ActiveVfxCount);
            Assert.AreEqual(0, poolService.AvailableVfxCount);
            Assert.AreEqual(40, service.ActiveTrackedVfxCount);
            Assert.AreEqual(1, service.ActiveFlashingEnemyCount, "Repeated hits on same enemy must deduplicate tracking.");

            // Verify zero-GC allocations on TickCombat + ApplyHeal + RecalculateMaxHp + HitFlashPreviewShowcase
            var showcaseGo = new GameObject("ShowcaseProbe");
            createdObjects.Add(showcaseGo);
            var normalSr = new GameObject("NormalBat").AddComponent<SpriteRenderer>();
            var flashSr = new GameObject("FlashBat").AddComponent<SpriteRenderer>();
            createdObjects.Add(normalSr.gameObject);
            createdObjects.Add(flashSr.gameObject);
            var showcase = showcaseGo.AddComponent<HitFlashPreviewShowcase>();
            showcase.Configure(normalSr, flashSr, defaultMat, hitFlashMat, steadyFlash: false);
            showcase.TriggerPulse(PooledEnemy.DefaultHitFlashDuration);

            // Warm up once
            service.TickCombat(0.05f);
            service.ApplyHeal(5);
            service.RecalculateMaxHp(100, 0.1f, 0);
            showcase.StepShowcase(0.05f);

            Assert.That(() =>
            {
                service.TickCombat(0.05f);
                service.ApplyHeal(5);
                service.RecalculateMaxHp(100, 0.1f, 0);
                showcase.StepShowcase(0.05f);
            }, Is.Not.AllocatingGCMemory());

            // Drain remaining VFX lifetime (total >= 0.40s)
            for (int i = 0; i < 8; i++)
            {
                service.TickCombat(0.05f);
            }

            Assert.AreEqual(0, poolService.ActiveVfxCount);
            Assert.AreEqual(0, service.ActiveTrackedVfxCount);
            Assert.IsFalse(target.IsHitFlashActive);
            Assert.AreSame(defaultMat, target.SpriteRenderer.sharedMaterial);
        }

        /// <summary>
        /// AC-3 (ADR-0004 Static Guard): Verifies all C# scripts under <c>Assets/Scripts</c> contain zero
        /// <c>MaterialPropertyBlock</c> or per-instance <c>.material</c> usages.
        /// </summary>
        [Test]
        public void Codebase_AllRuntimeScripts_ContainZeroMaterialPropertyBlockOrMaterialClone()
        {
            string scriptsRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "Scripts"));
            Assert.IsTrue(Directory.Exists(scriptsRoot), $"Expected Scripts directory at '{scriptsRoot}'.");

            string[] csFiles = Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories);
            Assert.IsNotEmpty(csFiles);

            Regex blockCommentRegex = new Regex(@"/\*.*?\*/", RegexOptions.Singleline);
            Regex lineCommentRegex = new Regex(@"//.*?$", RegexOptions.Multiline);
            Regex forbiddenRegex = new Regex(@"\bMaterialPropertyBlock\b|\.\s*material\b", RegexOptions.Compiled);

            var violations = new List<string>();
            for (int i = 0; i < csFiles.Length; i++)
            {
                string source = File.ReadAllText(csFiles[i]);
                string withoutComments = blockCommentRegex.Replace(source, string.Empty);
                withoutComments = lineCommentRegex.Replace(withoutComments, string.Empty);

                if (forbiddenRegex.IsMatch(withoutComments))
                {
                    violations.Add(csFiles[i]);
                }
            }

            Assert.IsEmpty(
                violations,
                "MaterialPropertyBlock and .material are forbidden per ADR-0004: " + string.Join(", ", violations));
        }

#if UNITY_EDITOR
        /// <summary>
        /// AC-3 (URP 2D SRP-Batcher Asset Check): Verifies <c>Assets/Shaders/SpriteHitFlash2D.shader</c>
        /// declares <c>Universal2D</c> and <c>CBUFFER_START(UnityPerMaterial)</c>, and
        /// <c>Assets/Materials/M_SpriteHitFlash.mat</c> references a valid supported shader.
        /// </summary>
        [Test]
        public void HitFlashAssets_ShaderAndMaterial_ComplyWithUrp2DSrpBatcher()
        {
            const string shaderAssetPath = "Assets/Shaders/SpriteHitFlash2D.shader";
            const string materialAssetPath = "Assets/Materials/M_SpriteHitFlash.mat";

            string shaderFullPath = Path.GetFullPath(shaderAssetPath);
            Assert.IsTrue(File.Exists(shaderFullPath), $"Expected SRP-Batcher shader at '{shaderAssetPath}'.");

            string shaderSource = File.ReadAllText(shaderFullPath);
            StringAssert.Contains("Universal2D", shaderSource, "Shader must declare URP 2D Universal2D LightMode pass.");
            StringAssert.Contains("CBUFFER_START(UnityPerMaterial)", shaderSource, "Shader must declare SRP Batcher UnityPerMaterial CBUFFER.");
            StringAssert.Contains("CBUFFER_END", shaderSource);

            Material hitFlashMat = AssetDatabase.LoadAssetAtPath<Material>(materialAssetPath);
            Assert.IsNotNull(hitFlashMat, $"Expected shared hit-flash material at '{materialAssetPath}'.");
            Assert.IsNotNull(hitFlashMat.shader, "M_SpriteHitFlash.mat must reference SpriteHitFlash2D shader.");
            Assert.IsTrue(hitFlashMat.shader.isSupported, "SpriteHitFlash2D shader must compile cleanly on the active graphics API.");
        }
#endif

        private HealthDamageService CreateHealthService(int maxHp = 100, int initialHp = -1)
        {
            var host = new GameObject("HealthDamageService_ClampTestHost");
            createdObjects.Add(host);
            var service = host.AddComponent<HealthDamageService>();
            service.Configure(targetMaxHp: maxHp, initialHp: initialHp);
            return service;
        }

        private ObjectPoolService CreateDefaultPoolService()
        {
            PoolConfigSO config = PoolConfigSO.CreateDefaultRuntimeInstance();
            createdObjects.Add(config);

            var host = new GameObject("ObjectPoolService_HealthVfxTestHost");
            host.SetActive(false);
            createdObjects.Add(host);

            var service = host.AddComponent<ObjectPoolService>();
            service.Configure(config);
            service.InitializePools();
            return service;
        }

        private EnemyConfigSO CreateEnemyConfig(EnemyType type, float maxHp)
        {
            EnemyConfigSO cfg = EnemyConfigSO.CreateRuntimeInstance(type, hp: maxHp);
            createdObjects.Add(cfg);
            return cfg;
        }

        private Material CreateTestMaterial(string matName)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Lit-Default")
                ?? Shader.Find("Sprites/Default");
            var material = new Material(shader) { name = matName };
            createdObjects.Add(material);
            return material;
        }

        private Material LoadProjectHitFlashMaterialOrFallback()
        {
#if UNITY_EDITOR
            Material projectMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_SpriteHitFlash.mat");
            if (projectMaterial != null)
            {
                return projectMaterial;
            }
#endif
            return CreateTestMaterial("M_SpriteHitFlash_Fallback");
        }

        private static GameObject FindFirstActiveVfx(ObjectPoolService poolService)
        {
            for (int i = 0; i < poolService.PrewarmedVfxCount; i++)
            {
                GameObject candidate = poolService.GetPooledInstanceAt(PoolCategory.Vfx, i);
                if (candidate != null && candidate.activeSelf)
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}
