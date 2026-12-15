using UnityEngine;
using UnityEngine.Rendering;

namespace LastSpark.Feature.Combat
{
    /// <summary>
    /// Non-gameplay showcase helper in <c>SampleScene.unity</c> for Story 6-3
    /// (<c>TR-combat-002</c>, <c>ADR-0004</c>): displays all <c>4</c> crisp <c>16 PPU Point</c>
    /// weapon archetypes and live motion trails side-by-side in normal Ember (<c>#FFB347</c>/<c>#FFF3B0</c>)
    /// on the left and <c>synergy_empowered</c> Inferno (<c>#E63946</c>) on the right while adding
    /// <c>0</c> <see cref="UnityEngine.Rendering.Universal.Light2D"/> components and <c>0</c> material clones.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AutoWeaponPreviewShowcase : MonoBehaviour
    {
        [Header("Showcase Configuration")]
        [SerializeField]
        private bool keepSteadyShowcase = true;

        [SerializeField]
        private WeaponConfigSO lanternBoltConfig;

        [SerializeField]
        private WeaponConfigSO pumpkinOrbitConfig;

        [SerializeField]
        private WeaponConfigSO reaperScytheConfig;

        [SerializeField]
        private WeaponConfigSO emberNovaConfig;

        private const float LeftLaneCenterX = -6.5f;
        private const float RightLaneCenterX = 6.5f;
        private const float BoltY = 3.4f;
        private const float ScytheY = 1.0f;
        private const float NovaY = -2.2f;
        private const float OrbitY = -5.0f;

        private readonly SpriteRenderer[] spriteRenderers = new SpriteRenderer[8];
        private readonly TrailRenderer[] trailRenderers = new TrailRenderer[8];
        private readonly Transform[] itemTransforms = new Transform[8];

        private bool showcaseInitialized;
        private float elapsed;
        private float prevBoltPhaseLeft;
        private float prevBoltPhaseRight;

        private void OnEnable()
        {
            if (keepSteadyShowcase)
            {
                EnsureShowcaseCreated();
                SetShowcaseChildrenActive(true);
            }
            else if (showcaseInitialized)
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
            AdvanceShowcaseMotion(0f);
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

            elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            AdvanceShowcaseMotion(elapsed);
        }

        private void SetShowcaseChildrenActive(bool active)
        {
            for (int i = 0; i < itemTransforms.Length; i++)
            {
                if (trailRenderers[i] != null)
                {
                    trailRenderers[i].Clear();
                    trailRenderers[i].enabled = active && i != 4 && i != 5;
                }

                if (itemTransforms[i] != null)
                {
                    itemTransforms[i].gameObject.SetActive(active);
                }
            }
        }

        /// <summary>
        /// Ensures the <c>8</c> preview weapon items (<c>4</c> Ember + <c>4</c> Inferno) exist
        /// using <see cref="Renderer.sharedMaterial"/> with zero <c>Light2D</c> components.
        /// </summary>
        public void EnsureShowcaseCreated()
        {
            if (showcaseInitialized)
            {
                return;
            }

            SetupSlot(0, "Showcase_Ember_LanternBolt", lanternBoltConfig, empowered: false, withTrail: true);
            SetupSlot(1, "Showcase_Inferno_LanternBolt", lanternBoltConfig, empowered: true, withTrail: true);
            SetupSlot(2, "Showcase_Ember_ReaperScythe", reaperScytheConfig, empowered: false, withTrail: true);
            SetupSlot(3, "Showcase_Inferno_ReaperScythe", reaperScytheConfig, empowered: true, withTrail: true);
            SetupSlot(4, "Showcase_Ember_EmberNova", emberNovaConfig, empowered: false, withTrail: false);
            SetupSlot(5, "Showcase_Inferno_EmberNova", emberNovaConfig, empowered: true, withTrail: false);
            SetupSlot(6, "Showcase_Ember_PumpkinOrbit", pumpkinOrbitConfig, empowered: false, withTrail: true);
            SetupSlot(7, "Showcase_Inferno_PumpkinOrbit", pumpkinOrbitConfig, empowered: true, withTrail: true);

            showcaseInitialized = true;
        }

        private void SetupSlot(
            int index,
            string childName,
            WeaponConfigSO config,
            bool empowered,
            bool withTrail)
        {
            Transform existing = transform.Find(childName);
            GameObject childGo = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null)
            {
                childGo.transform.SetParent(transform, false);
            }

            itemTransforms[index] = childGo.transform;

            if (!childGo.TryGetComponent(out SpriteRenderer sr))
            {
                sr = childGo.AddComponent<SpriteRenderer>();
            }

            sr.shadowCastingMode = ShadowCastingMode.Off;
            sr.receiveShadows = false;
            sr.sortingOrder = config != null ? config.SortingOrder : WeaponConfigSO.DefaultSortingOrder;
            if (config != null && config.SharedUnlitMaterial != null)
            {
                sr.sharedMaterial = config.SharedUnlitMaterial;
            }

            Sprite sprite = config != null ? config.ResolveVisualSprite(empowered) : null;
            if (sprite != null)
            {
                sr.sprite = sprite;
                sr.color = Color.white;
            }
            else
            {
                sr.color = empowered ? WeaponConfigSO.InfernoEmpoweredColor : WeaponConfigSO.EmberBaseColor;
            }

            spriteRenderers[index] = sr;

            TrailRenderer tr = childGo.GetComponent<TrailRenderer>();
            if (withTrail && tr == null)
            {
                tr = childGo.AddComponent<TrailRenderer>();
            }

            if (tr != null)
            {
                if (config != null && config.SharedUnlitMaterial != null)
                {
                    tr.sharedMaterial = config.SharedUnlitMaterial;
                }

                tr.shadowCastingMode = ShadowCastingMode.Off;
                tr.receiveShadows = false;
                tr.sortingOrder = sr.sortingOrder - 1;
                tr.minVertexDistance = 0.06f;
                tr.time = empowered ? 0.30f : 0.22f;
                tr.widthMultiplier = config != null
                    ? (empowered ? config.EmpoweredTrailWidth * 1.4f : config.BaseTrailWidth * 1.2f)
                    : (empowered ? 0.30f : 0.16f);

                if (empowered)
                {
                    tr.startColor = WeaponConfigSO.InfernoEmpoweredColor;
                    tr.endColor = new Color(
                        WeaponConfigSO.InfernoEmpoweredColor.r,
                        WeaponConfigSO.InfernoEmpoweredColor.g,
                        WeaponConfigSO.InfernoEmpoweredColor.b,
                        0.15f);
                }
                else
                {
                    tr.startColor = WeaponConfigSO.EmberCoreColor;
                    tr.endColor = new Color(
                        WeaponConfigSO.EmberBaseColor.r,
                        WeaponConfigSO.EmberBaseColor.g,
                        WeaponConfigSO.EmberBaseColor.b,
                        0.12f);
                }

                tr.enabled = withTrail;
            }

            trailRenderers[index] = tr;
        }

