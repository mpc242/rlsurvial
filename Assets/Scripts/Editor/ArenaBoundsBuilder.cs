using LastSpark.Foundation.Movement;
using UnityEditor;
using UnityEngine;

namespace LastSpark.Editor
{
    /// <summary>
    /// Generates deterministic Physics2D material and closed <c>48x32</c> arena boundary prefab assets
    /// for Story 2-2 (<c>TR-movement-002</c>, <c>ADR-0001</c>) via Unity Editor menu or headless batchmode.
    /// </summary>
    /// <example>
    /// <code>
    /// // From command line:
    /// // Unity.exe -batchmode -quit -projectPath . -executeMethod LastSpark.Editor.ArenaBoundsBuilder.BuildAssets -logFile -
    /// ArenaBoundsBuilder.BuildAssets();
    /// </code>
    /// </example>
    public static class ArenaBoundsBuilder
    {
        /// <summary>Asset path of the zero-friction, zero-bounciness <see cref="PhysicsMaterial2D"/>.</summary>
        public const string ZeroFrictionMaterialAssetPath = "Assets/Settings/Physics/ZeroFriction2D.physicsMaterial2D";

        /// <summary>Asset path of the <c>48x32</c> closed <see cref="ArenaBounds"/> prefab.</summary>
        public const string ArenaBoundsPrefabAssetPath = "Assets/Prefabs/Arena/ArenaBounds.prefab";

        /// <summary>
        /// Creates or updates <see cref="ZeroFrictionMaterialAssetPath"/> and
        /// <see cref="ArenaBoundsPrefabAssetPath"/> cleanly in both interactive Editor and headless batchmode.
        /// </summary>
        [MenuItem("Last Spark/Build Arena Bounds Assets")]
        public static void BuildAssets()
        {
            EnsureFolderExists("Assets/Settings/Physics");
            EnsureFolderExists("Assets/Prefabs/Arena");

            PhysicsMaterial2D zeroFrictionMaterial = CreateOrUpdateZeroFrictionMaterial();
            if (zeroFrictionMaterial == null)
            {
                Debug.LogError($"[ArenaBoundsBuilder] Failed to create '{ZeroFrictionMaterialAssetPath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            if (!CreateOrUpdateArenaBoundsPrefab(zeroFrictionMaterial))
            {
                Debug.LogError($"[ArenaBoundsBuilder] Failed to save '{ArenaBoundsPrefabAssetPath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log(
                $"[ArenaBoundsBuilder] Built '{ZeroFrictionMaterialAssetPath}' and '{ArenaBoundsPrefabAssetPath}'.");
        }

        private static PhysicsMaterial2D CreateOrUpdateZeroFrictionMaterial()
        {
            PhysicsMaterial2D material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(ZeroFrictionMaterialAssetPath);
            if (material == null)
            {
                material = new PhysicsMaterial2D("ZeroFriction2D")
                {
                    friction = 0f,
                    bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine2D.Minimum,
                    bounceCombine = PhysicsMaterialCombine2D.Minimum
                };
                AssetDatabase.CreateAsset(material, ZeroFrictionMaterialAssetPath);
            }
            else
            {
                material.friction = 0f;
                material.bounciness = 0f;
                material.frictionCombine = PhysicsMaterialCombine2D.Minimum;
                material.bounceCombine = PhysicsMaterialCombine2D.Minimum;
                EditorUtility.SetDirty(material);
            }

            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(ZeroFrictionMaterialAssetPath);
        }

        private static bool CreateOrUpdateArenaBoundsPrefab(PhysicsMaterial2D zeroFrictionMaterial)
        {
            var root = new GameObject("ArenaBounds");
            try
            {
                root.transform.position = Vector3.zero;
                root.transform.rotation = Quaternion.identity;
                root.transform.localScale = Vector3.one;

                ArenaBounds bounds = root.AddComponent<ArenaBounds>();
                bounds.ConfigurePerimeter(zeroFrictionMaterial);

                PrefabUtility.SaveAsPrefabAsset(root, ArenaBoundsPrefabAssetPath, out bool success);
                return success;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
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
