using System;
using UnityEngine;

namespace LastSpark.Foundation.Events
{
    /// <summary>
    /// Identifies enemy archetypes spawned from the unified <c>PooledEnemy</c> pool.
    /// </summary>
    public enum EnemyType
    {
        /// <summary>Fast, low-HP aerial swarmer (Bat).</summary>
        Bat = 0,

        /// <summary>Standard melee swarmer (Skeleton).</summary>
        Skeleton = 1,

        /// <summary>Heavy tank swarmer (Pumpkin Ghoul).</summary>
        PumpkinGhoul = 2,

        /// <summary>Milestone mini-boss encounter (Elite Pumpkin Lord).</summary>
        ElitePumpkinLord = 3,

        /// <summary>Final arena boss encounter (Lord of Shadows).</summary>
        LordOfShadows = 4
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnEnemyKilled"/>
    /// when a live enemy transitions to dead during combat (never emitted on pool eviction or stray despawn).
    /// </summary>
    /// <example>
    /// <code>
    /// var evt = new EnemyKilledEvent(EnemyType.Bat, transform.position, 2);
    /// GameEventBus.RaiseEnemyKilled(evt);
    /// </code>
    /// </example>
    public readonly struct EnemyKilledEvent : IEquatable<EnemyKilledEvent>
    {
        /// <summary>Archetype of the defeated enemy.</summary>
        public readonly EnemyType Type;

        /// <summary>World-space position where the enemy was defeated.</summary>
        public readonly Vector2 Position;

        /// <summary>XP Soul Gem value awarded for this kill.</summary>
        public readonly int XpValue;

        /// <summary>
        /// Creates an immutable kill event payload.
        /// </summary>
        /// <param name="type">Archetype of the defeated enemy.</param>
        /// <param name="position">World-space defeat position.</param>
        /// <param name="xpValue">XP value dropped on defeat.</param>
        public EnemyKilledEvent(EnemyType type, Vector2 position, int xpValue)
        {
            Type = type;
            Position = position;
            XpValue = xpValue;
        }

        /// <inheritdoc />
        public bool Equals(EnemyKilledEvent other)
        {
            return Type == other.Type && Position.Equals(other.Position) && XpValue == other.XpValue;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is EnemyKilledEvent other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Type;
                hash = (hash * 397) ^ Position.GetHashCode();
                hash = (hash * 397) ^ XpValue;
                return hash;
            }
        }

        /// <summary>Checks value equality between two kill event payloads.</summary>
        public static bool operator ==(EnemyKilledEvent left, EnemyKilledEvent right) => left.Equals(right);

