using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Core.Health
{
    /// <summary>
    /// Core contract for the ordered player health, shield, invulnerability, heal clamping,
    /// and damage intake pipeline defined by <c>TR-health-001..003</c> and <c>ADR-0006</c>.
    /// </summary>
    public interface IHealthDamageService
    {
        /// <summary>Player's current remaining HP (<c>0..MaxHp</c>).</summary>
        int CurrentHp { get; }

        /// <summary>Player's current maximum HP.</summary>
        int MaxHp { get; }

        /// <summary>Current absorption shield remaining before HP deduction.</summary>
        int ActiveShield { get; }

        /// <summary>Current flat armor reduction applied before Anti-One-Shot caps.</summary>
        int FlatArmor { get; }

        /// <summary>Remaining post-hit or post-draft invulnerability duration in seconds.</summary>
        float InvulnTimer { get; }

        /// <summary>Remaining Last-Breath Surge invulnerability shield duration in seconds.</summary>
        float SurgeShieldTimer { get; }

        /// <summary><c>true</c> while either <see cref="InvulnTimer"/> or <see cref="SurgeShieldTimer"/> is active.</summary>
        bool IsInvulnerable { get; }

        /// <summary><c>true</c> when the player is alive and strictly below <c>30%</c> <see cref="MaxHp"/>.</summary>
        bool IsLowHp { get; }

        /// <summary><c>true</c> once <see cref="CurrentHp"/> has reached <c>0</c> until <see cref="ResetRun"/>.</summary>
        bool IsDead { get; }

        /// <summary>
        /// Processes an incoming hit through the ordered 6-step player damage pipeline:
        /// invulnerability check, pre-mitigation low-HP Surge save, flat armor &amp; Anti-One-Shot cap,
        /// shield absorption, HP deduction, <c>0.45s</c> i-frames, and post-hit threshold/death events.
        /// </summary>
        /// <param name="incomingDamage">Raw incoming hit damage.</param>
        /// <param name="isTelegraphedBossHit"><c>true</c> for telegraphed Boss <c>[!]</c> hits (<c>40%</c> cap).</param>
        /// <returns><c>true</c> if shield and/or HP absorbed damage; <c>false</c> if invalid, dead, or blocked.</returns>
        bool ApplyPlayerHit(int incomingDamage, bool isTelegraphedBossHit = false);

        /// <summary>
        /// Processes a structured <see cref="PlayerDamagePacket"/> through the player damage pipeline.
        /// </summary>
        /// <param name="packet">Immutable damage packet payload.</param>
        /// <returns><c>true</c> if shield and/or HP absorbed damage; <c>false</c> if invalid, dead, or blocked.</returns>
        bool TakePlayerDamage(PlayerDamagePacket packet);

        /// <summary>
        /// Activates or refreshes the Last-Breath Surge invulnerability shield without truncating a longer active timer.
        /// </summary>
        /// <param name="duration">Shield duration in seconds (default <c>1.5s</c>).</param>
        void ActivateSurgeShield(float duration = 1.5f);

        /// <summary>
        /// Grants post-draft grace invulnerability using <c>Mathf.Max(invulnTimer, duration)</c>
        /// so an active <c>1.5s</c> Surge shield or longer i-frame window is never cut short.
        /// </summary>
        /// <param name="duration">Minimum post-draft grace duration in seconds (default <c>0.25s</c>).</param>
        void ActivatePostDraftGrace(float duration = 0.25f);

        /// <summary>
        /// Advances invulnerability and Surge shield timers under the <c>0.05s</c> max-timestep clamp.
        /// </summary>
        /// <param name="deltaTime">Frame delta time in seconds.</param>
        void TickTimers(float deltaTime);

        /// <summary>
        /// Sets the active absorption shield pool (clamped to <c>&gt;= 0</c>) and emits <c>OnShieldChanged</c> if altered.
        /// </summary>
        /// <param name="shieldAmount">Target shield capacity.</param>
        void SetActiveShield(int shieldAmount);

        /// <summary>
        /// Sets the player's flat armor value (clamped to <c>[0, 20]</c>).
        /// </summary>
        /// <param name="flatArmor">Target flat armor value.</param>
        void SetFlatArmor(int flatArmor);

        /// <summary>
        /// Recomputes and clamps <see cref="MaxHp"/> to <c>[80, 370]</c> from base HP, passive multiplier,
        /// and meta bonus, adding any positive mid-run MaxHP gain to <see cref="CurrentHp"/> when alive.
        /// </summary>
        /// <param name="baseHp">Base character HP (<c>80..200</c>).</param>
        /// <param name="passiveHpBonus">Additive passive MaxHP bonus fraction (e.g. <c>0.20f</c> for +20%).</param>
        /// <param name="metaHpBonus">Flat meta-progression HP bonus.</param>
        /// <returns>The updated clamped <see cref="MaxHp"/>.</returns>
        int RecalculateMaxHp(int baseHp, float passiveHpBonus, int metaHpBonus);

        /// <summary>
        /// Sets <see cref="MaxHp"/> clamped to <c>[80, 370]</c>, optionally adding positive mid-run delta
        /// to <see cref="CurrentHp"/> while alive, and clamping <see cref="CurrentHp"/> to <c>[0, MaxHp]</c>.
        /// </summary>
        /// <param name="newMaxHp">Target maximum HP prior to <c>[80, 370]</c> clamping.</param>
        /// <param name="addPositiveDeltaToCurrent">Whether positive MaxHP increases also heal by the exact delta when alive.</param>
        /// <returns>The updated clamped <see cref="MaxHp"/>.</returns>
        int SetMaxHp(int newMaxHp, bool addPositiveDeltaToCurrent = true);

        /// <summary>
        /// Heals the player up to <see cref="MaxHp"/> (or <c>floor(MaxHp * 0.30)</c> when
        /// <paramref name="allowAboveLowHpThreshold"/> is <c>false</c>), returning <c>0</c> when <see cref="IsDead"/>.
        /// </summary>
        /// <param name="amount">Requested heal amount.</param>
        /// <param name="allowAboveLowHpThreshold">If <c>false</c>, caps healing at the 30% low-HP threshold.</param>
        /// <returns>Actual HP restored (<c>0</c> when dead, full, or invalid amount).</returns>
        int ApplyHeal(int amount, bool allowAboveLowHpThreshold = true);

        /// <summary>
        /// Configures the shared URP 2D SRP-Batcher hit-flash material assigned on enemy hits.
        /// </summary>
        /// <param name="material">Shared <c>M_SpriteHitFlash</c> material asset, or <c>null</c> to disable hit-flash swaps.</param>
        void SetHitFlashMaterial(Material material);

        /// <summary>
        /// Queries enemy colliders overlapping the player contact circle via non-allocating <c>Physics2D.OverlapCircle</c>
        /// and applies at most one player hit per physics step before <c>0.45s</c> i-frames block remaining contacts.
        /// </summary>
        /// <returns><c>true</c> if a valid overlapping enemy inflicted shield/HP damage; otherwise <c>false</c>.</returns>
        bool ProcessContacts();

        /// <summary>
        /// Applies weapon damage, knockback, single-<c>OnEnemyKilled</c> emission, and pool release to <paramref name="target"/>.
        /// Returns <see cref="DamageResult.Zero"/> when <paramref name="target"/> is null, dead, pooled, or invulnerable.
        /// </summary>
        /// <param name="target">Target pooled enemy instance.</param>
        /// <param name="weaponBaseDamage">Base damage of the attacking weapon.</param>
        /// <param name="playerDamageBonus">Additive player damage bonus (e.g. <c>0.25f</c> for +25%).</param>
        /// <param name="surgeDamageBonus">Additive Last-Breath Surge damage bonus (e.g. <c>0.50f</c> for +50%).</param>
        /// <param name="critMultiplier">Multiplicative critical hit factor (default <c>1.0f</c>).</param>
        /// <param name="knockbackImpulse">Optional world-space knockback displacement applied on hit.</param>
        /// <returns>Immutable <see cref="DamageResult"/> recording computed damage and whether the hit killed.</returns>
        DamageResult ApplyEnemyDamage(
            PooledEnemy target,
            float weaponBaseDamage,
            float playerDamageBonus = 0f,
            float surgeDamageBonus = 0f,
            float critMultiplier = 1f,
            Vector2 knockbackImpulse = default);

        /// <summary>
        /// Resolves an active pooled enemy by Unity 6.6 <see cref="EntityId"/> and applies weapon damage,
        /// knockback, single-<c>OnEnemyKilled</c> emission, and pool release.
        /// </summary>
        /// <param name="targetId">Unity 6.6 <see cref="EntityId"/> of the target enemy <see cref="GameObject"/>.</param>
        /// <param name="weaponBaseDamage">Base damage of the attacking weapon.</param>
        /// <param name="playerDamageBonus">Additive player damage bonus (e.g. <c>0.25f</c> for +25%).</param>
        /// <param name="surgeDamageBonus">Additive Last-Breath Surge damage bonus (e.g. <c>0.50f</c> for +50%).</param>
        /// <param name="critMultiplier">Multiplicative critical hit factor (default <c>1.0f</c>).</param>
        /// <param name="knockbackImpulse">Optional world-space knockback displacement applied on hit.</param>
        /// <returns>Immutable <see cref="DamageResult"/> recording computed damage and whether the hit killed.</returns>
        DamageResult ApplyEnemyDamage(
            EntityId targetId,
            float weaponBaseDamage,
            float playerDamageBonus = 0f,
            float surgeDamageBonus = 0f,
            float critMultiplier = 1f,
            Vector2 knockbackImpulse = default);

        /// <summary>
        /// Restores run-scoped HP, shield, invulnerability timers, and death state for a fresh or restarted run.
        /// </summary>
        void ResetRun();
    }
}