        private void AdvanceShowcaseMotion(float t)
        {
            float boltPeriod = 1.6f;
            float leftPhase = Mathf.Repeat(t / boltPeriod, 1f);
            float rightPhase = Mathf.Repeat((t + 0.35f) / boltPeriod, 1f);

            UpdateBoltSlot(0, LeftLaneCenterX, leftPhase, ref prevBoltPhaseLeft, scale: 1.75f);
            UpdateBoltSlot(1, RightLaneCenterX, rightPhase, ref prevBoltPhaseRight, scale: 2.0f);

            float scytheAngle = t * 4.5f;
            if (itemTransforms[2] != null)
            {
                float x = LeftLaneCenterX + Mathf.Cos(t * 2.4f) * 2.1f;
                float y = ScytheY + Mathf.Sin(t * 2.4f) * 0.55f;
                itemTransforms[2].position = new Vector3(x, y, 0f);
                itemTransforms[2].rotation = Quaternion.Euler(0f, 0f, scytheAngle * Mathf.Rad2Deg);
                itemTransforms[2].localScale = new Vector3(1.5f, 1.5f, 1f);
            }

            if (itemTransforms[3] != null)
            {
                float x = RightLaneCenterX + Mathf.Cos(t * 2.4f) * 2.1f;
                float y = ScytheY + Mathf.Sin(t * 2.4f) * 0.55f;
                itemTransforms[3].position = new Vector3(x, y, 0f);
                itemTransforms[3].rotation = Quaternion.Euler(0f, 0f, -scytheAngle * Mathf.Rad2Deg);
                itemTransforms[3].localScale = new Vector3(1.9f, 1.9f, 1f);
            }

            float pulseLeft = 1.8f + Mathf.Repeat(t * 0.9f, 1f) * 1.4f;
            if (itemTransforms[4] != null)
            {
                itemTransforms[4].position = new Vector3(LeftLaneCenterX, NovaY, 0f);
                itemTransforms[4].rotation = Quaternion.Euler(0f, 0f, t * 25f);
                itemTransforms[4].localScale = new Vector3(pulseLeft, pulseLeft, 1f);
            }

            float pulseRight = 2.0f + Mathf.Repeat((t + 0.4f) * 0.9f, 1f) * 1.8f;
            if (itemTransforms[5] != null)
            {
                itemTransforms[5].position = new Vector3(RightLaneCenterX, NovaY, 0f);
                itemTransforms[5].rotation = Quaternion.Euler(0f, 0f, -t * 35f);
                itemTransforms[5].localScale = new Vector3(pulseRight, pulseRight, 1f);
            }

            float orbitAngle = t * 3.14f;
            if (itemTransforms[6] != null)
            {
                float x = LeftLaneCenterX + Mathf.Cos(orbitAngle) * 1.6f;
                float y = OrbitY + Mathf.Sin(orbitAngle) * 1.1f;
                itemTransforms[6].position = new Vector3(x, y, 0f);
                itemTransforms[6].localScale = new Vector3(1.6f, 1.6f, 1f);
            }

            if (itemTransforms[7] != null)
            {
                float x = RightLaneCenterX + Mathf.Cos(orbitAngle) * 2.0f;
                float y = OrbitY + Mathf.Sin(orbitAngle) * 1.35f;
                itemTransforms[7].position = new Vector3(x, y, 0f);
                itemTransforms[7].localScale = new Vector3(1.85f, 1.85f, 1f);
            }
        }

        private void UpdateBoltSlot(int slotIndex, float centerX, float phase, ref float prevPhase, float scale)
        {
            Transform target = itemTransforms[slotIndex];
            if (target == null)
            {
                return;
            }

            if (phase < prevPhase && trailRenderers[slotIndex] != null)
            {
                trailRenderers[slotIndex].Clear();
            }

            prevPhase = phase;
            float x = Mathf.Lerp(centerX - 2.3f, centerX + 2.3f, phase);
            float y = BoltY + Mathf.Sin(phase * Mathf.PI) * 0.25f;
            target.position = new Vector3(x, y, 0f);
            target.rotation = Quaternion.identity;
            target.localScale = new Vector3(scale, scale, 1f);
        }
    }
}
