using System;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.State;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Core.Progression
{
    /// <summary>
    /// Core progression contract for XP Soul Gem drops, magnet attraction, XP curve tracking,
    /// and level-up drafting (<c>ADR-0002</c>, <c>ADR-0006</c>).
    /// </summary>
    public interface IXpDraftService
    {
        /// <summary>Current accumulated run XP.</summary>
        int CurrentXp { get; }

        /// <summary>Current player level within the active run (&gt;= 1).</summary>
        int CurrentLevel { get; }

        /// <summary>XP threshold required to advance from <see cref="CurrentLevel"/>.</summary>
        int XpToNextLevel { get; }

        /// <summary>Clamped effective magnet attraction radius in world units (<c>[2.5, 6.5]</c>).</summary>
        float EffectivePickupRadius { get; }

        /// <summary>Accumulated run Fallback damage bonus (<c>[0, 2.0]</c>), cleared on <see cref="OnRunReset"/>.</summary>
        float FallbackDamageBonus { get; }

        /// <summary>Pending Alpha Meta Essence gained from Fallback cards in this run.</summary>
        int PendingMetaEssence { get; }

        /// <summary>Number of sequential level-up Draft rounds queued or currently open.</summary>
        int PendingDraftCount { get; }

        /// <summary>True while a level-up Draft modal session is actively waiting for player selection.</summary>
        bool IsDraftOpen { get; }

        /// <summary>Active Draft cards offered in the current selection step.</summary>
        IReadOnlyList<DraftCardDefinition> ActiveDraftCards { get; }

        /// <summary>Raised whenever a Draft step opens or advances with rolled cards and remaining queue count.</summary>
        event Action<IReadOnlyList<DraftCardDefinition>, int> OnDraftPresented;

        /// <summary>Raised when Draft finishes cleanly or closes via death abort.</summary>
        event Action OnDraftClosed;

        /// <summary>Raised when pending/open Draft selections are aborted by <c>OnPlayerDied</c>.</summary>
        event Action OnDraftAborted;

        /// <summary>Configures runtime dependencies and optional 2-tier sprites cleanly without mutating assets.</summary>
        void Configure(
            ObjectPoolService targetPoolService,
            Transform targetPlayerTransform = null,
            XpDraftConfigSO targetConfig = null,
            Sprite smallSpriteOverride = null,
            Sprite largeSpriteOverride = null);

        /// <summary>Configures optional draft collaborators for card rolling, queue pausing, and Fallback reward execution.</summary>
        void ConfigureDraftDependencies(
            IHealthDamageService targetHealthService,
            IAutoWeaponService targetAutoWeaponService,
            RunFeatureFlags targetFeatureFlags = null,
            RunStateManager targetRunStateManager = null);

        /// <summary>Updates temporary passive and meta magnet percentage bonuses (<c>[0, 1]</c> and <c>[0, 0.5]</c>).</summary>
        void SetMagnetBonuses(float passiveBonus, float metaBonus);

        /// <summary>Updates the explicit world position fallback used when no player <see cref="Transform"/> is bound.</summary>
        void SetPlayerPosition(Vector2 position);

        /// <summary>Adds positive XP directly (e.g., collected gems or pool overflow XP) and raises <c>OnXpChanged</c>.</summary>
        void AddXp(int amount);

        /// <summary>Rolls up to 3 non-duplicate draft cards from the bound <see cref="IAutoWeaponService"/>.</summary>
        IReadOnlyList<DraftCardDefinition> RollDraftCards(int? randomSeed = null);

        /// <summary>Rolls up to 3 non-duplicate draft cards (plus MVP/Alpha Fallback cards when &lt; 3 regular upgrades exist).</summary>
        IReadOnlyList<DraftCardDefinition> RollDraftCards(
            int ownedWeaponCount,
            int ownedPassiveCount,
            IReadOnlyList<DraftCardDefinition> candidateSource = null,
            int? randomSeed = null);

        /// <summary>Executes the reward action for a selected <see cref="DraftCardDefinition"/>.</summary>
        void ApplyDraftChoice(DraftCardDefinition card);

        /// <summary>
        /// Attempts to select <paramref name="cardIndex"/> in <see cref="ActiveDraftCards"/>, enforcing
        /// <see cref="RunStateManager.IsDraftInputUnlocked"/> (<c>0.2s</c> unscaled guard), advancing sequential
        /// multi-level queues, or resuming gameplay with <c>0.25s</c> post-draft grace.
        /// </summary>
        bool TrySelectDraftCard(int cardIndex, int? nextRollSeed = null);

        /// <summary>Resets runtime progression counters and temporary bonuses for a fresh run.</summary>
        void OnRunReset();
    }
}
