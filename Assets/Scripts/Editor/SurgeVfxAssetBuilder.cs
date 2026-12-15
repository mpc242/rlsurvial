using System.IO;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.State;
using LastSpark.Feature.Surge;
using LastSpark.Foundation.Movement;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace LastSpark.Editor
{
    /// <summary>
    /// Generates the crisp <c>16 PPU</c> <c>Point</c>-filtered pixel-art sawtooth ring sprite
    /// (<c>Assets/Art/Vfx/SurgeSawtoothRing.png</c>, <c>Ember-to-Inferno</c> <c>#FFF3B0</c>/<c>#E63946</c>)
    /// and wires <see cref="LastBreathSurgeController"/>, <see cref="SurgeVisualFeedback"/>, and
    /// <see cref="SurgePreviewShowcase"/> into <c>Assets/Scenes/SampleScene.unity</c> for Story 5-3
    /// (<c>TR-surge-003</c>, <c>ADR-0004</c>) without spawning any additional <see cref="Light2D"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// // From command line:
    /// // Unity.exe -batchmode -quit -projectPath . -executeMethod LastSpark.Editor.SurgeVfxAssetBuilder.Build -logFile -
    /// LastSpark.Editor.SurgeVfxAssetBuilder.Build();
    /// </code>
    /// </example>
    public static class SurgeVfxAssetBuilder
    {
        /// <summary>Directory containing generated Surge VFX pixel-art sprites.</summary>
        public const string VfxArtDirectory = "Assets/Art/Vfx";

        /// <summary>Asset path of the <c>32x32</c> (<c>16 PPU</c>, <c>Point</c>) colorblind-safe sawtooth ring sprite.</summary>
        public const string SawtoothRingSpritePath = VfxArtDirectory + "/SurgeSawtoothRing.png";

        /// <summary>Target preview scene path updated with the Surge showcase wiring.</summary>
        public const string SampleScenePath = PixelCameraPreviewBuilder.SampleScenePath;

        private const int TextureSize = 32;
        private const int SawtoothToothCount = 12;
        private const string SpriteUnlitMaterialPath =
            "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Unlit-Default.mat";

        /// <summary>
        /// Generates <see cref="SawtoothRingSpritePath"/> (<c>16 PPU</c>, <c>FilterMode.Point</c>, uncompressed)
        /// and wires the Surge visual feedback &amp; showcase components in <see cref="SampleScenePath"/>
        /// while verifying <c>&lt;= 2</c> <see cref="Light2D"/> components scene-wide.
        /// </summary>
        [MenuItem("LastSpark/Build/Generate Surge VFX & Showcase")]
        public static void Build()
        {
            EnsureFolderExists("Assets/Art");
            EnsureFolderExists(VfxArtDirectory);

            Sprite ringSprite = CreateOrUpdateSawtoothRingSprite();
            if (ringSprite == null)
            {
                Debug.LogError($"[SurgeVfxAssetBuilder] Failed to generate or load '{SawtoothRingSpritePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            if (!File.Exists(Path.GetFullPath(SampleScenePath)))
            {
                PixelCameraPreviewBuilder.BuildPreviewScene();
            }

            Scene scene = EditorSceneManager.OpenScene(SampleScenePath, OpenSceneMode.Single);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogError($"[SurgeVfxAssetBuilder] Failed to open '{SampleScenePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            if (!WireSurgeIntoSampleScene(scene, ringSprite))
            {
                ExitBatchModeOnFailure();
                return;
            }

            if (!EditorSceneManager.SaveScene(scene, SampleScenePath))
            {
                Debug.LogError($"[SurgeVfxAssetBuilder] Failed to save '{SampleScenePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[SurgeVfxAssetBuilder] Generated '{SawtoothRingSpritePath}' and wired Surge showcase in '{SampleScenePath}'.");
        }

        private static Sprite CreateOrUpdateSawtoothRingSprite()
        {
            var texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            try
            {
                var pixels = new Color32[TextureSize * TextureSize];
                PaintSawtoothRing(pixels, TextureSize, TextureSize);
                texture.SetPixels32(pixels);
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                byte[] pngBytes = texture.EncodeToPNG();
                string fullPath = Path.GetFullPath(SawtoothRingSpritePath);
                string directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllBytes(fullPath, pngBytes);
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            AssetDatabase.ImportAsset(SawtoothRingSpritePath, ImportAssetOptions.ForceUpdate);

            if (AssetImporter.GetAtPath(SawtoothRingSpritePath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = PixelCameraFollow.DefaultPixelsPerUnit;
                importer.filterMode = FilterMode.Point;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;

                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteAlignment = (int)SpriteAlignment.Center;
                importer.SetTextureSettings(settings);

                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(SawtoothRingSpritePath);
        }

        private static void PaintSawtoothRing(Color32[] pixels, int width, int height)
        {
            Color32 clear = new Color32(0, 0, 0, 0);
            Color32 coreHot = new Color32(255, 243, 176, 255);    // #FFF3B0
            Color32 infernoRed = new Color32(230, 57, 70, 255);   // #E63946

            float center = (width - 1) * 0.5f; // 15.5f for 32x32
            const float innerTransparentRadius = 9.0f;
            const float innerCoreOuterRadius = 10.7f;
            const float toothBaseRadius = 11.2f;
            const float toothPeakDelta = 4.2f;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float dx = x - center;
                    float dy = y - center;
                    float radius = Mathf.Sqrt((dx * dx) + (dy * dy));

                    if (radius < innerTransparentRadius)
                    {
                        pixels[(y * width) + x] = clear;
                        continue;
                    }

                    if (radius < innerCoreOuterRadius)
                    {
                        pixels[(y * width) + x] = coreHot;
                        continue;
                    }

                    float angle = Mathf.Atan2(dy, dx);
                    if (angle < 0f)
                    {
                        angle += Mathf.PI * 2f;
                    }

                    float normalizedAngle = angle / (Mathf.PI * 2f);
                    float toothPhase = Mathf.Repeat(normalizedAngle * SawtoothToothCount, 1f);
                    float outerRadius = toothBaseRadius + (toothPhase * toothPeakDelta);

                    pixels[(y * width) + x] = radius <= outerRadius ? infernoRed : clear;
                }
            }
        }

        private static bool WireSurgeIntoSampleScene(Scene scene, Sprite ringSprite)
        {
            PlayerMovement playerMovement = Object.FindAnyObjectByType<PlayerMovement>();
            if (playerMovement == null)
            {
                Debug.LogError($"[SurgeVfxAssetBuilder] Could not find PlayerMovement in '{SampleScenePath}'.");
                return false;
            }

            GameObject playerGo = playerMovement.gameObject;
            Light2D playerPointLight = FindPlayerPointLight(playerGo);
            if (playerPointLight == null)
            {
                Debug.LogError($"[SurgeVfxAssetBuilder] Could not find existing player Point Light2D under '{playerGo.name}'.");
                return false;
            }

            // Ensure ADR-0004 light budget (<= 1 Point Light2D + 1 Global Light 2D) before and after wiring.
            if (!ValidateSceneLightBudget(scene))
            {
                return false;
            }

            PixelCameraFollow cameraFollow = Object.FindAnyObjectByType<PixelCameraFollow>();
            RunStateManager runStateManager = Object.FindAnyObjectByType<RunStateManager>();
            RunLifecycleController runLifecycle = Object.FindAnyObjectByType<RunLifecycleController>();

            SpriteRenderer ringRenderer = EnsureSawtoothRingChild(playerGo.transform, ringSprite);

            if (!playerGo.TryGetComponent(out LastBreathSurgeController surgeController))
            {
                surgeController = playerGo.AddComponent<LastBreathSurgeController>();
            }

            var surgeSerialized = new SerializedObject(surgeController);
            surgeSerialized.FindProperty("playerMovement").objectReferenceValue = playerMovement;
            surgeSerialized.FindProperty("runLifecycleController").objectReferenceValue = runLifecycle;
            surgeSerialized.FindProperty("runStateManager").objectReferenceValue = runStateManager;
            surgeSerialized.ApplyModifiedPropertiesWithoutUndo();

            if (!playerGo.TryGetComponent(out SurgeVisualFeedback visualFeedback))
            {
                visualFeedback = playerGo.AddComponent<SurgeVisualFeedback>();
            }

            var visualSerialized = new SerializedObject(visualFeedback);
            visualSerialized.FindProperty("playerPointLight").objectReferenceValue = playerPointLight;
            visualSerialized.FindProperty("sawtoothRingRenderer").objectReferenceValue = ringRenderer;
            visualSerialized.FindProperty("cameraFollow").objectReferenceValue = cameraFollow;
            visualSerialized.FindProperty("surgeController").objectReferenceValue = surgeController;
            visualSerialized.FindProperty("runLifecycleController").objectReferenceValue = runLifecycle;
            visualSerialized.FindProperty("runStateManager").objectReferenceValue = runStateManager;
            visualSerialized.ApplyModifiedPropertiesWithoutUndo();

            EnsureSurgeShowcaseRoot(scene, visualFeedback);
            EditorUtility.SetDirty(playerGo);

            return ValidateSceneLightBudget(scene);
        }

        private static SpriteRenderer EnsureSawtoothRingChild(Transform playerTransform, Sprite ringSprite)
        {
            Transform existingChild = playerTransform.Find("SurgeSawtoothRing");
            GameObject ringGo = existingChild != null ? existingChild.gameObject : new GameObject("SurgeSawtoothRing");
            if (existingChild == null)
            {
                ringGo.transform.SetParent(playerTransform, false);
            }

            ringGo.transform.localPosition = Vector3.zero;
            ringGo.transform.localRotation = Quaternion.identity;
            ringGo.transform.localScale = Vector3.one;

            if (!ringGo.TryGetComponent(out SpriteRenderer ringRenderer))
            {
                ringRenderer = ringGo.AddComponent<SpriteRenderer>();
            }

            ringRenderer.sprite = ringSprite;
            ringRenderer.sortingOrder = 9;
            ringRenderer.color = Color.white;
            ringRenderer.enabled = false;

            Material unlitMaterial = AssetDatabase.LoadAssetAtPath<Material>(SpriteUnlitMaterialPath);
            if (unlitMaterial != null)
            {
                ringRenderer.sharedMaterial = unlitMaterial;
            }

            EditorUtility.SetDirty(ringGo);
            return ringRenderer;
        }

        private static void EnsureSurgeShowcaseRoot(Scene scene, SurgeVisualFeedback visualFeedback)
        {
            GameObject showcaseGo = null;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == "SurgePreviewShowcase")
                {
                    showcaseGo = roots[i];
                    break;
                }
            }

            if (showcaseGo == null)
            {
                showcaseGo = new GameObject("SurgePreviewShowcase");
            }

            showcaseGo.transform.position = Vector3.zero;
            if (!showcaseGo.TryGetComponent(out SurgePreviewShowcase showcase))
            {
                showcase = showcaseGo.AddComponent<SurgePreviewShowcase>();
            }

            var showcaseSerialized = new SerializedObject(showcase);
            showcaseSerialized.FindProperty("visualFeedback").objectReferenceValue = visualFeedback;
            showcaseSerialized.FindProperty("keepSteadyShowcase").boolValue = true;
            showcaseSerialized.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(showcaseGo);
        }

        private static Light2D FindPlayerPointLight(GameObject playerGo)
        {
            Light2D[] playerLights = playerGo.GetComponentsInChildren<Light2D>(true);
            for (int i = 0; i < playerLights.Length; i++)
            {
                if (playerLights[i].lightType == Light2D.LightType.Point)
                {
                    return playerLights[i];
                }
            }

            return null;
        }

        private static bool ValidateSceneLightBudget(Scene scene)
        {
            Light2D[] sceneLights = Object.FindObjectsByType<Light2D>(FindObjectsInactive.Include);
            int pointLights = 0;
            int globalLights = 0;
            int totalSceneLights = 0;

            for (int i = 0; i < sceneLights.Length; i++)
            {
                if (sceneLights[i].gameObject.scene != scene)
                {
                    continue;
                }

                totalSceneLights++;
                if (sceneLights[i].lightType == Light2D.LightType.Point)
                {
                    pointLights++;
                }
                else if (sceneLights[i].lightType == Light2D.LightType.Global)
                {
                    globalLights++;
                }
            }

            if (pointLights > 1 || globalLights > 1 || totalSceneLights > 2)
            {
                Debug.LogError(
                    $"[SurgeVfxAssetBuilder] ADR-0004 Light2D budget exceeded in '{SampleScenePath}': " +
                    $"point={pointLights}, global={globalLights}, total={totalSceneLights}.");
                return false;
            }

            return true;
        }

        private static void EnsureFolderExists(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath))
            {
                return;
            }

            string[] segments = assetFolderPath.Split('/');
            string current = segments[0];
            for (int i = 1; i < segments.Length; i++)
            {
                string next = current + "/" + segments[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, segments[i]);
                }

                current = next;
            }
        }

        private static void ExitBatchModeOnFailure()
        {
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(1);
            }
        }
    }
}
