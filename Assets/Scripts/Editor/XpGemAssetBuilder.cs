using System.IO;
using LastSpark.Core.Progression;
using LastSpark.Foundation.Config;
using UnityEditor;
using UnityEngine;

namespace LastSpark.Editor
{
    /// <summary>
    /// Generates pixel-art 2-tier XP Soul Gem sprites (&lt; 10 vs &gt;= 10 XP, <c>16 PPU</c>, <c>FilterMode.Point</c>),
    /// <see cref="XpDraftConfigSO"/>, and <see cref="RunFeatureFlags"/> assets (<c>Story 4-1</c>/<c>4-2</c>).
    /// </summary>
    public static class XpGemAssetBuilder
    {
        /// <summary>Folder path for generated XP Soul Gem pixel-art textures.</summary>
        public const string GemArtFolder = "Assets/Art/Gems";

        /// <summary>Sprite asset path for normal XP Soul Gems (&lt; 10 XP).</summary>
        public const string SmallGemPath = "Assets/Art/Gems/XpGemSmall.png";

        /// <summary>Sprite asset path for merged / Elite XP Soul Gems (&gt;= 10 XP).</summary>
        public const string LargeGemPath = "Assets/Art/Gems/XpGemLarge.png";

        /// <summary>Asset path for the default <see cref="XpDraftConfigSO"/> ScriptableObject.</summary>
        public const string ConfigAssetPath = "Assets/Data/XpDraftConfigSO.asset";

        /// <summary>Asset path for the default MVP <see cref="RunFeatureFlags"/> ScriptableObject.</summary>
        public const string FeatureFlagsAssetPath = "Assets/Data/RunFeatureFlags.asset";

        private const int TextureSize = 16;
        private const float PixelsPerUnit = 16f;

        /// <summary>
        /// Generates both 2-tier XP gem PNG sprites, <see cref="ConfigAssetPath"/>, and <see cref="FeatureFlagsAssetPath"/>.
        /// Callable from the Unity menu or batchmode <c>-executeMethod LastSpark.Editor.XpGemAssetBuilder.Build</c>.
        /// </summary>
        [MenuItem("LastSpark/Build/Generate XP Gem Assets")]
        public static void Build()
        {
            EnsureFolderExists("Assets/Art");
            EnsureFolderExists(GemArtFolder);
            EnsureFolderExists("Assets/Data");

            Sprite smallSprite = CreateOrUpdateGemSpriteAsset(SmallGemPath, isLargeTier: false);
            Sprite largeSprite = CreateOrUpdateGemSpriteAsset(LargeGemPath, isLargeTier: true);

            XpDraftConfigSO config = AssetDatabase.LoadAssetAtPath<XpDraftConfigSO>(ConfigAssetPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<XpDraftConfigSO>();
                AssetDatabase.CreateAsset(config, ConfigAssetPath);
            }

            var serialized = new SerializedObject(config);
            serialized.FindProperty("smallTierGemSprite").objectReferenceValue = smallSprite;
            serialized.FindProperty("largeTierGemSprite").objectReferenceValue = largeSprite;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(config);

            RunFeatureFlags featureFlags = AssetDatabase.LoadAssetAtPath<RunFeatureFlags>(FeatureFlagsAssetPath);
            if (featureFlags == null)
            {
                featureFlags = ScriptableObject.CreateInstance<RunFeatureFlags>();
                AssetDatabase.CreateAsset(featureFlags, FeatureFlagsAssetPath);
            }

            var flagSerialized = new SerializedObject(featureFlags);
            flagSerialized.FindProperty("isBossModeEnabled").boolValue = true;
            flagSerialized.FindProperty("pumpkinGhoulEnabled").boolValue = true;
            flagSerialized.FindProperty("verticalSliceWeaponsEnabled").boolValue = true;
            flagSerialized.FindProperty("metaProgressionEnabled").boolValue = false;
            flagSerialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(featureFlags);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[XpGemAssetBuilder] Generated '{SmallGemPath}', '{LargeGemPath}', '{ConfigAssetPath}', and '{FeatureFlagsAssetPath}'.");
        }

        private static Sprite CreateOrUpdateGemSpriteAsset(string assetPath, bool isLargeTier)
        {
            var texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, mipChain: false);
            var pixels = new Color32[TextureSize * TextureSize];

            Color32 outline = new Color32(18, 22, 34, 255);
            Color32 outer = isLargeTier ? new Color32(245, 196, 66, 255) : new Color32(46, 196, 182, 255);
            Color32 inner = isLargeTier ? new Color32(255, 245, 190, 255) : new Color32(185, 255, 242, 255);
            Color32 highlight = new Color32(255, 255, 255, 255);

            int halfRadius = isLargeTier ? 6 : 4;
            int center = TextureSize / 2;

            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    int dx = Mathf.Abs(x - center);
                    int dy = Mathf.Abs(y - center);
                    int manhattan = dx + dy;

                    if (manhattan == halfRadius)
                    {
                        pixels[y * TextureSize + x] = outline;
                    }
                    else if (manhattan < halfRadius)
                    {
                        if (dx <= 1 && dy <= 1 && y >= center && x <= center)
                        {
                            pixels[y * TextureSize + x] = highlight;
                        }
                        else if (manhattan <= halfRadius - 2)
                        {
                            pixels[y * TextureSize + x] = inner;
                        }
                        else
                        {
                            pixels[y * TextureSize + x] = outer;
                        }
                    }
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();

            byte[] pngBytes = texture.EncodeToPNG();
            Object.DestroyImmediate(texture);

            string diskPath = Path.Combine(Directory.GetCurrentDirectory(), assetPath);
            File.WriteAllBytes(diskPath, pngBytes);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

            if (AssetImporter.GetAtPath(assetPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = PixelsPerUnit;
                importer.filterMode = FilterMode.Point;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static void EnsureFolderExists(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            string parent = Path.GetDirectoryName(folderPath)?.Replace('\\', '/');
            string leaf = Path.GetFileName(folderPath);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf))
            {
                AssetDatabase.CreateFolder(parent, leaf);
            }
        }
    }
}
