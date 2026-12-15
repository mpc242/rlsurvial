using LastSpark.Core.Lifecycle;
using LastSpark.Core.State;
using LastSpark.Foundation.Movement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace LastSpark.Presentation.Hud
{
    /// <summary>
    /// Cycles the graveyard arena's visual color mood (<see cref="Camera.backgroundColor"/>,
    /// tiled floor <see cref="SpriteRenderer.color"/>, perimeter/tombstone decor tint, and global
    /// ambient <see cref="Light2D"/> tint) cleanly across subsequent runs (<c>PLAY AGAIN</c> /
    /// <c>RESTART</c>) without creating materials, adding lights, or mutating assets.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ArenaMoodController : MonoBehaviour, IRunLifecycleResettable
    {
        private readonly struct ArenaMoodPreset
        {
            public readonly string Name;
            public readonly Color CameraBackgroundColor;
            public readonly Color FloorTint;
            public readonly Color DecorTint;
            public readonly Color GlobalLightColor;
            public readonly float GlobalLightIntensity;

            public ArenaMoodPreset(
                string name,
                Color cameraBg,
                Color floorTint,
                Color decorTint,
                Color globalLightColor,
                float globalLightIntensity)
            {
                Name = name;
                CameraBackgroundColor = cameraBg;
                FloorTint = floorTint;
                DecorTint = decorTint;
                GlobalLightColor = globalLightColor;
                GlobalLightIntensity = globalLightIntensity;
            }
        }

        private static readonly ArenaMoodPreset[] Presets =
        {
            new ArenaMoodPreset(
                "Midnight Violet",
                new Color(11f / 255f, 10f / 255f, 18f / 255f, 1f),
                new Color(224f / 255f, 222f / 255f, 242f / 255f, 1f),
                new Color(230f / 255f, 228f / 255f, 246f / 255f, 1f),
                new Color(142f / 255f, 134f / 255f, 186f / 255f, 1f),
                0.48f),
            new ArenaMoodPreset(
                "Blood Moon Crimson",
                new Color(38f / 255f, 10f / 255f, 18f / 255f, 1f),
                new Color(255f / 255f, 152f / 255f, 158f / 255f, 1f),
                new Color(255f / 255f, 138f / 255f, 146f / 255f, 1f),
                new Color(235f / 255f, 112f / 255f, 118f / 255f, 1f),
                0.56f),
            new ArenaMoodPreset(
                "Toxic Crypt Emerald",
                new Color(9f / 255f, 28f / 255f, 22f / 255f, 1f),
                new Color(142f / 255f, 242f / 255f, 198f / 255f, 1f),
                new Color(156f / 255f, 232f / 255f, 200f / 255f, 1f),
                new Color(102f / 255f, 224f / 255f, 170f / 255f, 1f),
                0.54f),
            new ArenaMoodPreset(
                "Cursed Frost Mist",
                new Color(14f / 255f, 26f / 255f, 44f / 255f, 1f),
                new Color(156f / 255f, 202f / 255f, 255f / 255f, 1f),
                new Color(180f / 255f, 215f / 255f, 255f / 255f, 1f),
                new Color(128f / 255f, 186f / 255f, 255f / 255f, 1f),
                0.54f)
        };

        [Header("Scene Visual Targets")]
        [SerializeField]
        private Camera targetCamera;

        [SerializeField]
        private SpriteRenderer floorRenderer;

        [SerializeField]
        private Transform environmentDecorRoot;

        [SerializeField]
        private Light2D globalLight2D;

        [Header("Lifecycle")]
        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        private SpriteRenderer[] cachedDecorRenderers;
        private RunLifecycleController registeredLifecycle;
        private int activeMoodIndex;
        private bool hasInitializedFirstRun;

        /// <summary>Zero-based index of the currently applied arena mood preset.</summary>
        public int ActiveMoodIndex => activeMoodIndex;

        /// <summary>Human-readable name of the currently applied arena mood preset.</summary>
        public string ActiveMoodName => Presets[activeMoodIndex].Name;

        /// <summary>Total number of cyclical arena color moods available.</summary>
        public static int MoodCount => Presets.Length;

        private void Awake()
        {
            ResolveDependencies();
            ApplyMoodByIndex(0);
        }

        private void OnEnable()
        {
            ResolveDependencies();
            ApplyMoodByIndex(activeMoodIndex);
        }

        private void OnDestroy()
        {
            if (registeredLifecycle != null)
            {
                registeredLifecycle.UnregisterResettable(this);
                registeredLifecycle = null;
            }
        }

        /// <summary>Programmatic injection for tests or scene setup.</summary>
        public void Configure(
            Camera targetCam = null,
            SpriteRenderer targetFloor = null,
            Transform decorRoot = null,
            Light2D targetGlobalLight = null,
            RunStateManager stateManager = null,
            RunLifecycleController lifecycle = null)
        {
            if (targetCam != null) targetCamera = targetCam;
            if (targetFloor != null) floorRenderer = targetFloor;
            if (decorRoot != null)
            {
                environmentDecorRoot = decorRoot;
                cachedDecorRenderers = null;
            }

            if (targetGlobalLight != null) globalLight2D = targetGlobalLight;
            if (stateManager != null) runStateManager = stateManager;
            if (lifecycle != null) runLifecycleController = lifecycle;

            ResolveDependencies();
            ApplyMoodByIndex(activeMoodIndex);
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            if (!hasInitializedFirstRun)
            {
                hasInitializedFirstRun = true;
                activeMoodIndex = 0;
            }
            else
            {
                activeMoodIndex = (activeMoodIndex + 1) % Presets.Length;
            }

            ApplyMoodByIndex(activeMoodIndex);
        }

        /// <summary>Applies a specific mood preset index cleanly (wrapped modulo <see cref="MoodCount"/>).</summary>
        public void ApplyMoodByIndex(int index)
        {
            int wrapped = ((index % Presets.Length) + Presets.Length) % Presets.Length;
            activeMoodIndex = wrapped;
            ArenaMoodPreset preset = Presets[wrapped];

            if (targetCamera != null)
            {
                if (targetCamera.TryGetComponent(out PixelCameraFollow cameraFollow))
                {
                    cameraFollow.SetBackgroundColor(preset.CameraBackgroundColor);
                }
                else
                {
                    targetCamera.backgroundColor = preset.CameraBackgroundColor;
                }
            }

            if (floorRenderer != null)
            {
                floorRenderer.color = preset.FloorTint;
            }

            if (globalLight2D != null && globalLight2D.lightType == Light2D.LightType.Global)
            {
                globalLight2D.color = preset.GlobalLightColor;
                globalLight2D.intensity = preset.GlobalLightIntensity;
            }

            if (cachedDecorRenderers != null)
            {
                for (int i = 0; i < cachedDecorRenderers.Length; i++)
                {
                    if (cachedDecorRenderers[i] != null)
                    {
                        cachedDecorRenderers[i].color = preset.DecorTint;
                    }
                }
            }
        }

        private void ResolveDependencies()
        {
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
            }

            if (floorRenderer == null)
            {
                GameObject floorGo = GameObject.Find("GraveyardFloor");
                if (floorGo != null)
                {
                    floorGo.TryGetComponent(out floorRenderer);
                }
            }

            if (environmentDecorRoot == null)
            {
                GameObject decorGo = GameObject.Find("EnvironmentDecor");
                if (decorGo != null)
                {
                    environmentDecorRoot = decorGo.transform;
                }
            }

            if (cachedDecorRenderers == null && environmentDecorRoot != null)
            {
                cachedDecorRenderers = environmentDecorRoot.GetComponentsInChildren<SpriteRenderer>(true);
            }

            if (globalLight2D == null)
            {
                Light2D[] lights = Object.FindObjectsByType<Light2D>(FindObjectsInactive.Include);
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] != null && lights[i].lightType == Light2D.LightType.Global)
                    {
                        globalLight2D = lights[i];
                        break;
                    }
                }
            }

            if (runStateManager == null)
            {
                runStateManager = Object.FindAnyObjectByType<RunStateManager>();
            }

            if (runLifecycleController == null)
            {
                runLifecycleController = Object.FindAnyObjectByType<RunLifecycleController>();
            }

            if (runLifecycleController != null && registeredLifecycle != runLifecycleController)
            {
                registeredLifecycle?.UnregisterResettable(this);
                runLifecycleController.RegisterResettable(this);
                registeredLifecycle = runLifecycleController;
            }
        }
    }
}
