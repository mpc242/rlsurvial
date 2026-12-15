using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Feature.WaveAi
{
    /// <summary>
    /// Non-gameplay showcase helper in <c>SampleScene.unity</c> for Story 7-3
    /// (<c>TR-wave-ai-002</c>, <c>ADR-0004</c>): displays all <c>5</c> distinct <c>16 PPU Point</c>
    /// pixel-art enemy silhouettes (<c>Bat 16x16</c>, <c>Skeleton 24x24</c>, <c>Pumpkin Ghoul 24x24</c>,
    /// <c>Elite 32x32</c> with <c>#9D4EDD</c> foot aura, and <c>Boss Lord of Shadows 48x48</c>) plus
    /// the shrinking <c>#E63946</c> dashed <c>[!]</c> Boss AoE telegraph ring under <c>&lt;= 2</c>
    /// scene-wide <c>Light2D</c> components.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WaveEnemyPreviewShowcase : MonoBehaviour
    {
        [Header("Showcase Configuration")]
        [SerializeField]
        private bool keepSteadyShowcase = true;

        [SerializeField]
        private EnemyConfigSO batConfig;

        [SerializeField]
        private EnemyConfigSO skeletonConfig;

        [SerializeField]
        private EnemyConfigSO pumpkinGhoulConfig;

        [SerializeField]
        private EnemyConfigSO eliteConfig;

        [SerializeField]
        private EnemyConfigSO bossConfig;

        [SerializeField]
        private Sprite bossTelegraphRingSprite;

        [SerializeField]
        private Sprite bossTelegraphAlertSprite;

        [SerializeField]
        private Material sharedUnlitMaterial;

        private readonly SpriteRenderer[] enemyRenderers = new SpriteRenderer[5];
        private readonly Transform[] enemyTransforms = new Transform[5];
        private SpriteRenderer eliteAuraRenderer;
        private BossTelegraphVisual previewTelegraphVisual;

        private bool showcaseInitialized;
        private float telegraphCycle;

        private void OnEnable()
        {
            if (keepSteadyShowcase)
            {
                EnsureShowcaseCreated();
                SetShowcaseChildrenActive(true);
            }
            else
            {
                SetShowcaseChildrenActive(false);
            }
        }

        private void Start()
        {
            if (!keepSteadyShowcase)
            {
                SetShowcaseChildrenActive(false);
                return;
            }

            EnsureShowcaseCreated();
            SetShowcaseChildrenActive(true);
            UpdatePreviewTelegraph(0.35f);
        }

        private void OnDisable()
        {
            SetShowcaseChildrenActive(false);
        }

        private void Update()
        {
            if (!keepSteadyShowcase || !showcaseInitialized)
            {
                return;
            }

            telegraphCycle = (telegraphCycle + Mathf.Min(Time.unscaledDeltaTime, 0.05f) * 0.7f) % 1.0f;
            UpdatePreviewTelegraph(telegraphCycle);
        }

        /// <summary>
        /// Toggles steady showcase visibility for Editor scene builders transitioning to playable HUD/run mode.
        /// </summary>
        public void SetShowcaseKeepSteady(bool enabled)
        {
            keepSteadyShowcase = enabled;
            if (showcaseInitialized)
            {
                SetShowcaseChildrenActive(enabled);
            }
        }

        /// <summary>
        /// Ensures all showcase enemy sprites, Elite aura, and Boss telegraph visual exist in hierarchy.
        /// </summary>
        public void EnsureShowcaseCreated()
        {
            if (showcaseInitialized)
            {
                return;
            }

            CreateShowcaseSlot(0, "Showcase_Bat_16x16", new Vector3(-7.5f, 3.8f, 0f), batConfig);
            CreateShowcaseSlot(1, "Showcase_Skeleton_24x24", new Vector3(-3.8f, 3.8f, 0f), skeletonConfig);
            CreateShowcaseSlot(2, "Showcase_PumpkinGhoul_24x24", new Vector3(0.0f, 3.8f, 0f), pumpkinGhoulConfig);
            CreateShowcaseSlot(3, "Showcase_Elite_32x32", new Vector3(3.8f, 3.8f, 0f), eliteConfig);
            CreateShowcaseSlot(4, "Showcase_Boss_48x48", new Vector3(7.6f, 3.8f, 0f), bossConfig);

            if (enemyTransforms[3] != null && eliteConfig != null && eliteConfig.AuraSprite != null)
            {
                Transform existingAura = enemyTransforms[3].Find("Showcase_EliteAura");
                GameObject auraGo = existingAura != null ? existingAura.gameObject : new GameObject("Showcase_EliteAura");
                if (existingAura == null)
                {
                    auraGo.transform.SetParent(enemyTransforms[3], false);
                    auraGo.transform.localPosition = new Vector3(0f, -0.5f, 0f);
                }

                if (!auraGo.TryGetComponent(out eliteAuraRenderer))
                {
                    eliteAuraRenderer = auraGo.AddComponent<SpriteRenderer>();
                }

                eliteAuraRenderer.sprite = eliteConfig.AuraSprite;
                eliteAuraRenderer.sharedMaterial = eliteConfig.AuraMaterial != null
                    ? eliteConfig.AuraMaterial
                    : sharedUnlitMaterial;
                eliteAuraRenderer.sortingOrder = 4;
            }

            Transform teleChild = transform.Find("Showcase_BossTelegraph");
            GameObject teleGo = teleChild != null ? teleChild.gameObject : new GameObject("Showcase_BossTelegraph");
            if (teleChild == null)
            {
                teleGo.transform.SetParent(transform, false);
            }

            if (!teleGo.TryGetComponent(out previewTelegraphVisual))
            {
                previewTelegraphVisual = teleGo.AddComponent<BossTelegraphVisual>();
            }

            previewTelegraphVisual.SetEventBusListening(false);
            previewTelegraphVisual.Configure(bossTelegraphRingSprite, bossTelegraphAlertSprite, sharedUnlitMaterial);
            showcaseInitialized = true;
            UpdatePreviewTelegraph(0.35f);
        }

        private void CreateShowcaseSlot(int index, string name, Vector3 position, EnemyConfigSO config)
        {
            Transform existing = transform.Find(name);
            GameObject childGo = existing != null ? existing.gameObject : new GameObject(name);
            if (existing == null)
            {
                childGo.transform.SetParent(transform, false);
            }

            childGo.transform.localPosition = position;
            if (!childGo.TryGetComponent(out SpriteRenderer renderer))
            {
                renderer = childGo.AddComponent<SpriteRenderer>();
            }

            if (config != null)
            {
                renderer.sprite = config.DefaultSprite;
                renderer.sharedMaterial = config.DefaultMaterial != null
                    ? config.DefaultMaterial
                    : sharedUnlitMaterial;
            }

            renderer.sortingOrder = 6;
            enemyTransforms[index] = childGo.transform;
            enemyRenderers[index] = renderer;
        }

        private void UpdatePreviewTelegraph(float progress01)
        {
            if (previewTelegraphVisual == null || !keepSteadyShowcase)
            {
                return;
            }

            previewTelegraphVisual.ApplyTelegraphState(
                new BossTelegraphStateEvent(
                    isActive: true,
                    progress01: progress01,
                    center: new Vector2(5.8f, -3.6f),
                    radius: WaveDirector.DefaultBossTelegraphRadius));
        }

        private void SetShowcaseChildrenActive(bool active)
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                transform.GetChild(i).gameObject.SetActive(active);
            }

            for (int i = 0; i < enemyTransforms.Length; i++)
            {
                if (enemyTransforms[i] != null)
                {
                    enemyTransforms[i].gameObject.SetActive(active);
                }

                if (enemyRenderers[i] != null)
                {
                    enemyRenderers[i].enabled = active;
                }
            }

            if (eliteAuraRenderer != null)
            {
                eliteAuraRenderer.enabled = active;
            }

            if (previewTelegraphVisual != null)
            {
                if (!active)
                {
                    previewTelegraphVisual.SetEventBusListening(false);
                    previewTelegraphVisual.OnRunReset();
                    previewTelegraphVisual.gameObject.SetActive(false);
                }
                else
                {
                    previewTelegraphVisual.gameObject.SetActive(true);
                    previewTelegraphVisual.SetEventBusListening(false);
                    UpdatePreviewTelegraph(telegraphCycle);
                }
            }
        }
    }
}
