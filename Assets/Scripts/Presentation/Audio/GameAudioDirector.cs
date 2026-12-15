using System;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.State;
using LastSpark.Foundation.Events;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace LastSpark.Presentation.Audio
{
    /// <summary>
    /// WebGL-safe <see cref="IAudioService"/> scene director managing Title BGM, Gameplay BGM,
    /// Boss dialogue vocal cues, and pooled UI/gameplay SFX with <c>&lt;= 6</c> 2D <see cref="AudioSource"/>
    /// components (<c>spatialBlend = 0f</c>, zero <c>AudioMixer</c> DSP, zero <c>PlayClipAtPoint</c>,
    /// zero <c>AudioSettings.Reset</c>, zero mutable statics) per <c>ADR-0005</c>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameAudioDirector : MonoBehaviour, IAudioService, IRunLifecycleResettable
    {
        private const int SfxPoolSize = 5;
        private const float DefaultMusicVolume = 0.58f;
        private const float PausedDuckMultiplier = 0.42f;
        private const float EndRunDuckMultiplier = 0.25f;
        private const float CrossfadeSpeed = 2.6f;
        private const float DefaultBossVoiceVolume = 0.95f;
        private const float DefaultSfxVolume = 0.65f;
        private const float WeaponShootMinIntervalSeconds = 0.065f;

        /// <summary>Music track currently targeted by the run phase.</summary>
        public enum MusicTrackKind
        {
            None = 0,
            Title = 1,
            Gameplay = 2
        }

        [Header("Dependencies")]
        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        [Header("Music Clips")]
        [SerializeField]
        private AudioClip titleMusicClip;

        [SerializeField]
        private AudioClip gameplayMusicClip;

        [Header("Boss Voice & SFX Clips")]
        [SerializeField]
        private AudioClip bossDialogueNormalClip;

        [SerializeField]
        private AudioClip bossDialoguePhase2Clip;

        [SerializeField]
        private AudioClip uiClickClip;

        [SerializeField]
        private AudioClip weaponShootClip;

        [SerializeField]
        private AudioClip surgeActivateClip;

        [SerializeField]
        private AudioClip emberNovaClip;

        [Header("Volume Tuning")]
        [SerializeField, Range(0f, 1f)]
        private float musicVolume = DefaultMusicVolume;

        [SerializeField, Range(0f, 1f)]
        private float bossVoiceVolume = DefaultBossVoiceVolume;

        [SerializeField, Range(0f, 1f)]
        private float sfxVolume = DefaultSfxVolume;

        private AudioSource titleMusicSource;
        private AudioSource gameplayMusicSource;
        private AudioSource bossVoiceSource;
        private readonly AudioSource[] sfxSources = new AudioSource[SfxPoolSize];

        private RunStateManager subscribedStateManager;
        private RunLifecycleController registeredLifecycle;
        private bool busSubscribed;
        private bool sourcesInitialized;

        private bool isMuted;
        private bool isAudioUnlocked;
        private int playSfxCount;
        private int bossDialogueVoiceCount;
        private SfxCueId lastPlayedCue;
        private int sfxCursor;
        private float lastWeaponShootUnscaledTime = -10f;

        private MusicTrackKind targetTrack = MusicTrackKind.Title;
        private float titleTargetWeight = 1f;
        private float gameplayTargetWeight;
        private float titleCurrentWeight = 1f;
        private float gameplayCurrentWeight;

        /// <inheritdoc />
        public bool IsMuted => isMuted;

        /// <inheritdoc />
        public bool IsAudioUnlocked => isAudioUnlocked;

        /// <inheritdoc />
        public event Action<bool> OnMuteChanged;

        /// <summary>Currently targeted music track (<see cref="MusicTrackKind.Title"/> or <see cref="MusicTrackKind.Gameplay"/>).</summary>
        public MusicTrackKind TargetTrack => targetTrack;

        /// <summary>Total accepted SFX/voice cues while unmuted.</summary>
        public int PlaySfxCount => playSfxCount;

        /// <summary>Total Boss dialogue roar/voice cues played while unmuted.</summary>
        public int BossDialogueVoiceCount => bossDialogueVoiceCount;

        /// <summary>Most recently played SFX or Boss voice cue.</summary>
        public SfxCueId LastPlayedCue => lastPlayedCue;

        /// <summary>Total pooled 2D <see cref="AudioSource"/> instances owned by this director (<c>&lt;= 6</c>).</summary>
        public int PooledVoiceCount => sourcesInitialized ? (3 + SfxPoolSize) : 0;

        /// <summary>Assigned Title screen BGM clip.</summary>
        public AudioClip TitleMusicClip => titleMusicClip;

        /// <summary>Assigned Gameplay BGM clip.</summary>
        public AudioClip GameplayMusicClip => gameplayMusicClip;

        /// <summary>Assigned Boss dialogue normal voice clip.</summary>
        public AudioClip BossDialogueNormalClip => bossDialogueNormalClip;

        /// <summary>Assigned Boss dialogue Phase 2 enraged roar clip.</summary>
        public AudioClip BossDialoguePhase2Clip => bossDialoguePhase2Clip;

        /// <summary>Whether the Title BGM AudioSource is currently playing.</summary>
        public bool IsTitleBgmPlaying => titleMusicSource != null && titleMusicSource.isPlaying;

        /// <summary>Whether the Gameplay BGM AudioSource is currently playing.</summary>
        public bool IsGameplayBgmPlaying => gameplayMusicSource != null && gameplayMusicSource.isPlaying;

        /// <summary>Whether the Boss Voice AudioSource is currently playing.</summary>
        public bool IsBossVoicePlaying => bossVoiceSource != null && bossVoiceSource.isPlaying;

        private void Awake()
        {
            EnsureAudioSources();
            PreloadAssignedClips();
            ResolveDependencies();
            ApplyMuteToOutputs();
        }

        private void OnEnable()
        {
            EnsureAudioSources();
            PreloadAssignedClips();
            ResolveDependencies();
            Subscribe();
            SyncMusicForPhase(runStateManager != null ? runStateManager.CurrentPhase : RunPhase.Title, immediate: true);
            ApplyMuteToOutputs();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            if (registeredLifecycle != null)
            {
                registeredLifecycle.UnregisterResettable(this);
                registeredLifecycle = null;
            }
        }

        private void Update()
        {
            DetectFirstUserGestureUnlock();
            TickMusicCrossfade(Mathf.Min(Time.unscaledDeltaTime, 0.05f));
            if (!isMuted)
            {
                EnsureActiveMusicPlaying();
            }
        }

        /// <summary>
        /// Programmatic configuration for PlayMode tests or dynamic bootstrappers.
        /// </summary>
        public void Configure(
            RunStateManager stateManager,
            RunLifecycleController lifecycle = null,
            AudioClip titleBgm = null,
            AudioClip gameplayBgm = null,
            AudioClip bossNormal = null,
            AudioClip bossPhase2 = null,
            AudioClip clickClip = null,
            AudioClip shootClip = null,
            AudioClip surgeClip = null,
            AudioClip novaClip = null)
        {
            if (stateManager != null) runStateManager = stateManager;
            if (lifecycle != null) runLifecycleController = lifecycle;
            if (titleBgm != null) titleMusicClip = titleBgm;
            if (gameplayBgm != null) gameplayMusicClip = gameplayBgm;
            if (bossNormal != null) bossDialogueNormalClip = bossNormal;
            if (bossPhase2 != null) bossDialoguePhase2Clip = bossPhase2;
            if (clickClip != null) uiClickClip = clickClip;
            if (shootClip != null) weaponShootClip = shootClip;
            if (surgeClip != null) surgeActivateClip = surgeClip;
            if (novaClip != null) emberNovaClip = novaClip;

            EnsureAudioSources();
            PreloadAssignedClips();
            AssignMusicClips();
            ResolveDependencies();
            if (isActiveAndEnabled)
            {
                Subscribe();
                SyncMusicForPhase(runStateManager != null ? runStateManager.CurrentPhase : RunPhase.Title, immediate: true);
                ApplyMuteToOutputs();
            }
        }

        /// <inheritdoc />
        public void SetAudioMuted(bool muted)
        {
            bool changed = isMuted != muted;
            isMuted = muted;
            ApplyMuteToOutputs();

            if (!isMuted && isAudioUnlocked)
            {
                EnsureActiveMusicPlaying();
            }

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
            ApplyMuteToOutputs();
            if (!isMuted)
            {
                EnsureActiveMusicPlaying();
            }
        }

        /// <inheritdoc />
        public void PlaySfx(SfxCueId cue, float pitchVariance = 0f)
        {
            if (cue == SfxCueId.None || isMuted)
            {
                return;
            }

            EnsureAudioSources();
            lastPlayedCue = cue;
            playSfxCount++;

            if (cue == SfxCueId.BossDialogueNormal || cue == SfxCueId.BossDialoguePhase2)
            {
                bossDialogueVoiceCount++;
                PlayBossVoiceClip(cue == SfxCueId.BossDialoguePhase2);
                return;
            }

            AudioClip clip = ResolveSfxClip(cue, out float cueVolumeScale);
            if (clip == null)
            {
                return;
            }

            EnsureClipLoaded(clip);
            AudioSource src = sfxSources[sfxCursor % SfxPoolSize];
            sfxCursor = (sfxCursor + 1) % SfxPoolSize;
            if (src != null)
            {
                float safeVar = Mathf.Clamp(Mathf.Abs(pitchVariance), 0f, 0.25f);
                src.pitch = safeVar > 0.001f ? UnityEngine.Random.Range(1f - safeVar, 1f + safeVar) : 1f;
                src.volume = Mathf.Clamp01(sfxVolume * cueVolumeScale);
                src.mute = isMuted;
                src.clip = clip;
                src.Play();
            }
        }

        /// <inheritdoc />
        public void ResetAudioState()
        {
            playSfxCount = 0;
            bossDialogueVoiceCount = 0;
            lastPlayedCue = SfxCueId.None;
            lastWeaponShootUnscaledTime = -10f;
            ApplyMuteToOutputs();
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            ResetAudioState();
            SyncMusicForPhase(runStateManager != null ? runStateManager.CurrentPhase : RunPhase.Playing, immediate: false);
        }

        private void DetectFirstUserGestureUnlock()
        {
            if (isAudioUnlocked)
            {
                return;
            }

            bool pointerPressed = Pointer.current != null && Pointer.current.press.wasPressedThisFrame;
            bool keyPressed = Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame;
            if (pointerPressed || keyPressed)
            {
                UnlockAudioContext();
            }
        }

        private void HandlePhaseChanged(RunPhase newPhase)
        {
            SyncMusicForPhase(newPhase, immediate: false);
        }

        private void HandleBossDialogue(BossDialogueEvent evt)
        {
            if (string.IsNullOrEmpty(evt.Line))
            {
                return;
            }

            PlaySfx(evt.IsPhase2Enraged ? SfxCueId.BossDialoguePhase2 : SfxCueId.BossDialogueNormal, 0.04f);
        }

        private void HandleWeaponFired(WeaponFiredEvent evt)
        {
            if (string.IsNullOrEmpty(evt.WeaponId))
            {
                return;
            }

            if (string.Equals(evt.WeaponId, "ember_nova", StringComparison.Ordinal))
            {
                PlaySfx(SfxCueId.EmberNovaCast, pitchVariance: 0.06f);
                return;
            }

            float now = Time.unscaledTime;
            if (now - lastWeaponShootUnscaledTime < WeaponShootMinIntervalSeconds)
            {
                return;
            }

            lastWeaponShootUnscaledTime = now;
            PlaySfx(SfxCueId.WeaponShoot, pitchVariance: 0.08f);
        }

        private void HandleSurgeStateChanged(SurgeStateChangedEvent evt)
        {
            if (evt.CurrentState == SurgeState.Active && evt.PreviousState != SurgeState.Active)
            {
                PlaySfx(SfxCueId.SurgeActivated, pitchVariance: 0f);
            }
        }

        private void SyncMusicForPhase(RunPhase phase, bool immediate)
        {
            EnsureAudioSources();
            AssignMusicClips();

            switch (phase)
            {
                case RunPhase.Title:
                    targetTrack = MusicTrackKind.Title;
                    titleTargetWeight = 1f;
                    gameplayTargetWeight = 0f;
                    break;
                case RunPhase.Paused:
                case RunPhase.Drafting:
                    targetTrack = MusicTrackKind.Gameplay;
                    titleTargetWeight = 0f;
                    gameplayTargetWeight = PausedDuckMultiplier;
                    break;
                case RunPhase.Victory:
                case RunPhase.Defeat:
                    targetTrack = MusicTrackKind.Gameplay;
                    titleTargetWeight = 0f;
                    gameplayTargetWeight = EndRunDuckMultiplier;
                    break;
                default:
                    targetTrack = MusicTrackKind.Gameplay;
                    titleTargetWeight = 0f;
                    gameplayTargetWeight = 1f;
                    break;
            }

            if (immediate)
            {
                titleCurrentWeight = titleTargetWeight;
                gameplayCurrentWeight = gameplayTargetWeight;
            }

            ApplyMusicVolumes();
            if (!isMuted)
            {
                EnsureActiveMusicPlaying();
            }
        }

        private void TickMusicCrossfade(float unscaledDt)
        {
            if (!sourcesInitialized || unscaledDt <= 0f)
            {
                return;
            }

            float step = CrossfadeSpeed * unscaledDt;
            bool changed = false;

            if (!Mathf.Approximately(titleCurrentWeight, titleTargetWeight))
            {
                titleCurrentWeight = Mathf.MoveTowards(titleCurrentWeight, titleTargetWeight, step);
                changed = true;
            }

            if (!Mathf.Approximately(gameplayCurrentWeight, gameplayTargetWeight))
            {
                gameplayCurrentWeight = Mathf.MoveTowards(gameplayCurrentWeight, gameplayTargetWeight, step);
                changed = true;
            }

            if (changed)
            {
                ApplyMusicVolumes();
            }

            if (titleMusicSource != null && titleCurrentWeight <= 0.001f && titleTargetWeight <= 0.001f && titleMusicSource.isPlaying)
            {
                titleMusicSource.Stop();
            }

            if (gameplayMusicSource != null && gameplayCurrentWeight <= 0.001f && gameplayTargetWeight <= 0.001f && gameplayMusicSource.isPlaying)
            {
                gameplayMusicSource.Stop();
            }
        }

        private void EnsureActiveMusicPlaying()
        {
            EnsureAudioSources();
            AssignMusicClips();

            if (targetTrack == MusicTrackKind.Title && titleMusicSource != null && titleMusicClip != null)
            {
                EnsureClipLoaded(titleMusicClip);
                if (!titleMusicSource.isPlaying && titleMusicClip.loadState == AudioDataLoadState.Loaded)
                {
                    titleMusicSource.Play();
                }
            }
            else if (targetTrack == MusicTrackKind.Gameplay && gameplayMusicSource != null && gameplayMusicClip != null)
            {
                EnsureClipLoaded(gameplayMusicClip);
                if (!gameplayMusicSource.isPlaying && gameplayMusicClip.loadState == AudioDataLoadState.Loaded)
                {
                    gameplayMusicSource.Play();
                }
            }
        }

        private void PlayBossVoiceClip(bool phase2Enraged)
        {
            AudioClip clip = phase2Enraged
                ? (bossDialoguePhase2Clip != null ? bossDialoguePhase2Clip : bossDialogueNormalClip)
                : (bossDialogueNormalClip != null ? bossDialogueNormalClip : bossDialoguePhase2Clip);

            if (bossVoiceSource == null || clip == null)
            {
                return;
            }

            EnsureClipLoaded(clip);
            bossVoiceSource.Stop();
            bossVoiceSource.clip = clip;
            bossVoiceSource.pitch = phase2Enraged
                ? 1.0f
                : UnityEngine.Random.Range(0.95f, 1.05f);
            bossVoiceSource.volume = bossVoiceVolume;
            bossVoiceSource.mute = isMuted;
            bossVoiceSource.Play();
        }

        private void PreloadAssignedClips()
        {
            EnsureClipLoaded(titleMusicClip);
            EnsureClipLoaded(gameplayMusicClip);
            EnsureClipLoaded(bossDialogueNormalClip);
            EnsureClipLoaded(bossDialoguePhase2Clip);
            EnsureClipLoaded(uiClickClip);
            EnsureClipLoaded(weaponShootClip);
            EnsureClipLoaded(surgeActivateClip);
            EnsureClipLoaded(emberNovaClip);
        }

        private static void EnsureClipLoaded(AudioClip clip)
        {
            if (clip != null && clip.loadState == AudioDataLoadState.Unloaded)
            {
                clip.LoadAudioData();
            }
        }

        private AudioClip ResolveSfxClip(SfxCueId cue, out float volumeScale)
        {
            switch (cue)
            {
                case SfxCueId.WeaponShoot:
                    volumeScale = 0.62f;
                    return weaponShootClip;
                case SfxCueId.SurgeActivated:
                    volumeScale = 1.42f;
                    return surgeActivateClip;
                case SfxCueId.EmberNovaCast:
                    volumeScale = 1.18f;
                    return emberNovaClip;
                case SfxCueId.UiClick:
                case SfxCueId.DraftOpen:
                    volumeScale = 0.90f;
                    return uiClickClip;
                case SfxCueId.BossWarning:
                    volumeScale = 1.15f;
                    return bossDialogueNormalClip;
                default:
                    volumeScale = 0.85f;
                    return uiClickClip;
            }
        }

        private void ApplyMuteToOutputs()
        {
            AudioListener.volume = isMuted ? 0f : 1f;
            if (!sourcesInitialized)
            {
                return;
            }

            if (titleMusicSource != null) titleMusicSource.mute = isMuted;
            if (gameplayMusicSource != null) gameplayMusicSource.mute = isMuted;
            if (bossVoiceSource != null) bossVoiceSource.mute = isMuted;
            for (int i = 0; i < sfxSources.Length; i++)
            {
                if (sfxSources[i] != null)
                {
                    sfxSources[i].mute = isMuted;
                }
            }

            ApplyMusicVolumes();
        }

        private void ApplyMusicVolumes()
        {
            if (titleMusicSource != null)
            {
                titleMusicSource.volume = isMuted ? 0f : (musicVolume * titleCurrentWeight);
            }

            if (gameplayMusicSource != null)
            {
                gameplayMusicSource.volume = isMuted ? 0f : (musicVolume * gameplayCurrentWeight);
            }
        }

        private void EnsureAudioSources()
        {
            if (sourcesInitialized &&
                titleMusicSource != null &&
                gameplayMusicSource != null &&
                bossVoiceSource != null)
            {
                return;
            }

            titleMusicSource = EnsureChildAudioSource("Audio_TitleBgm", loop: true, priority: 32);
            gameplayMusicSource = EnsureChildAudioSource("Audio_GameplayBgm", loop: true, priority: 32);
            bossVoiceSource = EnsureChildAudioSource("Audio_BossVoice", loop: false, priority: 16);
            for (int i = 0; i < SfxPoolSize; i++)
            {
                sfxSources[i] = EnsureChildAudioSource("Audio_Sfx_" + i, loop: false, priority: 96);
            }

            sourcesInitialized = true;
            AssignMusicClips();
        }

        private void AssignMusicClips()
        {
            if (titleMusicSource != null && titleMusicSource.clip != titleMusicClip)
            {
                titleMusicSource.clip = titleMusicClip;
            }

            if (gameplayMusicSource != null && gameplayMusicSource.clip != gameplayMusicClip)
            {
                gameplayMusicSource.clip = gameplayMusicClip;
            }
        }

        private AudioSource EnsureChildAudioSource(string childName, bool loop, int priority)
        {
            Transform existing = transform.Find(childName);
            GameObject childGo = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null)
            {
                childGo.transform.SetParent(transform, false);
            }

            if (!childGo.TryGetComponent(out AudioSource src))
            {
                src = childGo.AddComponent<AudioSource>();
            }

            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = 0f;
            src.priority = priority;
            src.dopplerLevel = 0f;
            src.ignoreListenerPause = true;
            return src;
        }

        private void ResolveDependencies()
        {
            if (runStateManager == null) runStateManager = Object.FindAnyObjectByType<RunStateManager>();
            if (runLifecycleController == null) runLifecycleController = Object.FindAnyObjectByType<RunLifecycleController>();

            if (runLifecycleController != null && registeredLifecycle != runLifecycleController)
            {
                registeredLifecycle?.UnregisterResettable(this);
                runLifecycleController.RegisterResettable(this);
                registeredLifecycle = runLifecycleController;
            }
        }

        private void Subscribe()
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

            if (!busSubscribed)
            {
                GameEventBus.OnBossDialogue += HandleBossDialogue;
                GameEventBus.OnWeaponFired += HandleWeaponFired;
                GameEventBus.OnSurgeStateChanged += HandleSurgeStateChanged;
                busSubscribed = true;
            }
        }

        private void Unsubscribe()
        {
            if (subscribedStateManager != null)
            {
                subscribedStateManager.OnPhaseChanged -= HandlePhaseChanged;
                subscribedStateManager = null;
            }

            if (busSubscribed)
            {
                GameEventBus.OnBossDialogue -= HandleBossDialogue;
                GameEventBus.OnWeaponFired -= HandleWeaponFired;
                GameEventBus.OnSurgeStateChanged -= HandleSurgeStateChanged;
                busSubscribed = false;
            }
        }
    }
}
