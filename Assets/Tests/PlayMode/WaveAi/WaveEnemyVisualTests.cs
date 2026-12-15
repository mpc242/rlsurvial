using System.Collections;
using System.Collections.Generic;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

namespace LastSpark.Tests.PlayMode.WaveAi
{
    /// <summary>
    /// PlayMode verification for Story 7-3 (<c>TR-wave-ai-002</c>, <c>ADR-0004</c>):
    /// validates crisp <c>16 PPU / Point / Uncompressed</c> sprites for all 5 enemy silhouettes
    /// (<c>16x16..48x48</c>), Elite <c>#9D4EDD</c> aura isolation, shrinking dashed <c>[!]</c> Boss telegraph,
    /// zero extra <c>Light2D</c> components, and zero <c>.material</c> cloning.
    /// </summary>
    public sealed class WaveEnemyVisualTests
    {
        private const string BatSpritePath = "Assets/Art/Enemies/BatEnemy.png";
        private const string SkeletonSpritePath = "Assets/Art/Enemies/SkeletonEnemy.png";
        private const string PumpkinSpritePath = "Assets/Art/Enemies/PumpkinGhoulEnemy.png";
        private const string EliteSpritePath = "Assets/Art/Enemies/ElitePumpkinLordEnemy.png";
        private const string EliteAuraPath = "Assets/Art/Enemies/ElitePurpleAura.png";
        private const string BossSpritePath = "Assets/Art/Enemies/BossLordOfShadowsEnemy.png";
        private const string RingSpritePath = "Assets/Art/Vfx/BossTelegraphRing.png";
        private const string AlertSpritePath = "Assets/Art/Vfx/BossTelegraphAlert.png";

        private const string EliteConfigPath = "Assets/Data/Enemies/ElitePumpkinLordConfig.asset";
        private const string BatConfigPath = "Assets/Data/Enemies/BatConfig.asset";
        private const string SurgeRingPath = "Assets/Art/Vfx/SurgeSawtoothRing.png";

        private readonly List<Object> spawnedObjects = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameEventBus.ResetStaticState();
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

        [UnityTest]
        public IEnumerator EnemyAndBossTelegraphSprites_Meet16PpuPointUncompressedSpecsAndDistinctFromSurge()
        {
            yield return null;

            AssertSpriteSpec(BatSpritePath, 16, 16);
            AssertSpriteSpec(SkeletonSpritePath, 24, 24);
            AssertSpriteSpec(PumpkinSpritePath, 24, 24);
            AssertSpriteSpec(EliteSpritePath, 32, 32);
            AssertSpriteSpec(EliteAuraPath, 32, 32);
            AssertSpriteSpec(BossSpritePath, 48, 48);
            Sprite bossRing = AssertSpriteSpec(RingSpritePath, 64, 64);
            AssertSpriteSpec(AlertSpritePath, 24, 24);

            // Verify Boss dashed ring pixel silhouette is distinct from Surge sawtooth ring
            Sprite surgeRing = AssetDatabase.LoadAssetAtPath<Sprite>(SurgeRingPath);
            if (surgeRing != null && surgeRing.texture != null && bossRing.texture != null)
            {
                Assert.AreNotEqual(surgeRing.texture.width, bossRing.texture.width,
                    "Boss dashed telegraph ring must remain distinct in size and silhouette from Surge sawtooth ring.");
            }
        }

