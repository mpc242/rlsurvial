using System;
using UnityEngine;

namespace LastSpark.Presentation.Audio
{
    /// <summary>
    /// Deterministic, WebGL-safe <see cref="IAudioService"/> implementation controlling global mute
    /// via <see cref="AudioListener.volume"/> and tracking SFX/AudioContext state cleanly without
    /// <c>AudioSettings.Reset</c>, <c>AudioSource.PlayClipAtPoint</c>, or mutable statics
    /// (<c>Story 8-1</c>, <c>TR-ui-002</c>, <c>ADR-0005</c>).
    /// </summary>
    public sealed class AudioMuteService : IAudioService
    {
        /// <summary>Default PlayerPrefs key storing persisted mute toggle across browser sessions.</summary>
        public const string MutePrefsKey = "LastSpark.AudioMuted";

        private readonly bool applyToAudioListener;
        private readonly bool persistToPlayerPrefs;

        private bool isMuted;
        private bool isAudioUnlocked;
        private int playSfxCount;
        private SfxCueId lastPlayedCue;

        /// <inheritdoc />
        public bool IsMuted => isMuted;

        /// <inheritdoc />
        public bool IsAudioUnlocked => isAudioUnlocked;

        /// <summary>Count of SFX cues accepted while unmuted (helpful for headless verification).</summary>
        public int PlaySfxCount => playSfxCount;

        /// <summary>Most recently played SFX cue while unmuted.</summary>
        public SfxCueId LastPlayedCue => lastPlayedCue;

        /// <inheritdoc />
        public event Action<bool> OnMuteChanged;

        /// <summary>
        /// Creates a new audio mute controller instance.
        /// </summary>
        /// <param name="applyToAudioListener">When true, mirrors mute state into <see cref="AudioListener.volume"/>.</param>
        /// <param name="persistToPlayerPrefs">When true, saves/loads <see cref="MutePrefsKey"/> in PlayerPrefs.</param>
        public AudioMuteService(bool applyToAudioListener = true, bool persistToPlayerPrefs = false)
        {
            this.applyToAudioListener = applyToAudioListener;
            this.persistToPlayerPrefs = persistToPlayerPrefs;

            if (persistToPlayerPrefs && PlayerPrefs.HasKey(MutePrefsKey))
            {
                isMuted = PlayerPrefs.GetInt(MutePrefsKey, 0) != 0;
            }

            ApplyListenerVolume();
        }

        /// <inheritdoc />
        public void SetAudioMuted(bool muted)
        {
            bool changed = isMuted != muted;
            isMuted = muted;

            if (persistToPlayerPrefs)
            {
                PlayerPrefs.SetInt(MutePrefsKey, isMuted ? 1 : 0);
            }

            ApplyListenerVolume();

            if (changed)
            {
                OnMuteChanged?.Invoke(isMuted);
            }
        }

        /// <inheritdoc />
        public void ToggleMute()
        {
            SetAudioMuted(!isMuted);
        }

        /// <inheritdoc />
        public void UnlockAudioContext()
        {
            isAudioUnlocked = true;
            ApplyListenerVolume();
        }

        /// <inheritdoc />
        public void PlaySfx(SfxCueId cue, float pitchVariance = 0f)
        {
            if (cue == SfxCueId.None || isMuted)
            {
                return;
            }

            lastPlayedCue = cue;
            playSfxCount++;
        }

        /// <inheritdoc />
        public void ResetAudioState()
        {
            playSfxCount = 0;
            lastPlayedCue = SfxCueId.None;
            ApplyListenerVolume();
        }

        private void ApplyListenerVolume()
        {
            if (!applyToAudioListener)
            {
                return;
            }

            AudioListener.volume = isMuted ? 0f : 1f;
        }
    }
}
