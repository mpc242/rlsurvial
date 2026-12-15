using System.Collections;
using System.Collections.Generic;
using LastSpark.Feature.Combat;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Game.Tests.PlayMode.Combat
{
    /// <summary>
    /// PlayMode verification suite for Story 6-3 (<c>TR-combat-002</c>, <c>ADR-0004</c>):
    /// <c>TC-6-3-01..02</c> verifying crisp <c>16 PPU</c> <c>Point</c>-filtered <c>8x8–16x16</c>
    /// weapon sprites, <c>0</c> <see cref="Light2D"/> components across projectiles and
    /// <see cref="PumpkinOrbitRig"/> children (<c>&lt;= 2</c> scene-wide), Ember (<c>#FFB347</c>/<c>#FFF3B0</c>)
    /// to <c>synergy_empowered</c> Inferno (<c>#E63946</c>) visual shift via
    /// <see cref="Renderer.sharedMaterial"/> without per-instance <c>.material</c> clones, and
    /// <c>0 B</c> main-thread GC during presentation switches.
    /// </summary>
    public sealed class AutoWeaponVisualPresentationTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private Scene? loadedAdditiveScene;

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;

            if (loadedAdditiveScene.HasValue && loadedAdditiveScene.Value.IsValid() && loadedAdditiveScene.Value.isLoaded)
            {
                AsyncOperation unloadOp = SceneManager.UnloadSceneAsync(loadedAdditiveScene.Value);
                if (unloadOp != null)
                {
                    while (!unloadOp.isDone)
                    {
                        yield return null;
                    }
                }

                loadedAdditiveScene = null;
            }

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
        /// TC-6-3-01 (AC-1): Generated weapon sprites exist as <c>8x8–16x16</c> <c>16 PPU</c>
        /// <c>Point</c>-filtered sprites, and pooled projectiles + <c>PumpkinOrbitRig</c> carry <c>0 Light2D</c>.
        /// </summary>
        [Test]
        public void WeaponSpritesAndPoolHierarchy_MeetPixelSpecsAndZeroLight2DBudget()
        {
#if UNITY_EDITOR
            string[] assetPaths =
            {
                "Assets/Art/Weapons/LanternBoltNormal.png",
                "Assets/Art/Weapons/LanternBoltInferno.png",
                "Assets/Art/Weapons/PumpkinOrbitNormal.png",
                "Assets/Art/Weapons/PumpkinOrbitInferno.png",
                "Assets/Art/Weapons/ReaperScytheNormal.png",
                "Assets/Art/Weapons/ReaperScytheInferno.png",
                "Assets/Art/Weapons/EmberNovaNormal.png",
                "Assets/Art/Weapons/EmberNovaInferno.png"
            };

            for (int i = 0; i < assetPaths.Length; i++)
            {
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPaths[i]);
                Assert.IsNotNull(sprite, $"Expected weapon sprite asset at '{assetPaths[i]}'.");
                Assert.AreEqual(16f, sprite.pixelsPerUnit, 0.01f, $"{assetPaths[i]} must use 16 PPU.");
                Assert.AreEqual(FilterMode.Point, sprite.texture.filterMode, $"{assetPaths[i]} must use Point filter.");
                Assert.GreaterOrEqual(sprite.texture.width, 8);
                Assert.LessOrEqual(sprite.texture.width, 16);
                Assert.GreaterOrEqual(sprite.texture.height, 8);
                Assert.LessOrEqual(sprite.texture.height, 16);

                if (AssetImporter.GetAtPath(assetPaths[i]) is TextureImporter importer)
                {
                    Assert.AreEqual(TextureImporterCompression.Uncompressed, importer.textureCompression, $"{assetPaths[i]} must be Uncompressed.");
                    Assert.IsFalse(importer.mipmapEnabled, $"{assetPaths[i]} must disable mipmaps.");
                }
            }
#endif

            var poolGo = new GameObject("PoolService_WeaponVisualTest");
            spawnedObjects.Add(poolGo);
            poolGo.SetActive(false);
            var poolService = poolGo.AddComponent<ObjectPoolService>();
            PoolConfigSO poolConfig = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(poolConfig);
            poolService.Configure(poolConfig);
            poolGo.SetActive(true);

            for (int i = 0; i < poolService.PrewarmedProjectileCount; i++)
            {
                GameObject projGo = poolService.GetPooledInstanceAt(PoolCategory.Projectile, i);
                Assert.IsNotNull(projGo);
                Assert.AreEqual(0, projGo.GetComponentsInChildren<Light2D>(true).Length, "Projectiles must carry 0 Light2D.");
            }

            var orbitGo = new GameObject("PumpkinOrbitRig_VisualTest");
            spawnedObjects.Add(orbitGo);
            var orbitRig = orbitGo.AddComponent<PumpkinOrbitRig>();
            orbitRig.EnsureOrbsCreated();
            Assert.AreEqual(0, orbitGo.GetComponentsInChildren<Light2D>(true).Length, "PumpkinOrbitRig must carry 0 Light2D.");
        }

        /// <summary>
        /// TC-6-3-02 (AC-2): Base Ember (<c>#FFB347</c>/<c>#FFF3B0</c>) vs <c>synergy_empowered</c>
        /// Inferno (<c>#E63946</c>) swaps sprite &amp; thicker crimson trail using <see cref="Renderer.sharedMaterial"/>
        /// with zero <c>.material</c> clones and <c>0 B</c> steady-state GC.
        /// </summary>
        [Test]
        public void ApplyWeaponPresentation_EmberToInfernoUsesSharedMaterialAndZeroGc()
        {
            Shader unlitShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default")
                ?? Shader.Find("Sprites/Default");
            Assert.IsNotNull(unlitShader);
            var sharedMat = new Material(unlitShader);
            spawnedObjects.Add(sharedMat);

            Texture2D texNormal = CreateSolidTexture(Color.white);
            Texture2D texInferno = CreateSolidTexture(Color.white);
            spawnedObjects.Add(texNormal);
            spawnedObjects.Add(texInferno);

            Sprite spriteNormal = Sprite.Create(texNormal, new Rect(0, 0, 8, 8), new Vector2(0.5f, 0.5f), 16f);
            Sprite spriteInferno = Sprite.Create(texInferno, new Rect(0, 0, 8, 8), new Vector2(0.5f, 0.5f), 16f);
            spawnedObjects.Add(spriteNormal);
            spawnedObjects.Add(spriteInferno);

            WeaponConfigSO config = WeaponConfigSO.CreateLanternBoltFallback();
            spawnedObjects.Add(config);

#if UNITY_EDITOR
            var cfgSerialized = new SerializedObject(config);
            cfgSerialized.FindProperty("normalProjectileSprite").objectReferenceValue = spriteNormal;
            cfgSerialized.FindProperty("empoweredProjectileSprite").objectReferenceValue = spriteInferno;
            cfgSerialized.FindProperty("sharedUnlitMaterial").objectReferenceValue = sharedMat;
            cfgSerialized.ApplyModifiedPropertiesWithoutUndo();
#endif

            var projGo = new GameObject("Proj_VisualTest");
            spawnedObjects.Add(projGo);
            projGo.AddComponent<SpriteRenderer>();
            var proj = projGo.AddComponent<PooledProjectile>();
            proj.OnAcquire();
            proj.ConfigureLinear(WeaponConfigSO.LanternBoltId, Vector2.right, 10f, 10f, 0.35f, 1, 0f, false, false, false);

            proj.ApplyPresentation(WeaponConfigSO.CreatePresentation(config, synergyEmpowered: false), synergyEmpowered: false);
            TrailRenderer trail = proj.GetComponent<TrailRenderer>();
            Assert.IsNotNull(trail);
            Assert.IsTrue(trail.enabled);
            float normalWidth = trail.widthMultiplier;
            Color normalStart = trail.startColor;
            Assert.AreEqual((Color32)WeaponConfigSO.EmberCoreColor, (Color32)normalStart);

            proj.ApplyPresentation(WeaponConfigSO.CreatePresentation(config, synergyEmpowered: true), synergyEmpowered: true);
            float infernoWidth = trail.widthMultiplier;
            Color infernoStart = trail.startColor;
            Assert.Greater(infernoWidth, normalWidth);
            Assert.AreEqual((Color32)WeaponConfigSO.InfernoEmpoweredColor, (Color32)infernoStart);

#if UNITY_EDITOR
            Assert.IsTrue(ReferenceEquals(proj.SpriteRenderer.sharedMaterial, sharedMat), "Must preserve sharedMaterial without .material cloning.");
            Assert.IsTrue(ReferenceEquals(trail.sharedMaterial, sharedMat), "TrailRenderer must preserve sharedMaterial without cloning.");
            Assert.IsTrue(ReferenceEquals(proj.SpriteRenderer.sprite, spriteInferno));
#endif

            var orbitGo = new GameObject("Orbit_VisualTest");
            spawnedObjects.Add(orbitGo);
            var orbitRig = orbitGo.AddComponent<PumpkinOrbitRig>();
            orbitRig.SyncConfiguration(2, false, 2.2f, 2.7f, 0.5f, 0f, 0f);
            orbitRig.SyncWeaponPresentation(config, isSynergyEmpowered: false);
            TrailRenderer orb0Trail = orbitRig.GetOrbTrailRenderer(0);
            Assert.IsNotNull(orb0Trail);
            Assert.AreEqual((Color32)WeaponConfigSO.EmberCoreColor, (Color32)orb0Trail.startColor);

            orbitRig.SyncConfiguration(2, true, 2.2f, 2.7f, 0.5f, 0f, 0.5f);
            orbitRig.SyncWeaponPresentation(config, isSynergyEmpowered: true);
            Assert.AreEqual((Color32)WeaponConfigSO.InfernoEmpoweredColor, (Color32)orb0Trail.startColor);

            Assert.That(() =>
            {
                proj.ApplyPresentation(WeaponConfigSO.CreatePresentation(config, synergyEmpowered: true), synergyEmpowered: true);
                orbitRig.SyncWeaponPresentation(config, isSynergyEmpowered: true);
            }, Is.Not.AllocatingGCMemory());

            // Verify OnRelease() and ResetRig() clean up trails and restore baseline sprites/materials
            proj.OnRelease();
            Assert.IsFalse(trail.enabled, "PooledProjectile.OnRelease() must disable TrailRenderer.");
            Assert.IsNull(proj.SpriteRenderer.sprite, "PooledProjectile.OnRelease() must restore baseline sprite.");

            orbitRig.ResetRig();
            Assert.IsFalse(orb0Trail.enabled, "PumpkinOrbitRig.ResetRig() must disable orb TrailRenderer.");
            Assert.IsFalse(orbitRig.GetOrbSpriteRenderer(0).gameObject.activeSelf, "PumpkinOrbitRig.ResetRig() must deactivate child orbs.");
            Assert.IsNull(orbitRig.GetOrbSpriteRenderer(0).sprite, "PumpkinOrbitRig.ResetRig() must clear prior config sprite when no default normalOrbSprite is wired.");
        }

        /// <summary>
        /// TC-6-3-03 (ADR-0004 Scene Check): <c>SampleScene.unity</c> contains the wired
        /// <see cref="AutoWeaponManager"/>, <see cref="PumpkinOrbitRig"/>, and
        /// <see cref="AutoWeaponPreviewShowcase"/> while staying at <c>&lt;= 2</c> <see cref="Light2D"/> scene-wide.
        /// </summary>
        [UnityTest]
        public IEnumerator SampleScene_HasWeaponShowcaseAndPreservesTwoLightBudget()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/SampleScene.unity", LoadSceneMode.Additive);
            Assert.IsNotNull(loadOp);
            while (!loadOp.isDone)
            {
                yield return null;
            }

            Scene sampleScene = SceneManager.GetSceneByPath("Assets/Scenes/SampleScene.unity");
            loadedAdditiveScene = sampleScene;
            Assert.IsTrue(sampleScene.IsValid() && sampleScene.isLoaded);

            yield return null;

            AutoWeaponPreviewShowcase showcase = Object.FindAnyObjectByType<AutoWeaponPreviewShowcase>();
            Assert.IsNotNull(showcase, "SampleScene.unity must contain wired AutoWeaponPreviewShowcase.");

            PumpkinOrbitRig orbitRig = Object.FindAnyObjectByType<PumpkinOrbitRig>();
            Assert.IsNotNull(orbitRig, "SampleScene.unity must contain wired PumpkinOrbitRig.");

            Light2D[] sceneLights = Object.FindObjectsByType<Light2D>(FindObjectsInactive.Include);
            int sampleSceneLights = 0;
            for (int i = 0; i < sceneLights.Length; i++)
            {
                if (sceneLights[i].gameObject.scene == sampleScene)
                {
                    sampleSceneLights++;
                }
            }

            Assert.LessOrEqual(sampleSceneLights, 2, $"SampleScene.unity must preserve <= 2 Light2D budget (found {sampleSceneLights}).");
        }

        private static Texture2D CreateSolidTexture(Color color)
        {
            var tex = new Texture2D(8, 8, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Point
            };
            var colors = new Color[64];
            for (int i = 0; i < colors.Length; i++)
            {
                colors[i] = color;
            }

            tex.SetPixels(colors);
            tex.Apply(false, false);
            return tex;
        }
    }
}
