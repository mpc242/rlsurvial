using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Automates PC WebGL builds for Last Spark using Unity 6.6 <see cref="BuildPipeline.BuildPlayer(BuildPlayerOptions)"/>.
/// Placed in the global namespace so CLI invocations (<c>-executeMethod WebGLBuilder.Build</c>) resolve directly.
/// </summary>
/// <example>
/// <code>
/// // From Unity Editor menu: Build/WebGL
/// // From command line:
/// // Unity.exe -batchmode -quit -projectPath . -buildTarget WebGL -executeMethod WebGLBuilder.Build -logFile -
/// WebGLBuilder.Build();
/// </code>
/// </example>
public static class WebGLBuilder
{
    private const string OutputDirectory = "Builds/WebGL";

    /// <summary>
    /// Configures WebGL player settings (Brotli, decompression fallback, single-threaded, no debug symbols)
    /// and builds all enabled scenes from <see cref="EditorBuildSettings.scenes"/> to <c>Builds/WebGL</c>.
    /// Exits with code <c>1</c> in batchmode if no enabled scenes exist or the build fails.
    /// </summary>
    [MenuItem("Build/WebGL")]
    public static void Build()
    {
        string[] enabledScenes = GetEnabledScenes();
        if (enabledScenes.Length == 0)
        {
            Debug.LogError("[WebGLBuilder] Build aborted: no enabled scenes found in EditorBuildSettings.");
            ExitBatchModeOnFailure();
            return;
        }

        ConfigureWebGLSettings();
        Directory.CreateDirectory(OutputDirectory);

        var options = new BuildPlayerOptions
        {
            scenes = enabledScenes,
            locationPathName = OutputDirectory,
            target = BuildTarget.WebGL,
            options = BuildOptions.None
        };

        Debug.Log($"[WebGLBuilder] Starting WebGL build ({enabledScenes.Length} scene(s)) -> '{OutputDirectory}'...");
        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;

        if (summary.result != BuildResult.Succeeded)
        {
            Debug.LogError(
                $"[WebGLBuilder] WebGL build failed with result={summary.result}, " +
                $"errors={summary.totalErrors}, warnings={summary.totalWarnings}, output='{summary.outputPath}'.");
            ExitBatchModeOnFailure();
            return;
        }

        InjectCanvasFocusOutlineReset(OutputDirectory);
        Debug.Log(
            $"[WebGLBuilder] WebGL build succeeded: output='{summary.outputPath}', " +
            $"size={summary.totalSize} bytes, duration={summary.totalTime.TotalSeconds:F2}s, " +
            $"warnings={summary.totalWarnings}.");
    }

    private static void InjectCanvasFocusOutlineReset(string outputDirectory)
    {
        string indexPath = Path.Combine(outputDirectory, "index.html");
        if (!File.Exists(indexPath))
        {
            return;
        }

        string html = File.ReadAllText(indexPath);
        const string styleRule = "<style>#unity-canvas:focus,#unity-canvas:focus-visible{outline:none!important;}</style>";
        if (html.Contains("#unity-canvas:focus") || !html.Contains("</head>"))
        {
            return;
        }

        html = html.Replace("</head>", $"    {styleRule}\n  </head>");
        File.WriteAllText(indexPath, html, new System.Text.UTF8Encoding(false));
    }

    /// <summary>
    /// Applies Unity 6.6 Physics2D layer collision exclusions via the official engine API
    /// and forces InputSystem C# wrapper codegen from <c>InputSystem_Actions.inputactions</c>.
    /// </summary>
    [MenuItem("Build/Apply Baseline Settings")]
    public static void ApplyBaselineSettings()
    {
        int player = LayerMask.NameToLayer("Player");
        int enemy = LayerMask.NameToLayer("Enemy");
        int projectile = LayerMask.NameToLayer("Projectile");
        int arenaBounds = LayerMask.NameToLayer("ArenaBounds");

        if (player >= 0 && enemy >= 0 && projectile >= 0 && arenaBounds >= 0)
        {
            Physics2D.IgnoreLayerCollision(enemy, enemy, true);
            Physics2D.IgnoreLayerCollision(projectile, projectile, true);
            Physics2D.IgnoreLayerCollision(player, projectile, true);
            Physics2D.IgnoreLayerCollision(player, player, true);
            Physics2D.IgnoreLayerCollision(enemy, arenaBounds, true);
            Physics2D.IgnoreLayerCollision(projectile, arenaBounds, true);
            Physics2D.IgnoreLayerCollision(player, arenaBounds, false);
        }
        else
        {
            Debug.LogWarning("[WebGLBuilder] One or more expected layers (Player, Enemy, Projectile, ArenaBounds) are missing in TagManager.");
        }

        ConfigureWebGLSettings();
        AssetDatabase.ImportAsset("Assets/Settings/InputSystem_Actions.inputactions", ImportAssetOptions.ForceUpdate);
        AssetDatabase.SaveAssets();
        Debug.Log("[WebGLBuilder] Applied Physics2D layer matrix and regenerated InputSystem_Actions wrapper.");
    }

    private static void ConfigureWebGLSettings()
    {
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.WebGL.threadsSupport = false;
        PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
    }

    private static string[] GetEnabledScenes()
    {
        EditorBuildSettingsScene[] configuredScenes = EditorBuildSettings.scenes;
        var enabledScenes = new List<string>(configuredScenes.Length);

        for (int i = 0; i < configuredScenes.Length; i++)
        {
            EditorBuildSettingsScene scene = configuredScenes[i];
            if (scene.enabled && !string.IsNullOrEmpty(scene.path))
            {
                enabledScenes.Add(scene.path);
            }
        }

        return enabledScenes.ToArray();
    }

    private static void ExitBatchModeOnFailure()
    {
        if (Application.isBatchMode)
        {
            EditorApplication.Exit(1);
        }
    }
}
