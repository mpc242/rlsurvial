using System.Collections.Generic;

namespace LastSpark.Core.Progression
{
    /// <summary>
    /// Decoupled Core contract between <see cref="XpDraftService"/> and Auto-Weapon / Passive loadout state
    /// (<c>ADR-0006</c>, <c>TR-xp-draft-002</c>).
    /// </summary>
    public interface IAutoWeaponService
    {
        /// <summary>Number of weapon slots currently occupied (<c>0..4</c>).</summary>
        int OwnedWeaponCount { get; }

        /// <summary>Number of passive slots currently occupied (<c>0..4</c>).</summary>
        int OwnedPassiveCount { get; }

        /// <summary>Accumulated run Fallback damage bonus (<c>[0, 2.0]</c>, cleared on <c>ResetRun()</c>).</summary>
        float FallbackDamageBonus { get; }

        /// <summary>Returns candidate weapon/passive upgrades for the current loadout.</summary>
        IReadOnlyList<DraftCardDefinition> GetEligibleUpgrades();

        /// <summary>Applies a selected weapon or passive upgrade choice by ID.</summary>
        /// <param name="upgradeId">Identifier of the selected upgrade.</param>
        void ApplyUpgradeChoice(string upgradeId);

        /// <summary>Adds <paramref name="delta"/> (e.g. <c>+0.08f</c>) to <see cref="FallbackDamageBonus"/> capped at <c>2.0f</c>.</summary>
        /// <param name="delta">Additive run damage bonus fraction.</param>
        void ApplyFallbackDamageBonus(float delta);

        /// <summary>Returns cumulative actual damage dealt per equipped weapon ID for End-Run summary.</summary>
        IReadOnlyDictionary<string, int> GetWeaponDamageBreakdown();
    }
}
