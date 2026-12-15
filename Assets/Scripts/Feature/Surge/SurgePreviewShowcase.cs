using LastSpark.Core.State;
using UnityEngine;

namespace LastSpark.Feature.Surge
{
    /// <summary>
    /// Lightweight zero-allocation preview showcase driving the <c>SampleScene.unity</c>
    /// Surge visual state (<c>#FFB347 -&gt; #E63946</c> player <c>Light2D</c> shift and rotating
    /// <c>#FFF3B0</c>/<c>#E63946</c> pixel-art sawtooth ring) for WebGL visual verification
    /// (<c>Story 5-3</c>, <c>TC-5-3-03</c>, <c>ADR-0004</c>) without affecting normal gameplay startup.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SurgePreviewShowcase : MonoBehaviour
    {
        [Header("Targets")]
        [SerializeField]
        private SurgeVisualFeedback visualFeedback;

        [SerializeField]
        private RunStateManager runStateManager;

        [Header("Showcase Mode")]
        [SerializeField]
        private bool keepSteadyShowcase = true;

        private RunStateManager subscribedStateManager;

        /// <summary>Wired <see cref="SurgeVisualFeedback"/> instance driven by this showcase.</summary>
        public SurgeVisualFeedback VisualFeedback => visualFeedback;

        /// <summary>Whether the showcase holds the <c>#E63946</c> lantern shift and rotating sawtooth ring continuously.</summary>
        public bool KeepSteadyShowcase => keepSteadyShowcase;

        private void OnEnable()
        {
            ResolveRunStateManager();
            SubscribePhaseEvents();
            ApplyShowcaseState();
        }

        private void OnDisable()
        {
            UnsubscribePhaseEvents();
            if (visualFeedback != null)
            {
                visualFeedback.SetShowcasePreview(false);
            }
        }

        /// <summary>
        /// Programmatically wires the target <see cref="SurgeVisualFeedback"/> and preview mode for scene builders or tests.
        /// </summary>
        /// <param name="targetVisualFeedback">Surge visual feedback controller to drive.</param>
        /// <param name="steadyShowcase">Whether to hold the Surge visual state continuously active.</param>
        public void Configure(SurgeVisualFeedback targetVisualFeedback, bool steadyShowcase = true)
        {
            if (visualFeedback != null && !ReferenceEquals(visualFeedback, targetVisualFeedback))
            {
                visualFeedback.SetShowcasePreview(false);
            }

            visualFeedback = targetVisualFeedback;
            keepSteadyShowcase = steadyShowcase;
            if (isActiveAndEnabled)
            {
                ApplyShowcaseState();
            }
        }

        private void ApplyShowcaseState()
        {
            if (visualFeedback == null)
            {
                return;
            }

            bool isTitleOrUnbound = subscribedStateManager == null ||
                subscribedStateManager.CurrentPhase == RunPhase.Title;
            visualFeedback.SetShowcasePreview(keepSteadyShowcase && isTitleOrUnbound);
        }

        private void HandlePhaseChanged(RunPhase phase)
        {
            ApplyShowcaseState();
        }

        private void ResolveRunStateManager()
        {
            if (runStateManager == null)
            {
                runStateManager = FindAnyObjectByType<RunStateManager>();
            }
        }

        private void SubscribePhaseEvents()
        {
            if (runStateManager != null && subscribedStateManager != runStateManager)
            {
                if (subscribedStateManager != null)
                {
                    subscribedStateManager.OnPhaseChanged -= HandlePhaseChanged;
                }

                runStateManager.OnPhaseChanged += HandlePhaseChanged;
                subscribedStateManager = runStateManager;
            }
        }

        private void UnsubscribePhaseEvents()
        {
            if (subscribedStateManager != null)
            {
                subscribedStateManager.OnPhaseChanged -= HandlePhaseChanged;
                subscribedStateManager = null;
            }
        }
    }
}