        [UnityTest]
        public IEnumerator PooledEnemy_EliteDisplaysPurpleAuraWithZeroLight2DAndZeroMaterialClones()
        {
            yield return null;

            EnemyConfigSO batCfg = AssetDatabase.LoadAssetAtPath<EnemyConfigSO>(BatConfigPath);
            EnemyConfigSO eliteCfg = AssetDatabase.LoadAssetAtPath<EnemyConfigSO>(EliteConfigPath);
            Assert.IsNotNull(batCfg, $"Missing '{BatConfigPath}'.");
            Assert.IsNotNull(eliteCfg, $"Missing '{EliteConfigPath}'.");
            Assert.IsNotNull(eliteCfg.AuraSprite, "Elite config must hold ElitePurpleAura sprite.");

            var poolGo = new GameObject("Pool_VisualTest");
            spawnedObjects.Add(poolGo);
            poolGo.SetActive(false);
            var pool = poolGo.AddComponent<ObjectPoolService>();
            PoolConfigSO poolCfg = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(poolCfg);
            pool.Configure(poolCfg);
            poolGo.SetActive(true);

            PooledEnemy elite = pool.AcquireEnemy(eliteCfg, new Vector2(2f, 2f));
            Assert.IsNotNull(elite);
            Assert.IsNotNull(elite.EliteAuraRenderer, "Elite acquire must enable child EliteAura SpriteRenderer.");
            Assert.IsTrue(elite.EliteAuraRenderer.enabled);
            Assert.AreSame(eliteCfg.AuraSprite, elite.EliteAuraRenderer.sprite);
            Assert.AreSame(eliteCfg.DefaultMaterial, elite.SpriteRenderer.sharedMaterial);
            Assert.AreEqual(0, elite.GetComponentsInChildren<Light2D>(includeInactive: true).Length,
                "Enemies must spawn 0 Light2D components (ADR-0004).");

            // Release Elite -> reuse same slot as Bat -> aura must turn cleanly off (no stale sprite)
            Assert.IsTrue(pool.TryGetHandle(elite.gameObject, out PoolHandle handle));
            pool.Release(handle);
            PooledEnemy regularBat = pool.AcquireEnemy(batCfg, new Vector2(-2f, -2f));
            Assert.IsNotNull(regularBat);
            Assert.IsNotNull(regularBat.EliteAuraRenderer, "EliteAura renderer should be pre-warmed.");
            Assert.IsFalse(regularBat.EliteAuraRenderer.enabled,
                "Pooled slot reused as Bat must keep Elite aura disabled.");
            Assert.IsNull(regularBat.EliteAuraRenderer.sprite,
                "Pooled slot reused as Bat must clear previous Elite aura sprite.");
        }

        [UnityTest]
        public IEnumerator BossTelegraphVisual_RespondsToEventsShrinkingWithZeroLight2D()
        {
            yield return null;

            Sprite ringSprite = AssetDatabase.LoadAssetAtPath<Sprite>(RingSpritePath);
            Sprite alertSprite = AssetDatabase.LoadAssetAtPath<Sprite>(AlertSpritePath);
            Material unlitMat = AssetDatabase.LoadAssetAtPath<Material>(
                "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Unlit-Default.mat");
            Assert.IsNotNull(ringSprite);
            Assert.IsNotNull(alertSprite);
            Assert.IsNotNull(unlitMat);

            var teleGo = new GameObject("BossTelegraphVisual_Test");
            spawnedObjects.Add(teleGo);
            var visual = teleGo.AddComponent<BossTelegraphVisual>();
            visual.Configure(ringSprite, alertSprite, unlitMat);

            Assert.IsFalse(visual.IsShowing);
            Assert.AreEqual(0, teleGo.GetComponentsInChildren<Light2D>(includeInactive: true).Length,
                "Boss telegraph visual must add 0 Light2D components.");

            GameEventBus.RaiseBossTelegraphChanged(new BossTelegraphStateEvent(true, 0.0f, new Vector2(1f, 2f), 3.2f));
            Assert.IsTrue(visual.IsShowing);
            float scaleStart = visual.ShrinkingRingRenderer.transform.localScale.x;
            Assert.AreSame(unlitMat, visual.ShrinkingRingRenderer.sharedMaterial);
            Assert.AreSame(unlitMat, visual.AlertMarkerRenderer.sharedMaterial);

            GameEventBus.RaiseBossTelegraphChanged(new BossTelegraphStateEvent(true, 0.8f, new Vector2(1f, 2f), 3.2f));
            float scaleNearEnd = visual.ShrinkingRingRenderer.transform.localScale.x;
            Assert.Less(scaleNearEnd, scaleStart, "Dashed telegraph ring must shrink across the 1.0s countdown.");

            GameEventBus.RaiseBossTelegraphChanged(new BossTelegraphStateEvent(false, 1.0f, new Vector2(1f, 2f), 3.2f));
            Assert.IsFalse(visual.IsShowing);
        }

        private static Sprite AssertSpriteSpec(string path, int expectedWidth, int expectedHeight)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Assert.IsNotNull(sprite, $"Sprite missing at '{path}'.");
            Assert.IsNotNull(sprite.texture);
            Assert.AreEqual(expectedWidth, sprite.texture.width, $"Width mismatch for '{path}'.");
            Assert.AreEqual(expectedHeight, sprite.texture.height, $"Height mismatch for '{path}'.");
            Assert.AreEqual(16f, sprite.pixelsPerUnit, 0.01f, $"PPU mismatch for '{path}'.");
            Assert.AreEqual(FilterMode.Point, sprite.texture.filterMode, $"FilterMode must be Point for '{path}'.");
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsNotNull(importer, $"TextureImporter missing at '{path}'.");
            Assert.AreEqual(TextureImporterCompression.Uncompressed,
                importer.textureCompression,
                $"Compression must be Uncompressed for '{path}'.");
            Assert.IsFalse(importer.mipmapEnabled, $"Mipmaps must be disabled for '{path}'.");
            return sprite;
        }
    }
}
