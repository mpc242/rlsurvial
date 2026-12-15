using System.Collections;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Input;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using LastSpark.Presentation.Audio;
using LastSpark.Presentation.Hud;
using LastSpark.Presentation.Modals;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace LastSpark.Tests.PlayMode.Ui
{
    /// <summary>
    /// PlayMode integration tests for Story 8-2 (<c>TR-ui-001</c>, <c>TR-ui-002</c>, <c>P-01..P-05</c>):
    /// verifies Draft <c>1/2/3</c> hotkeys + <c>0.2s</c> unscaled misclick lock + 2-card Fallback slot #3 hiding,
    /// <c>EndRun &gt; Draft &gt; Pause &gt; HUD_Combat</c> precedence, event-driven Combat HUD &amp; Boss HP swap,
    /// and 1-click Title Play / Pause Audio Mute / End-Run Play Again.
    /// </summary>
    public sealed class HudModalsAndBindingsTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private InputTestFixture inputFixture;

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            inputFixture = new InputTestFixture();
            inputFixture.Setup();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;

            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                Object target = spawnedObjects[i];
                if (target != null)
                {
                    Object.Destroy(target);
                }
            }

            spawnedObjects.Clear();
            inputFixture?.TearDown();
            inputFixture = null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator DraftModal_Unscaled020sLockRejects005sAccepts025sAndHidesSlot3OnTwoCardFallback()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            UiHarness h = CreateHarness(startInTitle: false);
            yield return null;

            // Trigger Level-Up (Lv1 -> Lv2 requires 15 XP)
            h.XpDraft.AddXp(15);
            Assert.IsTrue(h.Modals.IsDraftVisible);
            Assert.IsTrue(h.DraftPresenter.IsOpen);
            Assert.AreEqual(3, h.DraftPresenter.VisibleCardCount);
            Assert.IsTrue(h.DraftPresenter.IsCardSlotVisible(2));
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);

            // At 0.05s unscaled -> hotkey 1 and click are rejected cleanly
            h.StateManager.TickDraftInputGuard(0.05f);
            Assert.IsFalse(h.StateManager.IsDraftInputUnlocked);
            inputFixture.PressAndRelease(keyboard.digit1Key);
            yield return null;

            Assert.IsTrue(h.DraftPresenter.IsOpen, "Draft must reject hotkey 1 at 0.05s (< 0.2s guard).");
            Assert.IsFalse(h.DraftPresenter.TrySelectSlot(0), "Draft must reject click slot 0 at 0.05s.");
            Assert.AreEqual(RunPhase.Drafting, h.StateManager.CurrentPhase);

            // Advance remaining 0.20s across 4x 0.05s unscaled steps (MaxUnscaledGuardStep = 0.05s)
            for (int s = 0; s < 4; s++)
            {
                h.StateManager.TickDraftInputGuard(0.05f);
            }
            Assert.IsTrue(h.StateManager.IsDraftInputUnlocked);
            inputFixture.PressAndRelease(keyboard.digit1Key);
            yield return null;

            Assert.IsFalse(h.DraftPresenter.IsOpen, "Draft should close after hotkey 1 at 0.25s.");
            Assert.IsTrue(h.Modals.IsCombatHudVisible);
            Assert.IsFalse(h.Modals.IsDraftVisible);
            Assert.AreEqual(RunPhase.Playing, h.StateManager.CurrentPhase);
            Assert.AreEqual(1f, Time.timeScale, 0.0001f);
            Assert.IsFalse(h.PlayerMovement.IsMovementLocked);

            // Max out all 4+4 slots so RollDraftCards produces exact 2-card MVP Fallback (exact +1 level)
            MaxOutFullLoadout(h.Weapons);
            h.XpDraft.AddXp(h.XpDraft.XpToNextLevel);
            Assert.AreEqual(3, h.DraftPresenter.PresentedLevel);
            Assert.AreEqual(RunPhase.Drafting, h.StateManager.CurrentPhase);
            Assert.AreEqual(2, h.DraftPresenter.VisibleCardCount, "MVP 2-card Fallback must show 2 cards.");
            Assert.IsFalse(h.DraftPresenter.IsCardSlotVisible(2), "Slot #3 must be hidden in 2-card Fallback.");
            Assert.AreEqual(DisplayStyle.None, h.DraftSlot3Button.style.display.value);

            for (int s = 0; s < 5; s++)
            {
                h.StateManager.TickDraftInputGuard(0.05f);
            }
            inputFixture.PressAndRelease(keyboard.digit3Key);
            yield return null;

            Assert.IsTrue(h.DraftPresenter.IsOpen, "Hotkey 3 must be ignored when only 2 Fallback cards exist.");
            Assert.IsFalse(h.DraftPresenter.TrySelectSlot(2));

            inputFixture.PressAndRelease(keyboard.digit2Key);
            yield return null;
            Assert.IsFalse(h.DraftPresenter.IsOpen);
            Assert.AreEqual(RunPhase.Playing, h.StateManager.CurrentPhase);
        }

        [UnityTest]
        public IEnumerator ModalPrecedence_EscIgnoredDuringDraftAndEndRunAndPlayerDeathClosesDraft()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            UiHarness h = CreateHarness(startInTitle: false);
            yield return null;

            // Pause toggles cleanly during active combat
            inputFixture.PressAndRelease(keyboard.escapeKey);
            yield return null;
            Assert.AreEqual(RunPhase.Paused, h.StateManager.CurrentPhase);
            Assert.IsTrue(h.Modals.IsPauseVisible);

            inputFixture.PressAndRelease(keyboard.pKey);
            yield return null;
            Assert.AreEqual(RunPhase.Playing, h.StateManager.CurrentPhase);
            Assert.IsFalse(h.Modals.IsPauseVisible);

            // Spend Surge first: 100 -> 75 -> 50 -> 25 (triggers Surge), then expire Active 5.0s -> Cooldown
            StepHitsToTriggerSurge(h);
            for (int i = 0; i < 105; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            Assert.AreEqual(SurgeState.Cooldown, h.Surge.CurrentState);
            Assert.IsFalse(h.HealthService.IsInvulnerable);

            // Open Draft -> Esc/P must be ignored
            h.XpDraft.AddXp(15);
            Assert.AreEqual(RunPhase.Drafting, h.StateManager.CurrentPhase);
            Assert.IsTrue(h.Modals.IsDraftVisible);

            inputFixture.PressAndRelease(keyboard.escapeKey);
            yield return null;
            inputFixture.PressAndRelease(keyboard.pKey);
            yield return null;

            Assert.AreEqual(RunPhase.Drafting, h.StateManager.CurrentPhase, "Esc/P must be ignored while Drafting.");
            Assert.IsTrue(h.Modals.IsDraftVisible);
            Assert.IsFalse(h.Modals.IsPauseVisible);

            // Lethal OnPlayerDied closes Draft cleanly in favor of EndRun_Screen
            Assert.IsTrue(h.HealthService.ApplyPlayerHit(25));
            yield return null;

            Assert.AreEqual(RunPhase.Defeat, h.StateManager.CurrentPhase);
            Assert.IsFalse(h.DraftPresenter.IsOpen);
            Assert.IsFalse(h.Modals.IsDraftVisible);
            Assert.IsTrue(h.Modals.IsEndRunVisible);
            Assert.IsTrue(h.EndRunPresenter.IsShown);
            Assert.IsFalse(h.EndRunPresenter.IsVictory);

            // Esc/P remains ignored while EndRun_Screen is active
            inputFixture.PressAndRelease(keyboard.escapeKey);
            yield return null;
            Assert.AreEqual(RunPhase.Defeat, h.StateManager.CurrentPhase);
            Assert.IsTrue(h.Modals.IsEndRunVisible);
            Assert.IsFalse(h.Modals.IsPauseVisible);
        }

        [UnityTest]
        public IEnumerator CombatHudPresenter_UpdatesAllWidgetsAndSwapsBossBarFromEventsWithPickingIgnore()
        {
            UiHarness h = CreateHarness(startInTitle: false);
            yield return null;

            Assert.AreEqual(PickingMode.Ignore, h.HudContainer.pickingMode);
            Assert.AreEqual(PickingMode.Position, h.PauseButton.pickingMode);
            Assert.IsFalse(h.HudPresenter.IsBossBarVisible);
            Assert.AreEqual(DisplayStyle.None, h.BossHpBar.style.display.value);

            GameEventBus.RaiseHpChanged(new HpChangedEvent(30, 100));
            GameEventBus.RaiseShieldChanged(new ShieldChangedEvent(true, 100));
            GameEventBus.RaiseXpChanged(new XpChangedEvent(15, 20, 2, 15));
            GameEventBus.RaiseSurgeStateChanged(new SurgeStateChangedEvent(SurgeState.Ready, SurgeState.Active, 4.5f));
            GameEventBus.RaiseWaveClockUpdated(new WaveClockUpdatedEvent(480f, 480f));
            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Skeleton, Vector2.zero, 4));
            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.Bat, Vector2.zero, 2));

            Assert.AreEqual(0.30f, h.HudPresenter.HpRatio, 0.0001f);
            Assert.IsTrue(h.HudPresenter.IsLowHp);
            Assert.IsTrue(h.HudPresenter.IsShielded);
            Assert.AreEqual(0.75f, h.HudPresenter.XpRatio, 0.0001f);
            Assert.AreEqual(2, h.HudPresenter.CurrentLevel);
            Assert.AreEqual("08:00 / 08:00", h.HudPresenter.FormattedWaveClock);
            Assert.AreEqual(2, h.HudPresenter.KillCount);
            Assert.AreEqual(SurgeState.Active, h.HudPresenter.CurrentSurgeState);
            Assert.AreEqual("ACTIVE 4.5s", h.HudPresenter.SurgeCountdownText);

            // Spawn Boss at 08:00 -> Boss HP Bar becomes visible and tracks Boss HP ratio
            GameEventBus.RaiseBossSpawned(new BossSpawnedEvent(EnemyType.LordOfShadows, new Vector2(8f, 0f), 6784f, 6784f));
            Assert.IsTrue(h.HudPresenter.IsBossBarVisible);
            Assert.AreEqual(DisplayStyle.Flex, h.BossHpBar.style.display.value);
            Assert.AreEqual(1f, h.HudPresenter.BossHpRatio, 0.0001f);

            GameEventBus.RaiseBossHpChanged(new BossHpChangedEvent(3392f, 6784f));
            Assert.AreEqual(0.50f, h.HudPresenter.BossHpRatio, 0.0001f);

            GameEventBus.RaiseBossPhaseChanged(new BossPhaseChangedEvent(2, 3392f, 6784f));
            Assert.AreEqual(2, h.HudPresenter.BossPhase);

            GameEventBus.RaiseBossDialogue(new BossDialogueEvent("CHÚA TỂ BÓNG TỐI", "Thử nghiệm lời thoại Pha 2", 4.0f, isPhase2Enraged: true));
            Assert.IsTrue(h.HudPresenter.IsBossDialogueVisible);
            Assert.AreEqual("Thử nghiệm lời thoại Pha 2", h.HudPresenter.BossDialogueText);
        }

        [UnityTest]
        public IEnumerator CombatHudPresenter_TicksSurgeActiveAndCooldownBarAndCountdownLive()
        {
            UiHarness h = CreateHarness(startInTitle: false);
            yield return null;

            Assert.AreEqual(SurgeState.Ready, h.HudPresenter.CurrentSurgeState);
            Assert.AreEqual("READY", h.HudPresenter.SurgeCountdownText);
            Assert.AreEqual(0f, h.HudPresenter.SurgeCooldownRatio, 0.0001f);

            // Trigger Surge -> Active 5.0s -> step ~2.0s and verify Update() tracks fill & centered text live
            StepHitsToTriggerSurge(h);
            Assert.AreEqual(SurgeState.Active, h.Surge.CurrentState);

            for (int i = 0; i < 40; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            yield return null;
            Assert.AreEqual(SurgeState.Active, h.HudPresenter.CurrentSurgeState);
            Assert.That(h.HudPresenter.SurgeCooldownRatio, Is.InRange(0.30f, 0.60f));
            Assert.AreNotEqual("ACTIVE 5.0s", h.HudPresenter.SurgeCountdownText);
            Assert.AreEqual(
                $"ACTIVE {HudRatioCalculator.FormatSurgeCountdown(h.Surge.OverloadRemainingTimer, true)}",
                h.HudPresenter.SurgeCountdownText);

            // Finish remaining Active -> Cooldown 25s -> step ~12.5s and verify live Cooldown bar & label
            for (int i = 0; i < 60; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            Assert.AreEqual(SurgeState.Cooldown, h.Surge.CurrentState);
            for (int i = 0; i < 250; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            yield return null;
            Assert.AreEqual(SurgeState.Cooldown, h.HudPresenter.CurrentSurgeState);
            Assert.That(h.HudPresenter.SurgeCooldownRatio, Is.InRange(0.35f, 0.60f));
            Assert.AreNotEqual("CD 25s", h.HudPresenter.SurgeCountdownText);
            Assert.AreEqual(
                $"CD {HudRatioCalculator.FormatSurgeCountdown(h.Surge.CooldownRemainingTimer, false)}",
                h.HudPresenter.SurgeCountdownText);

            // Finish remaining Cooldown -> returns cleanly to READY
            for (int i = 0; i < 260; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            yield return null;
            Assert.AreEqual(SurgeState.Ready, h.HudPresenter.CurrentSurgeState);
            Assert.AreEqual(0f, h.HudPresenter.SurgeCooldownRatio, 0.0001f);
            Assert.AreEqual("READY", h.HudPresenter.SurgeCountdownText);
        }

        [UnityTest]
        public IEnumerator TitlePauseAudioAndEndRun_RenderClutchesBreakdownAndRestartInOneClick()
        {
            UiHarness h = CreateHarness(startInTitle: true);
            yield return null;

            Assert.AreEqual(RunPhase.Title, h.StateManager.CurrentPhase);
            Assert.IsTrue(h.Modals.IsTitleVisible);
            Assert.IsFalse(h.Audio.IsAudioUnlocked);

            // Title Play -> 1 click unlocks audio and enters Playing
            h.Modals.ClickTitlePlay();
            Assert.IsTrue(h.Audio.IsAudioUnlocked);
            Assert.AreEqual(RunPhase.Playing, h.StateManager.CurrentPhase);
            Assert.IsTrue(h.Modals.IsCombatHudVisible);
            Assert.IsFalse(h.PlayerMovement.IsMovementLocked);

            // Trigger Pause via HUD Pause button -> toggle audio mute via Pause UI -> Resume
            h.HudPresenter.ClickPauseButton();
            Assert.IsTrue(h.Modals.IsPauseVisible);
            Assert.IsFalse(h.Audio.IsMuted);

            h.Modals.ClickPauseAudioMute();
            Assert.IsTrue(h.Audio.IsMuted);

            h.Modals.ClickPauseResume();
            Assert.AreEqual(RunPhase.Playing, h.StateManager.CurrentPhase);

            // Record weapon damage and 2 Last-Breath Surge clutches before Victory
            PooledEnemy target = h.Pool.AcquireEnemy(
                EnemyConfigSO.CreateRuntimeInstance(EnemyType.Skeleton, 100f, 3f),
                new Vector2(3f, 0f));
            spawnedObjects.Add(target.ActiveConfig);
            h.Weapons.ApplyWeaponDamage(WeaponConfigSO.LanternBoltId, target, 50f);

            StepHitsToTriggerSurge(h);
            Assert.AreEqual(1, h.Surge.TotalClutchesCount);
            for (int i = 0; i < 610; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            Assert.AreEqual(SurgeState.Ready, h.Surge.CurrentState);
            h.HealthService.ApplyPlayerHit(5);
            Assert.AreEqual(2, h.Surge.TotalClutchesCount);

            h.StateManager.TriggerVictory();
            GameEventBus.RaiseVictoryTriggered();
            yield return null;

            Assert.IsTrue(h.Modals.IsEndRunVisible);
            Assert.IsTrue(h.EndRunPresenter.IsShown);
            Assert.IsTrue(h.EndRunPresenter.IsVictory);
            Assert.AreEqual(2, h.EndRunPresenter.TotalClutchesCount);
            Assert.Greater(h.EndRunPresenter.WeaponBreakdown.Count, 0);
            Assert.AreEqual(WeaponConfigSO.LanternBoltId, h.EndRunPresenter.WeaponBreakdown[0].WeaponId);
            int expectedLanternDamage = h.Weapons.GetWeaponDamageBreakdown()[WeaponConfigSO.LanternBoltId];
            Assert.GreaterOrEqual(expectedLanternDamage, 50);
            Assert.AreEqual(expectedLanternDamage, h.EndRunPresenter.WeaponBreakdown[0].TotalDamage);

            // 1-click Play Again -> ResetRun() + fresh active run
            h.EndRunPresenter.ClickPlayAgain();
            yield return null;

            Assert.AreEqual(RunPhase.Playing, h.StateManager.CurrentPhase);
            Assert.IsTrue(h.Modals.IsCombatHudVisible);
            Assert.IsFalse(h.Modals.IsEndRunVisible);
            Assert.AreEqual(0, h.Surge.TotalClutchesCount);
            Assert.AreEqual(HealthDamageService.DefaultBasePlayerHp, h.HealthService.CurrentHp);
            Assert.AreEqual(1f, Time.timeScale, 0.0001f);
            Assert.Greater(h.Lifecycle.RunResetCount, 0);
        }

        [UnityTest]
        public IEnumerator GameAudioDirector_SwitchesTitleAndGameplayBgmPlaysBossVoiceAndSyncsMuteToggle()
        {
            UiHarness h = CreateHarness(startInTitle: true);

            var audioGo = new GameObject("AudioDirector_UiTest");
            spawnedObjects.Add(audioGo);
            var director = audioGo.AddComponent<GameAudioDirector>();
            AudioClip titleClip = AudioClip.Create("TestTitleBgm", 4096, 1, 22050, false);
            AudioClip gameplayClip = AudioClip.Create("TestGameplayBgm", 4096, 1, 22050, false);
            AudioClip bossNormal = AudioClip.Create("TestBossNormal", 2048, 1, 22050, false);
            AudioClip bossPhase2 = AudioClip.Create("TestBossPhase2", 2048, 1, 22050, false);
            AudioClip clickClip = AudioClip.Create("TestClick", 512, 1, 22050, false);
            AudioClip shootClip = AudioClip.Create("TestShoot", 512, 1, 22050, false);
            AudioClip surgeClip = AudioClip.Create("TestSurge", 1024, 1, 22050, false);
            AudioClip novaClip = AudioClip.Create("TestNova", 1024, 1, 22050, false);
            spawnedObjects.Add(titleClip);
            spawnedObjects.Add(gameplayClip);
            spawnedObjects.Add(bossNormal);
            spawnedObjects.Add(bossPhase2);
            spawnedObjects.Add(clickClip);
            spawnedObjects.Add(shootClip);
            spawnedObjects.Add(surgeClip);
            spawnedObjects.Add(novaClip);

            director.Configure(h.StateManager, h.Lifecycle, titleClip, gameplayClip, bossNormal, bossPhase2, clickClip, shootClip, surgeClip, novaClip);
            h.Modals.Configure(h.StateManager, h.Lifecycle, director, null);
            yield return null;

            Assert.LessOrEqual(director.PooledVoiceCount, 8);
            Assert.AreEqual(GameAudioDirector.MusicTrackKind.Title, director.TargetTrack);
            Assert.IsFalse(director.IsMuted);
            Assert.IsTrue(director.IsTitleBgmPlaying, "Title BGM AudioSource must actively play on Title screen.");

            // Toggle AUDIO from Title screen -> mutes cleanly
            h.Modals.ClickTitleAudioMute();
            Assert.IsTrue(director.IsMuted);
            Assert.AreEqual(0f, AudioListener.volume, 0.0001f);

            // Boss dialogue while muted must NOT count/play voice
            GameEventBus.RaiseBossDialogue(new BossDialogueEvent("CHÚA TỂ BÓNG TỐI", "Thoại khi tắt tiếng", 4f, false));
            Assert.AreEqual(0, director.BossDialogueVoiceCount);

            // Unmute from Title screen & enter Playing -> switches to Gameplay BGM
            h.Modals.ClickTitleAudioMute();
            Assert.IsFalse(director.IsMuted);
            Assert.AreEqual(1f, AudioListener.volume, 0.0001f);

            h.Modals.ClickTitlePlay();
            yield return null;
            Assert.AreEqual(GameAudioDirector.MusicTrackKind.Gameplay, director.TargetTrack);
            Assert.IsTrue(director.IsGameplayBgmPlaying, "Gameplay BGM AudioSource must actively play during combat.");

            // Normal Boss dialogue -> triggers BossDialogueNormal voice
            GameEventBus.RaiseBossDialogue(new BossDialogueEvent("CHÚA TỂ BÓNG TỐI", "Mốc 2", 4f, false));
            Assert.AreEqual(1, director.BossDialogueVoiceCount);
            Assert.AreEqual(SfxCueId.BossDialogueNormal, director.LastPlayedCue);
            Assert.IsTrue(director.IsBossVoicePlaying, "Boss voice AudioSource must actively play on dialogue.");

            // Phase 2 Boss dialogue -> triggers BossDialoguePhase2 roar
            GameEventBus.RaiseBossDialogue(new BossDialogueEvent("CHÚA TỂ BÓNG TỐI", "Pha 2!", 4f, true));
            Assert.AreEqual(2, director.BossDialogueVoiceCount);
            Assert.AreEqual(SfxCueId.BossDialoguePhase2, director.LastPlayedCue);
            Assert.IsTrue(director.IsBossVoicePlaying, "Boss Phase 2 voice AudioSource must actively play on Phase 2 dialogue.");

            // Weapon shoot, Ember Nova firewall, and Last-Breath Surge SFX cues
            GameEventBus.RaiseWeaponFired(new WeaponFiredEvent(WeaponConfigSO.LanternBoltId, false));
            Assert.AreEqual(SfxCueId.WeaponShoot, director.LastPlayedCue);

            GameEventBus.RaiseWeaponFired(new WeaponFiredEvent(WeaponConfigSO.EmberNovaId, false));
            Assert.AreEqual(SfxCueId.EmberNovaCast, director.LastPlayedCue);

            GameEventBus.RaiseSurgeStateChanged(new SurgeStateChangedEvent(SurgeState.Ready, SurgeState.Active, 5.0f));
            Assert.AreEqual(SfxCueId.SurgeActivated, director.LastPlayedCue);

            // Pause AUDIO toggle mutes cleanly and returning to Title switches back to Title BGM
            h.HudPresenter.ClickPauseButton();
            h.Modals.ClickPauseAudioMute();
            Assert.IsTrue(director.IsMuted);
            h.Modals.ClickPauseAudioMute();
            Assert.IsFalse(director.IsMuted);

            h.Modals.ClickPauseReturnToTitle();
            yield return null;
            Assert.AreEqual(GameAudioDirector.MusicTrackKind.Title, director.TargetTrack);
        }

        private static void StepHitsToTriggerSurge(UiHarness h)
        {
            for (int hit = 0; hit < 4 && h.Surge.CurrentState == SurgeState.Ready; hit++)
            {
                h.HealthService.ApplyPlayerHit(25);
                for (int s = 0; s < 10; s++)
                {
                    h.Coordinator.StepSimulation(0.05f);
                }
            }
        }

        private void MaxOutFullLoadout(AutoWeaponManager weapons)
        {
            IReadOnlyList<WeaponConfigSO> weaponCatalog = weapons.WeaponCatalog;
            for (int w = 0; w < weaponCatalog.Count && w < AutoWeaponManager.MaxWeaponSlots; w++)
            {
                for (int lv = 0; lv < 3; lv++)
                {
                    weapons.ApplyUpgradeChoice(weaponCatalog[w].WeaponId);
                }
            }

            IReadOnlyList<PassiveConfigSO> passiveCatalog = weapons.PassiveCatalog;
            for (int p = 0; p < passiveCatalog.Count && p < AutoWeaponManager.MaxPassiveSlots; p++)
            {
                for (int lv = 0; lv < 3; lv++)
                {
                    weapons.ApplyUpgradeChoice(passiveCatalog[p].PassiveId);
                }
            }
        }

        private UiHarness CreateHarness(bool startInTitle)
        {
            var poolGo = new GameObject("Pool_UiTest");
            spawnedObjects.Add(poolGo);
            poolGo.SetActive(false);
            var pool = poolGo.AddComponent<ObjectPoolService>();
            PoolConfigSO poolCfg = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(poolCfg);
            pool.Configure(poolCfg);
            poolGo.SetActive(true);

            var lifecycleGo = new GameObject("Lifecycle_UiTest");
            spawnedObjects.Add(lifecycleGo);
            var lifecycle = lifecycleGo.AddComponent<RunLifecycleController>();
            lifecycle.Configure(pool);

            var inputGo = new GameObject("Input_UiTest");
            spawnedObjects.Add(inputGo);
            var inputReader = inputGo.AddComponent<PlayerInputReader>();
            inputReader.Initialize();

            var arenaGo = new GameObject("Arena_UiTest");
            spawnedObjects.Add(arenaGo);
            var arena = arenaGo.AddComponent<ArenaBounds>();

            var playerGo = new GameObject("Player_UiTest");
            spawnedObjects.Add(playerGo);
            var movement = playerGo.AddComponent<PlayerMovement>();
            movement.Configure(inputReader);

            var stateGo = new GameObject("State_UiTest");
            spawnedObjects.Add(stateGo);
            var state = stateGo.AddComponent<RunStateManager>();
            state.Configure(movement, inputReader);
            if (startInTitle)
            {
                state.EnterTitle();
            }
            else
            {
                state.StartPlaying();
            }
            lifecycle.RegisterResettable(state);

            var coordGo = new GameObject("Coord_UiTest");
            spawnedObjects.Add(coordGo);
            var coordinator = coordGo.AddComponent<SimulationCoordinator>();
            coordinator.Configure(state);

            var healthGo = new GameObject("Health_UiTest");
            spawnedObjects.Add(healthGo);
            var health = healthGo.AddComponent<HealthDamageService>();
            health.Configure(100, 100);
            lifecycle.RegisterResettable(health);
            coordinator.RegisterCombat(health);

            var surgeGo = new GameObject("Surge_UiTest");
            spawnedObjects.Add(surgeGo);
            var surge = surgeGo.AddComponent<LastBreathSurgeController>();
            surge.Configure(health, movement, coordinator, lifecycle, state, SurgeConfigSO.CreateRuntimeFallback());
            spawnedObjects.Add(surge.Config);

            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(
                bossModeEnabled: true,
                verticalSliceWeaponsEnabled: true,
                metaProgressionEnabled: false);
            spawnedObjects.Add(flags);

            var weaponsGo = new GameObject("Weapons_UiTest");
            spawnedObjects.Add(weaponsGo);
            var weapons = weaponsGo.AddComponent<AutoWeaponManager>();
            weapons.Configure(health, flags, surge, lifecycle);
            weapons.ConfigureRuntimeCombat(pool, coordinator, state, movement, playerGo.transform);

            var xpGo = new GameObject("XpDraft_UiTest");
            spawnedObjects.Add(xpGo);
            var xpCfg = XpDraftConfigSO.CreateRuntimeDefault();
            spawnedObjects.Add(xpCfg);
            var xp = xpGo.AddComponent<XpDraftService>();
            xp.Configure(pool, playerGo.transform, xpCfg);
            xp.ConfigureDraftDependencies(health, weapons, flags, state);
            lifecycle.RegisterResettable(xp);
            coordinator.RegisterXp(xp);
            weapons.ConfigureRuntimeCombat(pool, coordinator, state, movement, playerGo.transform, xp, arena);

            // Minimal runtime VisualElement tree bound to presenters for UXML element state checks
            VisualElement root = BuildMockUiTree(
                out VisualElement hudContainer,
                out VisualElement bossHpBar,
                out Button pauseBtn,
                out Button slot3Btn);

            var audio = new AudioMuteService(applyToAudioListener: false, persistToPlayerPrefs: false);

            var uiHost = new GameObject("UiPresenters_UiTest");
            spawnedObjects.Add(uiHost);

            var hudPresenter = uiHost.AddComponent<CombatHudPresenter>();
            hudPresenter.Configure(state, lifecycle, weapons, xp, health, surge, null);
            hudPresenter.BindRoot(root);

            var modals = uiHost.AddComponent<ModalScreenController>();
            modals.Configure(state, lifecycle, audio, null);
            modals.BindRoot(root);

            var draftPresenter = uiHost.AddComponent<DraftModalPresenter>();
            draftPresenter.Configure(xp, state, inputReader, lifecycle, audio, null);
            draftPresenter.BindRoot(root);

            var endRunPresenter = uiHost.AddComponent<EndRunPresenter>();
            endRunPresenter.Configure(state, lifecycle, xp, surge, weapons, null, audio, null);
            endRunPresenter.BindRoot(root);

            return new UiHarness
            {
                Pool = pool,
                Lifecycle = lifecycle,
                InputReader = inputReader,
                PlayerMovement = movement,
                StateManager = state,
                Coordinator = coordinator,
                HealthService = health,
                Surge = surge,
                Weapons = weapons,
                XpDraft = xp,
                Audio = audio,
                HudPresenter = hudPresenter,
                Modals = modals,
                DraftPresenter = draftPresenter,
                EndRunPresenter = endRunPresenter,
                HudContainer = hudContainer,
                BossHpBar = bossHpBar,
                PauseButton = pauseBtn,
                DraftSlot3Button = slot3Btn
            };
        }

        private static VisualElement BuildMockUiTree(
            out VisualElement hudContainer,
            out VisualElement bossHpBar,
            out Button pauseButton,
            out Button draftSlot3Button)
        {
            var root = new VisualElement { name = "safe-frame-16x9" };

            var titleScreen = new VisualElement { name = "title-screen" };
            titleScreen.Add(new Button { name = "title-play-button" });
            root.Add(titleScreen);

            hudContainer = new VisualElement { name = "hud-combat" };
            hudContainer.Add(new VisualElement { name = "xp-bar-fill" });
            hudContainer.Add(new Label { name = "xp-level-label" });
            hudContainer.Add(new VisualElement { name = "hp-bar-fill" });
            hudContainer.Add(new VisualElement { name = "hp-shield-frame" });
            hudContainer.Add(new VisualElement { name = "low-hp-vignette" });
            hudContainer.Add(new Label { name = "hp-label" });
            var surgeBadge = new VisualElement { name = "surge-badge" };
            surgeBadge.Add(new VisualElement { name = "surge-badge-icon" });
            var surgeTrack = new VisualElement { name = "surge-bar-track" };
            surgeTrack.Add(new VisualElement { name = "surge-cooldown-fill" });
            surgeTrack.Add(new Label { name = "surge-badge-label" });
            surgeBadge.Add(surgeTrack);
            hudContainer.Add(surgeBadge);

            var dialogueBanner = new VisualElement { name = "boss-dialogue-banner" };
            dialogueBanner.Add(new VisualElement { name = "boss-dialogue-icon" });
            dialogueBanner.Add(new Label { name = "boss-dialogue-speaker" });
            dialogueBanner.Add(new Label { name = "boss-dialogue-text" });
            hudContainer.Add(dialogueBanner);

            hudContainer.Add(new Label { name = "wave-timer" });

            bossHpBar = new VisualElement { name = "boss-hp-bar" };
            bossHpBar.Add(new VisualElement { name = "boss-hp-fill" });
            bossHpBar.Add(new Label { name = "boss-hp-label" });
            hudContainer.Add(bossHpBar);

            hudContainer.Add(new Label { name = "kill-counter" });
            pauseButton = new Button { name = "pause-button" };
            hudContainer.Add(pauseButton);

            for (int i = 0; i < 4; i++)
            {
                var wBox = new VisualElement { name = $"weapon-slot-{i}" };
                wBox.Add(new Label { name = $"weapon-slot-label-{i}" });
                hudContainer.Add(wBox);

                var pBox = new VisualElement { name = $"passive-slot-{i}" };
                pBox.Add(new Label { name = $"passive-slot-label-{i}" });
                hudContainer.Add(pBox);
            }

            root.Add(hudContainer);

            var draftModal = new VisualElement { name = "draft-modal" };
            draftModal.Add(new Label { name = "draft-level-label" });
            draftSlot3Button = null;
            for (int i = 0; i < 3; i++)
            {
                var btn = new Button { name = $"draft-card-{i}" };
                btn.Add(new Label { name = $"draft-card-badge-{i}" });
                btn.Add(new Label { name = $"draft-card-title-{i}" });
                btn.Add(new Label { name = $"draft-card-desc-{i}" });
                btn.Add(new Label { name = $"draft-card-key-{i}" });
                draftModal.Add(btn);
                if (i == 2) draftSlot3Button = btn;
            }
            root.Add(draftModal);

            var pauseModal = new VisualElement { name = "pause-modal" };
            pauseModal.Add(new Button { name = "pause-resume-button" });
            pauseModal.Add(new Button { name = "pause-restart-button" });
            var audioBtn = new Button { name = "pause-audio-button" };
            audioBtn.Add(new Label { name = "pause-audio-label" });
            pauseModal.Add(audioBtn);
            pauseModal.Add(new Button { name = "pause-title-button" });
            root.Add(pauseModal);

            var endRun = new VisualElement { name = "endrun-screen" };
            endRun.Add(new Label { name = "endrun-title-label" });
            endRun.Add(new Label { name = "endrun-time-label" });
            endRun.Add(new Label { name = "endrun-level-label" });
            endRun.Add(new Label { name = "endrun-kills-label" });
            endRun.Add(new Label { name = "endrun-clutches-label" });
            for (int i = 0; i < 4; i++)
            {
                endRun.Add(new Label { name = $"endrun-weapon-{i}" });
            }
            endRun.Add(new Button { name = "endrun-play-again-button" });
            endRun.Add(new Button { name = "endrun-title-button" });
            root.Add(endRun);

            return root;
        }

        private sealed class UiHarness
        {
            public ObjectPoolService Pool;
            public RunLifecycleController Lifecycle;
            public PlayerInputReader InputReader;
            public PlayerMovement PlayerMovement;
            public RunStateManager StateManager;
            public SimulationCoordinator Coordinator;
            public HealthDamageService HealthService;
            public LastBreathSurgeController Surge;
            public AutoWeaponManager Weapons;
            public XpDraftService XpDraft;
            public AudioMuteService Audio;
            public CombatHudPresenter HudPresenter;
            public ModalScreenController Modals;
            public DraftModalPresenter DraftPresenter;
            public EndRunPresenter EndRunPresenter;
            public VisualElement HudContainer;
            public VisualElement BossHpBar;
            public Button PauseButton;
            public Button DraftSlot3Button;
        }
    }
}
