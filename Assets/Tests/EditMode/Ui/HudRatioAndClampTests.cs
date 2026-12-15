using LastSpark.Presentation.Audio;
using LastSpark.Presentation.Hud;
using NUnit.Framework;

namespace LastSpark.Tests.EditMode.Ui
{
    /// <summary>
    /// EditMode verification for Story 8-1 (<c>TR-ui-001</c>, <c>TR-ui-002</c>):
    /// covers zero-div ratio guards, <c>30%</c> Surge threshold matching, XP clamping,
    /// <c>MM:SS / 08:00</c> survival clock formatting, Surge countdown display, and
    /// <see cref="IAudioService"/> mute toggling.
    /// </summary>
    public sealed class HudRatioAndClampTests
    {
        [Test]
        public void ZeroOrNegativeDenominators_ReturnZeroWithoutNaNOrInfinity()
        {
            float hpZeroMax = HudRatioCalculator.ComputeHpFillRatio(50, 0);
            float hpNegMax = HudRatioCalculator.ComputeHpFillRatio(50, -100);
            float xpZeroMax = HudRatioCalculator.ComputeXpFillRatio(25, 0);
            float xpNegMax = HudRatioCalculator.ComputeXpFillRatio(25, -10);
            float cdZeroMax = HudRatioCalculator.ComputeSurgeCooldownRatio(10f, 0f);
            float cdNegMax = HudRatioCalculator.ComputeSurgeCooldownRatio(10f, -5f);
            float cdNaN = HudRatioCalculator.ComputeSurgeCooldownRatio(float.NaN, 25f);
            float cdInf = HudRatioCalculator.ComputeSurgeCooldownRatio(10f, float.PositiveInfinity);

            Assert.AreEqual(0f, hpZeroMax);
            Assert.AreEqual(0f, hpNegMax);
            Assert.AreEqual(0f, xpZeroMax);
            Assert.AreEqual(0f, xpNegMax);
            Assert.AreEqual(0f, cdZeroMax);
            Assert.AreEqual(0f, cdNegMax);
            Assert.AreEqual(0f, cdNaN);
            Assert.AreEqual(0f, cdInf);

            Assert.IsFalse(float.IsNaN(hpZeroMax) || float.IsInfinity(hpZeroMax));
            Assert.IsFalse(float.IsNaN(xpZeroMax) || float.IsInfinity(xpZeroMax));
            Assert.IsFalse(float.IsNaN(cdZeroMax) || float.IsInfinity(cdZeroMax));
        }

        [Test]
        public void HpThresholdAndXpOverfill_MatchThirtyPercentNotchAndClampOne()
        {
            float exactThresholdHp = HudRatioCalculator.ComputeHpFillRatio(30, 100);
            Assert.AreEqual(0.30f, exactThresholdHp, 0.0001f);
            Assert.AreEqual(HudRatioCalculator.LowHpThresholdRatio, exactThresholdHp, 0.0001f);
            Assert.IsTrue(HudRatioCalculator.IsAtOrBelowSurgeThreshold(30, 100));
            Assert.IsFalse(HudRatioCalculator.IsAtOrBelowSurgeThreshold(31, 100));
            Assert.IsFalse(HudRatioCalculator.IsAtOrBelowSurgeThreshold(0, 100));

            float overfillXp = HudRatioCalculator.ComputeXpFillRatio(150, 100);
            Assert.AreEqual(1.0f, overfillXp, 0.0001f);

            float negativeXp = HudRatioCalculator.ComputeXpFillRatio(-12, 100);
            Assert.AreEqual(0.0f, negativeXp, 0.0001f);

            float halfCd = HudRatioCalculator.ComputeSurgeCooldownRatio(12.5f, 25.0f);
            Assert.AreEqual(0.50f, halfCd, 0.0001f);
        }

        [Test]
        public void FormatSurvivalClockAndSurgeCountdown_FormatBoundariesCleanly()
        {
            Assert.AreEqual("00:00 / 08:00", HudRatioCalculator.FormatSurvivalClock(0f));
            Assert.AreEqual("00:00 / 08:00", HudRatioCalculator.FormatSurvivalClock(-15f));
            Assert.AreEqual("04:32 / 08:00", HudRatioCalculator.FormatSurvivalClock(272f));
            Assert.AreEqual("08:00 / 08:00", HudRatioCalculator.FormatSurvivalClock(480f));
            Assert.AreEqual("08:00 / 08:00", HudRatioCalculator.FormatSurvivalClock(540f));

            Assert.AreEqual("4.2s", HudRatioCalculator.FormatSurgeCountdown(4.2f, isActiveState: true));
            Assert.AreEqual("0.0s", HudRatioCalculator.FormatSurgeCountdown(0f, isActiveState: true));
            Assert.AreEqual("12s", HudRatioCalculator.FormatSurgeCountdown(11.3f, isActiveState: false));
            Assert.AreEqual("00s", HudRatioCalculator.FormatSurgeCountdown(0f, isActiveState: false));
        }

        [Test]
        public void AudioMuteService_TogglesStateUnlocksAudioAndEmitsMuteEvents()
        {
            IAudioService audio = new AudioMuteService(applyToAudioListener: false, persistToPlayerPrefs: false);
            int eventCount = 0;
            bool lastMutedPayload = false;
            audio.OnMuteChanged += muted =>
            {
                eventCount++;
                lastMutedPayload = muted;
            };

            Assert.IsFalse(audio.IsMuted);
            Assert.IsFalse(audio.IsAudioUnlocked);

            audio.UnlockAudioContext();
            Assert.IsTrue(audio.IsAudioUnlocked);

            audio.SetAudioMuted(true);
            Assert.IsTrue(audio.IsMuted);
            Assert.IsTrue(lastMutedPayload);
            Assert.AreEqual(1, eventCount);

            // Setting identical state is idempotent (no duplicate event)
            audio.SetAudioMuted(true);
            Assert.AreEqual(1, eventCount);

            // Muted SFX does not register playback; unmuted does
            var concrete = (AudioMuteService)audio;
            audio.PlaySfx(SfxCueId.PlayerHit);
            Assert.AreEqual(0, concrete.PlaySfxCount);

            audio.ToggleMute();
            Assert.IsFalse(audio.IsMuted);
            Assert.IsFalse(lastMutedPayload);
            Assert.AreEqual(2, eventCount);

            audio.PlaySfx(SfxCueId.UiClick);
            Assert.AreEqual(1, concrete.PlaySfxCount);
            Assert.AreEqual(SfxCueId.UiClick, concrete.LastPlayedCue);

            audio.ResetAudioState();
            Assert.AreEqual(0, concrete.PlaySfxCount);
            Assert.IsFalse(audio.IsMuted);
        }
    }
}
