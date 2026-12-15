using UnityEditor;
using UnityEngine;

namespace LastSpark.Editor
{
    /// <summary>
    /// Builds and maintains the shared SRP-Batcher-compatible hit-flash material asset
    /// (<c>Assets/Materials/M_SpriteHitFlash.mat</c>) backed by <c>LastSpark/URP/SpriteHitFlash2D</c>
    /// for Story 3-3 (<c>TR-health-003</c>, <c>ADR-0004</c>) via Editor menu or headless batchmode.
    /// </summary>
    /// <example>
    /// <code>
    /// // From command line:
    /// // Unity.exe -batchmode -quit -projectPath . -executeMethod LastSpark.Editor.HitFlashAssetBuilder.BuildHitFlashMaterial -logFile -
    /// Material hitFlashMaterial = HitFlashAssetBuilder.BuildHitFlashMaterial();
    /// </code>
    /// </example>
    public static class HitFlashAssetBuilder
    {
        /// <summary>Asset path of the custom URP 2D hit-flash shader.</summary>
        public const string ShaderPath = "Assets/Shaders/SpriteHitFlash2D.shader";

        /// <summary>Asset path of the shared pure-white hit-flash material asset.</summary>
        public const string MaterialAssetPath = "Assets/Materials/M_SpriteHitFlash.mat";

        private const string ShaderName = "LastSpark/URP/SpriteHitFlash2D";

        private static readonly int ColorPropertyId = Shader.PropertyToID("_Color");
        private static readonly int FlashColorPropertyId = Shader.PropertyToID("_FlashColor");

        /// <summary>
        /// Ensures <c>Assets/Shaders</c> and <c>Assets/Materials</c> exist, resolves
        /// <see cref="ShaderPath"/> (falling back to <see cref="Shader.Find"/>), and creates or updates
        /// <see cref="MaterialAssetPath"/> with <c>_Color = Color.white</c>, <c>_FlashColor = Color.white</c>,
        /// and <c>enableInstancing = false</c> so URP's SRP Batcher batches all flashing sprites cleanly.
        /// </summary>
        /// <returns>The created or updated shared <see cref="Material"/> asset, or <c>null</c> if the shader failed to load.</returns>
        [MenuItem("LastSpark/Build/Generate HitFlash Material")]
        public static Material BuildHitFlashMaterial()
        {
            EnsureFolderExists("Assets/Shaders");
            EnsureFolderExists("Assets/Materials");

            Shader shader = LoadHitFlashShader();
            if (shader == null)
            {
                Debug.LogError(
                    $"[HitFlashAssetBuilder] Could not load hit-flash shader at '{ShaderPath}' or by name '{ShaderName}'.");
                ExitBatchModeOnFailure();
                return null;
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialAssetPath);
            bool isNewAsset = material == null;

            if (isNewAsset)
            {
                material = new Material(shader)
                {
                    name = "M_SpriteHitFlash"
                };
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
            }

            material.SetColor(ColorPropertyId, Color.white);
            material.SetColor(FlashColorPropertyId, Color.white);
            material.enableInstancing = false;

            if (isNewAsset)
            {
                AssetDatabase.CreateAsset(material, MaterialAssetPath);
            }
            else
            {
                EditorUtility.SetDirty(material);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Material savedMaterial = AssetDatabase.LoadAssetAtPath<Material>(MaterialAssetPath);
            Debug.Log($"[HitFlashAssetBuilder] Built '{MaterialAssetPath}' with shader '{shader.name}'.");
            return savedMaterial != null ? savedMaterial : material;
        }

        private static Shader LoadHitFlashShader()
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (shader == null)
            {
                AssetDatabase.ImportAsset(ShaderPath, ImportAssetOptions.ForceUpdate);
                shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            }

            if (shader == null)
            {
                shader = Shader.Find(ShaderName);
            }

            return shader;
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