        /// <summary>Checks value inequality between two kill event payloads.</summary>
        public static bool operator !=(EnemyKilledEvent left, EnemyKilledEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnHpChanged"/>
    /// whenever the player's current or maximum HP changes.
    /// </summary>
    public readonly struct HpChangedEvent : IEquatable<HpChangedEvent>
    {
        /// <summary>Player's updated current HP.</summary>
        public readonly int CurrentHp;

        /// <summary>Player's current maximum HP.</summary>
        public readonly int MaxHp;

        /// <summary>
        /// Creates an immutable HP change event payload.
        /// </summary>
        /// <param name="currentHp">Updated current HP.</param>
        /// <param name="maxHp">Current maximum HP.</param>
        public HpChangedEvent(int currentHp, int maxHp)
        {
            CurrentHp = currentHp;
            MaxHp = maxHp;
        }

        /// <inheritdoc />
        public bool Equals(HpChangedEvent other)
        {
            return CurrentHp == other.CurrentHp && MaxHp == other.MaxHp;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is HpChangedEvent other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                return (CurrentHp * 397) ^ MaxHp;
            }
        }

        /// <summary>Checks value equality between two HP change payloads.</summary>
        public static bool operator ==(HpChangedEvent left, HpChangedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality between two HP change payloads.</summary>
        public static bool operator !=(HpChangedEvent left, HpChangedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnShieldChanged"/>
    /// whenever the player's absorption shield changes.
    /// </summary>
    public readonly struct ShieldChangedEvent : IEquatable<ShieldChangedEvent>
    {
        /// <summary>Whether the player currently has an active absorption shield (<c>ActiveShield &gt; 0</c>).</summary>
        public readonly bool HasShield;

        /// <summary>Remaining shield absorption amount.</summary>
        public readonly int ActiveShield;

        /// <summary>
        /// Creates an immutable shield change event payload.
        /// </summary>
        /// <param name="hasShield">Whether shield is currently active.</param>
        /// <param name="activeShield">Remaining shield amount.</param>
        public ShieldChangedEvent(bool hasShield, int activeShield)
        {
            HasShield = hasShield;
            ActiveShield = activeShield;
        }

        /// <inheritdoc />
        public bool Equals(ShieldChangedEvent other)
        {
            return HasShield == other.HasShield && ActiveShield == other.ActiveShield;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is ShieldChangedEvent other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                return (HasShield.GetHashCode() * 397) ^ ActiveShield;
            }
        }

        /// <summary>Checks value equality between two shield change payloads.</summary>
        public static bool operator ==(ShieldChangedEvent left, ShieldChangedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality between two shield change payloads.</summary>
        public static bool operator !=(ShieldChangedEvent left, ShieldChangedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnPlayerDamaged"/>
    /// after an incoming player hit resolves through shield absorption and HP deduction.
    /// </summary>
    public readonly struct PlayerDamagedEvent : IEquatable<PlayerDamagedEvent>
    {
        /// <summary>Actual HP deducted after armor, caps, and shield absorption.</summary>
        public readonly int AppliedHpDamage;

        /// <summary>Damage absorbed by the player's active shield.</summary>
        public readonly int ShieldAbsorbed;

        /// <summary>Player HP remaining after this hit.</summary>
        public readonly int CurrentHp;

        /// <summary>Player maximum HP at the time of this hit.</summary>
        public readonly int MaxHp;

        /// <summary>Whether the hit originated from a telegraphed Boss <c>[!]</c> attack.</summary>
        public readonly bool IsTelegraphedBossHit;

        /// <summary>
        /// Creates an immutable player damaged event payload.
        /// </summary>
        /// <param name="appliedHpDamage">Actual HP lost.</param>
        /// <param name="shieldAbsorbed">Damage absorbed by shield.</param>
        /// <param name="currentHp">Remaining HP after damage.</param>
        /// <param name="maxHp">Current maximum HP.</param>
        /// <param name="isTelegraphedBossHit">Whether this was a telegraphed Boss hit.</param>
        public PlayerDamagedEvent(
            int appliedHpDamage,
            int shieldAbsorbed,
            int currentHp,
            int maxHp,
            bool isTelegraphedBossHit)
        {
            AppliedHpDamage = appliedHpDamage;
            ShieldAbsorbed = shieldAbsorbed;
            CurrentHp = currentHp;
            MaxHp = maxHp;
            IsTelegraphedBossHit = isTelegraphedBossHit;
        }

        /// <inheritdoc />
        public bool Equals(PlayerDamagedEvent other)
        {
            return AppliedHpDamage == other.AppliedHpDamage
                && ShieldAbsorbed == other.ShieldAbsorbed
                && CurrentHp == other.CurrentHp
                && MaxHp == other.MaxHp
                && IsTelegraphedBossHit == other.IsTelegraphedBossHit;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is PlayerDamagedEvent other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = AppliedHpDamage;
                hash = (hash * 397) ^ ShieldAbsorbed;
                hash = (hash * 397) ^ CurrentHp;
                hash = (hash * 397) ^ MaxHp;
                hash = (hash * 397) ^ IsTelegraphedBossHit.GetHashCode();
                return hash;
            }
        }

        /// <summary>Checks value equality between two player damaged payloads.</summary>
        public static bool operator ==(PlayerDamagedEvent left, PlayerDamagedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality between two player damaged payloads.</summary>
        public static bool operator !=(PlayerDamagedEvent left, PlayerDamagedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnLowHpThresholdReached"/>
    /// when a surviving player finishes a hit below the <c>30%</c> MaxHP threshold.
    /// </summary>
    public readonly struct LowHpThresholdReachedEvent : IEquatable<LowHpThresholdReachedEvent>
    {
        /// <summary>Player's current HP below the low-HP threshold.</summary>
        public readonly int CurrentHp;

        /// <summary>Player's current maximum HP.</summary>
        public readonly int MaxHp;

        /// <summary>
        /// Creates an immutable low-HP threshold event payload.
        /// </summary>
        /// <param name="currentHp">Current HP (&gt; 0 and &lt; 30% MaxHP).</param>
        /// <param name="maxHp">Current maximum HP.</param>
        public LowHpThresholdReachedEvent(int currentHp, int maxHp)
        {
            CurrentHp = currentHp;
            MaxHp = maxHp;
        }

        /// <inheritdoc />
        public bool Equals(LowHpThresholdReachedEvent other)
        {
            return CurrentHp == other.CurrentHp && MaxHp == other.MaxHp;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is LowHpThresholdReachedEvent other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                return (CurrentHp * 397) ^ MaxHp;
            }
        }

        /// <summary>Checks value equality between two low-HP threshold payloads.</summary>
        public static bool operator ==(LowHpThresholdReachedEvent left, LowHpThresholdReachedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality between two low-HP threshold payloads.</summary>
        public static bool operator !=(LowHpThresholdReachedEvent left, LowHpThresholdReachedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnIncomingHitWhileLowHp"/>
    /// BEFORE mitigation/deduction so a ready Surge system can activate <c>1.5s</c> invulnerability and save the player.
    /// </summary>
    public readonly struct IncomingHitWhileLowHpEvent : IEquatable<IncomingHitWhileLowHpEvent>
    {
        /// <summary>Raw incoming hit damage prior to mitigation and caps.</summary>
        public readonly int IncomingDamage;

        /// <summary>Player's current HP prior to resolving the hit.</summary>
        public readonly int CurrentHp;

        /// <summary>Player's current maximum HP.</summary>
        public readonly int MaxHp;

        /// <summary>Whether the incoming hit is a telegraphed Boss <c>[!]</c> strike.</summary>
        public readonly bool IsTelegraphedBossHit;

        /// <summary>
        /// Creates an immutable pre-mitigation low-HP warning payload.
        /// </summary>
        /// <param name="incomingDamage">Raw incoming damage.</param>
        /// <param name="currentHp">Current HP before mitigation.</param>
        /// <param name="maxHp">Current maximum HP.</param>
        /// <param name="isTelegraphedBossHit">Whether this is a telegraphed Boss hit.</param>
        public IncomingHitWhileLowHpEvent(
            int incomingDamage,
            int currentHp,
            int maxHp,
            bool isTelegraphedBossHit)
        {
            IncomingDamage = incomingDamage;
            CurrentHp = currentHp;
            MaxHp = maxHp;
            IsTelegraphedBossHit = isTelegraphedBossHit;
        }

        /// <inheritdoc />
        public bool Equals(IncomingHitWhileLowHpEvent other)
        {
            return IncomingDamage == other.IncomingDamage
                && CurrentHp == other.CurrentHp
                && MaxHp == other.MaxHp
                && IsTelegraphedBossHit == other.IsTelegraphedBossHit;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is IncomingHitWhileLowHpEvent other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = IncomingDamage;
                hash = (hash * 397) ^ CurrentHp;
                hash = (hash * 397) ^ MaxHp;
                hash = (hash * 397) ^ IsTelegraphedBossHit.GetHashCode();
                return hash;
            }
        }

        /// <summary>Checks value equality between two pre-mitigation low-HP payloads.</summary>
        public static bool operator ==(IncomingHitWhileLowHpEvent left, IncomingHitWhileLowHpEvent right) => left.Equals(right);

        /// <summary>Checks value inequality between two pre-mitigation low-HP payloads.</summary>
        public static bool operator !=(IncomingHitWhileLowHpEvent left, IncomingHitWhileLowHpEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnPlayerDiedDetails"/>
    /// when the player's HP reaches zero.
    /// </summary>
    public readonly struct PlayerDiedEvent : IEquatable<PlayerDiedEvent>
    {
        /// <summary>Final player HP at the moment of death (typically <c>0</c>).</summary>
        public readonly int FinalHp;

        /// <summary>Player's maximum HP at the moment of death.</summary>
        public readonly int MaxHp;

        /// <summary>
        /// Creates an immutable player death event payload.
        /// </summary>
        /// <param name="finalHp">Final HP on death.</param>
        /// <param name="maxHp">Maximum HP on death.</param>
        public PlayerDiedEvent(int finalHp, int maxHp)
        {
            FinalHp = finalHp;
            MaxHp = maxHp;
        }

        /// <inheritdoc />
        public bool Equals(PlayerDiedEvent other)
        {
            return FinalHp == other.FinalHp && MaxHp == other.MaxHp;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is PlayerDiedEvent other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                return (FinalHp * 397) ^ MaxHp;
            }
        }

        /// <summary>Checks value equality between two player death payloads.</summary>
        public static bool operator ==(PlayerDiedEvent left, PlayerDiedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality between two player death payloads.</summary>
        public static bool operator !=(PlayerDiedEvent left, PlayerDiedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnXpChanged"/>
    /// whenever player run XP updates from collected or overflow XP gems.
    /// </summary>
    public readonly struct XpChangedEvent : IEquatable<XpChangedEvent>
    {
        /// <summary>Current accumulated XP within the current level.</summary>
        public readonly int CurrentXp;

        /// <summary>Total XP required to advance from <see cref="CurrentLevel"/> to the next level.</summary>
        public readonly int XpToNextLevel;

        /// <summary>Current run level (&gt;= 1).</summary>
        public readonly int CurrentLevel;

        /// <summary>Signed XP change applied on this event.</summary>
        public readonly int DeltaXp;

        /// <summary>Creates an immutable XP change event payload.</summary>
        public XpChangedEvent(int currentXp, int xpToNextLevel, int currentLevel, int deltaXp)
        {
            CurrentXp = currentXp;
            XpToNextLevel = xpToNextLevel;
            CurrentLevel = currentLevel;
            DeltaXp = deltaXp;
        }

        /// <inheritdoc />
        public bool Equals(XpChangedEvent other)
        {
            return CurrentXp == other.CurrentXp
                && XpToNextLevel == other.XpToNextLevel
                && CurrentLevel == other.CurrentLevel
                && DeltaXp == other.DeltaXp;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is XpChangedEvent other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = CurrentXp;
                hash = (hash * 397) ^ XpToNextLevel;
                hash = (hash * 397) ^ CurrentLevel;
                hash = (hash * 397) ^ DeltaXp;
                return hash;
            }
        }

        /// <summary>Checks value equality between two XP change payloads.</summary>
        public static bool operator ==(XpChangedEvent left, XpChangedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality between two XP change payloads.</summary>
        public static bool operator !=(XpChangedEvent left, XpChangedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Lifecycle states of the Last-Breath Surge system (<c>TR-surge-001</c>, <c>ADR-0006</c>).
    /// </summary>
    public enum SurgeState
    {
        /// <summary>Ready to auto-trigger when HP drops below <c>30%</c> MaxHP or an incoming hit strikes at low HP.</summary>
        Ready = 0,

        /// <summary>Currently active <c>5.0s</c> overload window (beginning with a <c>1.5s</c> invulnerability shield).</summary>
        Active = 1,

        /// <summary>Recovering across the post-Surge cooldown duration before returning to <see cref="Ready"/>.</summary>
        Cooldown = 2,

        /// <summary>Locked upon player defeat until <c>ResetRun()</c> restores <see cref="Ready"/>.</summary>
        Locked = 3
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnSurgeStateChanged"/>
    /// whenever the Last-Breath Surge state transitions between <see cref="SurgeState.Ready"/>,
    /// <see cref="SurgeState.Active"/>, <see cref="SurgeState.Cooldown"/>, and <see cref="SurgeState.Locked"/>.
    /// </summary>
    public readonly struct SurgeStateChangedEvent : IEquatable<SurgeStateChangedEvent>
    {
        /// <summary>Surge state immediately prior to this transition.</summary>
        public readonly SurgeState PreviousState;

        /// <summary>Surge state entered on this transition.</summary>
        public readonly SurgeState CurrentState;

        /// <summary>Remaining duration in seconds for the entered state (<c>5.0s</c> for Active, <c>25.0s</c> for Cooldown, <c>0s</c> otherwise).</summary>
        public readonly float RemainingTime;

        /// <summary>
        /// Creates an immutable Surge state transition payload.
        /// </summary>
        /// <param name="previousState">State exited on this transition.</param>
        /// <param name="currentState">State entered on this transition.</param>
        /// <param name="remainingTime">Remaining timer in seconds for <paramref name="currentState"/>.</param>
        public SurgeStateChangedEvent(SurgeState previousState, SurgeState currentState, float remainingTime)
        {
            PreviousState = previousState;
            CurrentState = currentState;
            RemainingTime = remainingTime;
        }

        /// <inheritdoc />
        public bool Equals(SurgeStateChangedEvent other)
        {
            return PreviousState == other.PreviousState
                && CurrentState == other.CurrentState
                && RemainingTime.Equals(other.RemainingTime);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is SurgeStateChangedEvent other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)PreviousState;
                hash = (hash * 397) ^ (int)CurrentState;
                hash = (hash * 397) ^ RemainingTime.GetHashCode();
                return hash;
            }
        }

        /// <summary>Checks value equality between two Surge state change payloads.</summary>
        public static bool operator ==(SurgeStateChangedEvent left, SurgeStateChangedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality between two Surge state change payloads.</summary>
        public static bool operator !=(SurgeStateChangedEvent left, SurgeStateChangedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnBossSpawned"/>
    /// when the 08:00 Boss encounter begins.
    /// </summary>
    public readonly struct BossSpawnedEvent : IEquatable<BossSpawnedEvent>
    {
        /// <summary>Spawned Boss archetype.</summary>
        public readonly EnemyType Type;

        /// <summary>World-space spawn position of the Boss.</summary>
        public readonly Vector2 Position;

        /// <summary>Current HP at spawn.</summary>
        public readonly float CurrentHp;

        /// <summary>Scaled maximum HP at spawn (e.g., <c>6784</c> at <c>8.0m</c>).</summary>
        public readonly float MaxHp;

        /// <summary>Creates an immutable Boss spawn event payload.</summary>
        public BossSpawnedEvent(EnemyType type, Vector2 position, float currentHp, float maxHp)
        {
            Type = type;
            Position = position;
            CurrentHp = currentHp;
            MaxHp = maxHp;
        }

        /// <inheritdoc />
        public bool Equals(BossSpawnedEvent other)
        {
            return Type == other.Type
                && Position.Equals(other.Position)
                && CurrentHp.Equals(other.CurrentHp)
                && MaxHp.Equals(other.MaxHp);
        }

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is BossSpawnedEvent other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Type;
                hash = (hash * 397) ^ Position.GetHashCode();
                hash = (hash * 397) ^ CurrentHp.GetHashCode();
                hash = (hash * 397) ^ MaxHp.GetHashCode();
                return hash;
            }
        }

        /// <summary>Checks value equality.</summary>
        public static bool operator ==(BossSpawnedEvent left, BossSpawnedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality.</summary>
        public static bool operator !=(BossSpawnedEvent left, BossSpawnedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnBossHpChanged"/>
    /// when Boss HP changes during combat.
    /// </summary>
    public readonly struct BossHpChangedEvent : IEquatable<BossHpChangedEvent>
    {
        /// <summary>Remaining Boss HP.</summary>
        public readonly float CurrentHp;

        /// <summary>Boss maximum HP.</summary>
        public readonly float MaxHp;

        /// <summary>Creates an immutable Boss HP change payload.</summary>
        public BossHpChangedEvent(float currentHp, float maxHp)
        {
            CurrentHp = currentHp;
            MaxHp = maxHp;
        }

        /// <inheritdoc />
        public bool Equals(BossHpChangedEvent other)
        {
            return CurrentHp.Equals(other.CurrentHp) && MaxHp.Equals(other.MaxHp);
        }

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is BossHpChangedEvent other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                return (CurrentHp.GetHashCode() * 397) ^ MaxHp.GetHashCode();
            }
        }

        /// <summary>Checks value equality.</summary>
        public static bool operator ==(BossHpChangedEvent left, BossHpChangedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality.</summary>
        public static bool operator !=(BossHpChangedEvent left, BossHpChangedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnWaveClockUpdated"/>
    /// when run survival elapsed time advances.
    /// </summary>
    public readonly struct WaveClockUpdatedEvent : IEquatable<WaveClockUpdatedEvent>
    {
        /// <summary>Elapsed active combat time in seconds.</summary>
        public readonly float ElapsedSeconds;

        /// <summary>Target survival duration in seconds (<c>480s</c>).</summary>
        public readonly float TargetSeconds;

        /// <summary>Creates an immutable wave clock update payload.</summary>
        public WaveClockUpdatedEvent(float elapsedSeconds, float targetSeconds)
        {
            ElapsedSeconds = elapsedSeconds;
            TargetSeconds = targetSeconds;
        }

        /// <inheritdoc />
        public bool Equals(WaveClockUpdatedEvent other)
        {
            return ElapsedSeconds.Equals(other.ElapsedSeconds)
                && TargetSeconds.Equals(other.TargetSeconds);
        }

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is WaveClockUpdatedEvent other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                return (ElapsedSeconds.GetHashCode() * 397) ^ TargetSeconds.GetHashCode();
            }
        }

        /// <summary>Checks value equality.</summary>
        public static bool operator ==(WaveClockUpdatedEvent left, WaveClockUpdatedEvent right) => left.Equals(right);

        /// <summary>Checks value inequality.</summary>
        public static bool operator !=(WaveClockUpdatedEvent left, WaveClockUpdatedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation value payload emitted via <see cref="GameEventBus.OnBossTelegraphChanged"/>
    /// whenever the Boss <c>1.0s [!]}</c> telegraph AoE starts, updates progress, or resolves.
    /// </summary>
    public readonly struct BossTelegraphStateEvent : IEquatable<BossTelegraphStateEvent>
    {
        /// <summary>Whether the Boss AoE telegraph ring is currently active.</summary>
        public readonly bool IsActive;

        /// <summary>Normalized windup progress (<c>[0, 1]</c>) frozen cleanly when <c>Time.timeScale == 0</c>.</summary>
        public readonly float Progress01;

        /// <summary>World-space center of the Boss AoE telegraph zone.</summary>
        public readonly Vector2 Center;

        /// <summary>World-space blast radius of the telegraphed strike.</summary>
        public readonly float Radius;

        /// <summary>Creates an immutable Boss telegraph state payload.</summary>
        public BossTelegraphStateEvent(bool isActive, float progress01, Vector2 center, float radius)
        {
            IsActive = isActive;
            Progress01 = progress01;
            Center = center;
            Radius = radius;
        }

        /// <inheritdoc />
        public bool Equals(BossTelegraphStateEvent other)
        {
            return IsActive == other.IsActive
                && Progress01.Equals(other.Progress01)
                && Center.Equals(other.Center)
                && Radius.Equals(other.Radius);
        }

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is BossTelegraphStateEvent other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = IsActive ? 1 : 0;
                hash = (hash * 397) ^ Progress01.GetHashCode();
                hash = (hash * 397) ^ Center.GetHashCode();
                hash = (hash * 397) ^ Radius.GetHashCode();
                return hash;
            }
        }

        /// <summary>Checks value equality.</summary>
        public static bool operator ==(BossTelegraphStateEvent left, BossTelegraphStateEvent right) => left.Equals(right);

        /// <summary>Checks value inequality.</summary>
        public static bool operator !=(BossTelegraphStateEvent left, BossTelegraphStateEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation payload emitted via <see cref="GameEventBus.OnShadowHazardChanged"/>
    /// for anti-camping Cursed Shadow Zone warnings beneath the player.
    /// </summary>
    public readonly struct ShadowHazardStateEvent : IEquatable<ShadowHazardStateEvent>
    {
        public readonly bool IsActive;
        public readonly float Progress01;
        public readonly Vector2 Center;
        public readonly float Radius;

        public ShadowHazardStateEvent(bool isActive, float progress01, Vector2 center, float radius)
        {
            IsActive = isActive;
            Progress01 = progress01;
            Center = center;
            Radius = radius;
        }

        public bool Equals(ShadowHazardStateEvent other)
        {
            return IsActive == other.IsActive
                && Progress01.Equals(other.Progress01)
                && Center.Equals(other.Center)
                && Radius.Equals(other.Radius);
        }

        public override bool Equals(object obj) => obj is ShadowHazardStateEvent other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = IsActive ? 1 : 0;
                hash = (hash * 397) ^ Progress01.GetHashCode();
                hash = (hash * 397) ^ Center.GetHashCode();
                hash = (hash * 397) ^ Radius.GetHashCode();
                return hash;
            }
        }

        public static bool operator ==(ShadowHazardStateEvent left, ShadowHazardStateEvent right) => left.Equals(right);
        public static bool operator !=(ShadowHazardStateEvent left, ShadowHazardStateEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation payload emitted via <see cref="GameEventBus.OnPaceTierChanged"/>
    /// whenever the run escalates to a new difficulty Pace Tier.
    /// </summary>
    public readonly struct PaceTierChangedEvent : IEquatable<PaceTierChangedEvent>
    {
        public readonly int Tier;
        public readonly string TierTitle;
        public readonly float ElapsedSeconds;
        public readonly int PlayerLevel;

        public PaceTierChangedEvent(int tier, string tierTitle, float elapsedSeconds, int playerLevel)
        {
            Tier = tier;
            TierTitle = tierTitle ?? string.Empty;
            ElapsedSeconds = elapsedSeconds;
            PlayerLevel = playerLevel;
        }

        public bool Equals(PaceTierChangedEvent other)
        {
            return Tier == other.Tier
                && string.Equals(TierTitle, other.TierTitle, StringComparison.Ordinal)
                && ElapsedSeconds.Equals(other.ElapsedSeconds)
                && PlayerLevel == other.PlayerLevel;
        }

        public override bool Equals(object obj) => obj is PaceTierChangedEvent other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Tier;
                hash = (hash * 397) ^ (TierTitle != null ? TierTitle.GetHashCode() : 0);
                hash = (hash * 397) ^ ElapsedSeconds.GetHashCode();
                hash = (hash * 397) ^ PlayerLevel;
                return hash;
            }
        }

        public static bool operator ==(PaceTierChangedEvent left, PaceTierChangedEvent right) => left.Equals(right);
        public static bool operator !=(PaceTierChangedEvent left, PaceTierChangedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation payload emitted via <see cref="GameEventBus.OnBossPhaseChanged"/>
    /// when the Boss shifts into Phase 2 (<c>&lt;= 50%</c> HP).
    /// </summary>
    public readonly struct BossPhaseChangedEvent : IEquatable<BossPhaseChangedEvent>
    {
        public readonly int Phase;
        public readonly float CurrentHp;
        public readonly float MaxHp;

        public BossPhaseChangedEvent(int phase, float currentHp, float maxHp)
        {
            Phase = phase;
            CurrentHp = currentHp;
            MaxHp = maxHp;
        }

        public bool Equals(BossPhaseChangedEvent other)
        {
            return Phase == other.Phase
                && CurrentHp.Equals(other.CurrentHp)
                && MaxHp.Equals(other.MaxHp);
        }

        public override bool Equals(object obj) => obj is BossPhaseChangedEvent other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Phase;
                hash = (hash * 397) ^ CurrentHp.GetHashCode();
                hash = (hash * 397) ^ MaxHp.GetHashCode();
                return hash;
            }
        }

        public static bool operator ==(BossPhaseChangedEvent left, BossPhaseChangedEvent right) => left.Equals(right);
        public static bool operator !=(BossPhaseChangedEvent left, BossPhaseChangedEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation payload emitted via <see cref="GameEventBus.OnBossDialogue"/>
    /// to show the final Boss's dialogue toast below the top EXP bar.
    /// </summary>
    public readonly struct BossDialogueEvent : IEquatable<BossDialogueEvent>
    {
        public readonly string Speaker;
        public readonly string Line;
        public readonly float DurationSeconds;
        public readonly bool IsPhase2Enraged;

        public BossDialogueEvent(string speaker, string line, float durationSeconds, bool isPhase2Enraged)
        {
            Speaker = speaker ?? string.Empty;
            Line = line ?? string.Empty;
            DurationSeconds = durationSeconds;
            IsPhase2Enraged = isPhase2Enraged;
        }

        public bool Equals(BossDialogueEvent other)
        {
            return string.Equals(Speaker, other.Speaker, StringComparison.Ordinal)
                && string.Equals(Line, other.Line, StringComparison.Ordinal)
                && DurationSeconds.Equals(other.DurationSeconds)
                && IsPhase2Enraged == other.IsPhase2Enraged;
        }

        public override bool Equals(object obj) => obj is BossDialogueEvent other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Speaker != null ? Speaker.GetHashCode() : 0;
                hash = (hash * 397) ^ (Line != null ? Line.GetHashCode() : 0);
                hash = (hash * 397) ^ DurationSeconds.GetHashCode();
                hash = (hash * 397) ^ (IsPhase2Enraged ? 1 : 0);
                return hash;
            }
        }

        public static bool operator ==(BossDialogueEvent left, BossDialogueEvent right) => left.Equals(right);
        public static bool operator !=(BossDialogueEvent left, BossDialogueEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation payload emitted via <see cref="GameEventBus.OnWeaponFired"/>
    /// whenever an auto-weapon fires a projectile or radial pulse (<c>lantern_bolt</c>,
    /// <c>reaper_scythe</c>, <c>ember_nova</c>).
    /// </summary>
    public readonly struct WeaponFiredEvent : IEquatable<WeaponFiredEvent>
    {
        public readonly string WeaponId;
        public readonly bool IsSynergyEmpowered;

        public WeaponFiredEvent(string weaponId, bool isSynergyEmpowered)
        {
            WeaponId = weaponId ?? string.Empty;
            IsSynergyEmpowered = isSynergyEmpowered;
        }

        public bool Equals(WeaponFiredEvent other)
        {
            return string.Equals(WeaponId, other.WeaponId, StringComparison.Ordinal)
                && IsSynergyEmpowered == other.IsSynergyEmpowered;
        }

        public override bool Equals(object obj) => obj is WeaponFiredEvent other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((WeaponId != null ? WeaponId.GetHashCode() : 0) * 397) ^ (IsSynergyEmpowered ? 1 : 0);
            }
        }

        public static bool operator ==(WeaponFiredEvent left, WeaponFiredEvent right) => left.Equals(right);
        public static bool operator !=(WeaponFiredEvent left, WeaponFiredEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// Zero-allocation static event bus decoupling Foundation/Core/Feature systems.
    /// All static delegates are deterministically cleared on
    /// <see cref="RuntimeInitializeLoadType.SubsystemRegistration"/> so Unity 6.6 skipped
    /// Domain Reload Play Mode sessions never retain stale listeners.
    /// </summary>
    /// <example>
    /// <code>
    /// GameEventBus.OnEnemyKilled += HandleEnemyKilled;
    /// GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Bat, Vector2.zero, 2));
    /// GameEventBus.OnEnemyKilled -= HandleEnemyKilled;
    /// </code>
    /// </example>
    public static class GameEventBus
    {
        /// <summary>Raised when a live enemy is defeated during combat.</summary>
        public static event Action<EnemyKilledEvent> OnEnemyKilled;

        /// <summary>Raised by <c>RunLifecycleController</c> after pools and run state reset for a new/restarted run.</summary>
        public static event Action OnRunReset;

        /// <summary>Raised when player HP reaches zero.</summary>
        public static event Action OnPlayerDied;

        /// <summary>Raised with final/max HP payload when player HP reaches zero.</summary>
        public static event Action<PlayerDiedEvent> OnPlayerDiedDetails;

        /// <summary>Raised whenever player current or maximum HP changes.</summary>
        public static event Action<HpChangedEvent> OnHpChanged;

        /// <summary>Raised whenever player absorption shield changes.</summary>
        public static event Action<ShieldChangedEvent> OnShieldChanged;

        /// <summary>Raised after an incoming player hit resolves through shield and HP.</summary>
        public static event Action<PlayerDamagedEvent> OnPlayerDamaged;

        /// <summary>Raised when a surviving player finishes a hit below the <c>30%</c> MaxHP threshold.</summary>
        public static event Action<LowHpThresholdReachedEvent> OnLowHpThresholdReached;

        /// <summary>Raised pre-mitigation when an incoming hit strikes a player already below <c>30%</c> MaxHP.</summary>
        public static event Action<IncomingHitWhileLowHpEvent> OnIncomingHitWhileLowHp;

        /// <summary>Raised whenever player run XP changes.</summary>
        public static event Action<XpChangedEvent> OnXpChanged;

        /// <summary>Raised whenever Last-Breath Surge transitions between Ready, Active, Cooldown, and Locked.</summary>
        public static event Action<SurgeStateChangedEvent> OnSurgeStateChanged;

        /// <summary>Raised whenever equipped weapons, passives, or upgrade levels change.</summary>
        public static event Action OnLoadoutChanged;

        /// <summary>Raised when the <c>08:00</c> Boss encounter spawns.</summary>
        public static event Action<BossSpawnedEvent> OnBossSpawned;

        /// <summary>Raised whenever the active Boss HP updates.</summary>
        public static event Action<BossHpChangedEvent> OnBossHpChanged;

        /// <summary>Raised when survival elapsed clock time changes.</summary>
        public static event Action<WaveClockUpdatedEvent> OnWaveClockUpdated;

        /// <summary>Raised once when MVP survival reaches <c>08:00</c> or Boss Lord of Shadows is defeated.</summary>
        public static event Action OnVictoryTriggered;

        /// <summary>Raised whenever Boss <c>1.0s [!]</c> telegraph AoE state starts, progresses, or resolves.</summary>
        public static event Action<BossTelegraphStateEvent> OnBossTelegraphChanged;

        /// <summary>Raised when an anti-camping Shadow Hazard <c>[!]</c> strike starts, progresses, or resolves.</summary>
        public static event Action<ShadowHazardStateEvent> OnShadowHazardChanged;

        /// <summary>Raised when the run escalates to a new Pace Tier.</summary>
        public static event Action<PaceTierChangedEvent> OnPaceTierChanged;

        /// <summary>Raised when the Boss enters Phase 2 (<c>&lt;= 50%</c> HP).</summary>
        public static event Action<BossPhaseChangedEvent> OnBossPhaseChanged;

        /// <summary>Raised to display a Boss dialogue line beneath the EXP strip.</summary>
        public static event Action<BossDialogueEvent> OnBossDialogue;

        /// <summary>Raised whenever an auto-weapon fires a projectile or radial pulse.</summary>
        public static event Action<WeaponFiredEvent> OnWeaponFired;

        /// <summary>
        /// Dispatches an <see cref="EnemyKilledEvent"/> to all active subscribers without heap allocation.
        /// </summary>
        /// <param name="killedEvent">Immutable kill event payload.</param>
        public static void RaiseEnemyKilled(EnemyKilledEvent killedEvent)
        {
            OnEnemyKilled?.Invoke(killedEvent);
        }

        /// <summary>
        /// Dispatches <see cref="OnRunReset"/> to all active subscribers without heap allocation.
        /// </summary>
        public static void RaiseRunReset()
        {
            OnRunReset?.Invoke();
        }

        /// <summary>
        /// Dispatches <see cref="OnPlayerDied"/> and <see cref="OnPlayerDiedDetails"/> without heap allocation.
        /// </summary>
        public static void RaisePlayerDied()
        {
            OnPlayerDied?.Invoke();
            OnPlayerDiedDetails?.Invoke(new PlayerDiedEvent(0, 0));
        }

        /// <summary>
        /// Dispatches <see cref="OnPlayerDied"/> and <see cref="OnPlayerDiedDetails"/> with explicit final and max HP.
        /// </summary>
        /// <param name="finalHp">Final player HP at death.</param>
        /// <param name="maxHp">Player maximum HP at death.</param>
        public static void RaisePlayerDied(int finalHp, int maxHp)
        {
            OnPlayerDied?.Invoke();
            OnPlayerDiedDetails?.Invoke(new PlayerDiedEvent(finalHp, maxHp));
        }

        /// <summary>
        /// Dispatches <see cref="OnPlayerDied"/> and <see cref="OnPlayerDiedDetails"/> with a prebuilt payload.
        /// </summary>
        /// <param name="diedEvent">Immutable player death payload.</param>
        public static void RaisePlayerDied(PlayerDiedEvent diedEvent)
        {
            OnPlayerDied?.Invoke();
            OnPlayerDiedDetails?.Invoke(diedEvent);
        }

        /// <summary>
        /// Dispatches <see cref="OnHpChanged"/> to all active subscribers without heap allocation.
        /// </summary>
        /// <param name="hpChangedEvent">Immutable HP change payload.</param>
        public static void RaiseHpChanged(HpChangedEvent hpChangedEvent)
        {
            OnHpChanged?.Invoke(hpChangedEvent);
        }

        /// <summary>
        /// Dispatches <see cref="OnShieldChanged"/> to all active subscribers without heap allocation.
        /// </summary>
        /// <param name="shieldChangedEvent">Immutable shield change payload.</param>
        public static void RaiseShieldChanged(ShieldChangedEvent shieldChangedEvent)
        {
            OnShieldChanged?.Invoke(shieldChangedEvent);
        }

        /// <summary>
        /// Dispatches <see cref="OnPlayerDamaged"/> to all active subscribers without heap allocation.
        /// </summary>
        /// <param name="playerDamagedEvent">Immutable player damaged payload.</param>
        public static void RaisePlayerDamaged(PlayerDamagedEvent playerDamagedEvent)
        {
            OnPlayerDamaged?.Invoke(playerDamagedEvent);
        }

        /// <summary>
        /// Dispatches <see cref="OnLowHpThresholdReached"/> to all active subscribers without heap allocation.
        /// </summary>
        /// <param name="lowHpEvent">Immutable low-HP threshold payload.</param>
        public static void RaiseLowHpThresholdReached(LowHpThresholdReachedEvent lowHpEvent)
        {
            OnLowHpThresholdReached?.Invoke(lowHpEvent);
        }

        /// <summary>
        /// Dispatches <see cref="OnIncomingHitWhileLowHp"/> to all active subscribers without heap allocation.
        /// </summary>
        /// <param name="incomingHitEvent">Immutable pre-mitigation low-HP warning payload.</param>
        public static void RaiseIncomingHitWhileLowHp(IncomingHitWhileLowHpEvent incomingHitEvent)
        {
            OnIncomingHitWhileLowHp?.Invoke(incomingHitEvent);
        }

        /// <summary>
        /// Dispatches <see cref="OnXpChanged"/> to all active subscribers without heap allocation.
        /// </summary>
        /// <param name="xpChangedEvent">Immutable XP change payload.</param>
        public static void RaiseXpChanged(XpChangedEvent xpChangedEvent)
        {
            OnXpChanged?.Invoke(xpChangedEvent);
        }

        /// <summary>
        /// Dispatches <see cref="OnSurgeStateChanged"/> to all active subscribers without heap allocation.
        /// </summary>
        /// <param name="stateChangedEvent">Immutable Surge state transition payload.</param>
        public static void RaiseSurgeStateChanged(SurgeStateChangedEvent stateChangedEvent)
        {
            OnSurgeStateChanged?.Invoke(stateChangedEvent);
        }

        /// <summary>
        /// Dispatches <see cref="OnLoadoutChanged"/> to all active subscribers without heap allocation.
        /// </summary>
        public static void RaiseLoadoutChanged()
        {
            OnLoadoutChanged?.Invoke();
        }

        /// <summary>Dispatches <see cref="OnBossSpawned"/> without heap allocation.</summary>
        public static void RaiseBossSpawned(BossSpawnedEvent bossSpawnedEvent)
        {
            OnBossSpawned?.Invoke(bossSpawnedEvent);
        }

        /// <summary>Dispatches <see cref="OnBossHpChanged"/> without heap allocation.</summary>
        public static void RaiseBossHpChanged(BossHpChangedEvent bossHpChangedEvent)
        {
            OnBossHpChanged?.Invoke(bossHpChangedEvent);
        }

        /// <summary>Dispatches <see cref="OnWaveClockUpdated"/> without heap allocation.</summary>
        public static void RaiseWaveClockUpdated(WaveClockUpdatedEvent waveClockUpdatedEvent)
        {
            OnWaveClockUpdated?.Invoke(waveClockUpdatedEvent);
        }

        /// <summary>Dispatches <see cref="OnVictoryTriggered"/> without heap allocation.</summary>
        public static void RaiseVictoryTriggered()
        {
            OnVictoryTriggered?.Invoke();
        }

        /// <summary>Dispatches <see cref="OnBossTelegraphChanged"/> without heap allocation.</summary>
        public static void RaiseBossTelegraphChanged(BossTelegraphStateEvent telegraphEvent)
        {
            OnBossTelegraphChanged?.Invoke(telegraphEvent);
        }

        /// <summary>Dispatches <see cref="OnShadowHazardChanged"/> without heap allocation.</summary>
        public static void RaiseShadowHazardChanged(ShadowHazardStateEvent hazardEvent)
        {
            OnShadowHazardChanged?.Invoke(hazardEvent);
        }

        /// <summary>Dispatches <see cref="OnPaceTierChanged"/> without heap allocation.</summary>
        public static void RaisePaceTierChanged(PaceTierChangedEvent paceEvent)
        {
            OnPaceTierChanged?.Invoke(paceEvent);
        }

        /// <summary>Dispatches <see cref="OnBossPhaseChanged"/> without heap allocation.</summary>
        public static void RaiseBossPhaseChanged(BossPhaseChangedEvent phaseEvent)
        {
            OnBossPhaseChanged?.Invoke(phaseEvent);
        }

        /// <summary>Dispatches <see cref="OnBossDialogue"/> without heap allocation.</summary>
        public static void RaiseBossDialogue(BossDialogueEvent dialogueEvent)
        {
            OnBossDialogue?.Invoke(dialogueEvent);
        }

        /// <summary>Dispatches <see cref="OnWeaponFired"/> without heap allocation.</summary>
        public static void RaiseWeaponFired(WeaponFiredEvent weaponFiredEvent)
        {
            OnWeaponFired?.Invoke(weaponFiredEvent);
        }

        /// <summary>
        /// Alias for <see cref="ResetStaticState"/> that clears all static event delegate chains.
        /// </summary>
        public static void ClearAllListeners()
        {
            ResetStaticState();
        }

        /// <summary>
        /// Clears all static event delegate chains so no listeners leak across skipped Domain Reload
        /// Play Mode restarts or isolated unit tests.
        /// </summary>
        public static void ResetStaticState()
        {
            OnEnemyKilled = null;
            OnRunReset = null;
            OnPlayerDied = null;
            OnPlayerDiedDetails = null;
            OnHpChanged = null;
            OnShieldChanged = null;
            OnPlayerDamaged = null;
            OnLowHpThresholdReached = null;
            OnIncomingHitWhileLowHp = null;
            OnXpChanged = null;
            OnSurgeStateChanged = null;
            OnLoadoutChanged = null;
            OnBossSpawned = null;
            OnBossHpChanged = null;
            OnWaveClockUpdated = null;
            OnVictoryTriggered = null;
            OnBossTelegraphChanged = null;
            OnShadowHazardChanged = null;
            OnPaceTierChanged = null;
            OnBossPhaseChanged = null;
            OnBossDialogue = null;
            OnWeaponFired = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void OnSubsystemRegistration()
        {
            ResetStaticState();
        }
    }
}
