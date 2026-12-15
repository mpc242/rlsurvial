using System;

namespace LastSpark.Presentation.Audio
{
    /// <summary>
    /// Audio sound effect cue identifiers for Last Spark MVP &amp; Vertical Slice (<c>ADR-0005</c>).
    /// </summary>
    public enum SfxCueId
    {
        None = 0,
        UiClick = 1,
        PlayerHit = 2,
        SurgeActivated = 3,
        XpGemCollect = 4,
        DraftOpen = 5,
        EliteWarning = 6,
        BossWarning = 7,
        VictoryFanfare = 8,
        DefeatSting = 9,
        BossDialogueNormal = 10,
        BossDialoguePhase2 = 11,
        WeaponShoot = 12,
        EmberNovaCast = 13
    }

    /// <summary>
    /// Interface-isolated WebGL-safe audio contract (<c>Story 8-1</c>, <c>TR-ui-002</c>, <c>ADR-0005</c>).
    /// Controls mute state via <see cref="SetAudioMuted"/> and AudioContext unlock cleanly without
    /// <c>AudioSettings.Reset</c> or <c>AudioMixer</c> DSP graphs.
    /// </summary>
    public interface IAudioService
    {
        /// <summary>Whether audio output is currently muted.</summary>
        bool IsMuted { get; }

        /// <summary>Whether browser WebAudio has been unlocked by a player interaction.</summary>
        bool IsAudioUnlocked { get; }

        /// <summary>Raised whenever <see cref="IsMuted"/> changes.</summary>
        event Action<bool> OnMuteChanged;

        /// <summary>
        /// Sets audio mute state cleanly (<c>AudioListener.volume</c> 0 vs 1 when active in Unity).
        /// Never invokes <c>AudioSettings.Reset</c>.
        /// </summary>
        void SetAudioMuted(bool muted);

        /// <summary>Toggles between muted and unmuted states.</summary>
        void ToggleMute();

        /// <summary>Unlocks WebGL WebAudio on Play click or first user gesture.</summary>
        void UnlockAudioContext();

        /// <summary>Plays a 2D pooled SFX cue when unmuted and unlocked.</summary>
        void PlaySfx(SfxCueId cue, float pitchVariance = 0f);

        /// <summary>Resets transient cue playback counters across runs while respecting mute preference.</summary>
        void ResetAudioState();
    }
}
