using LastSpark.Foundation.Localization;
using NUnit.Framework;

namespace Game.Tests.EditMode.Localization
{
    /// <summary>
    /// Verifies default English localization, complete Vietnamese translation coverage,
    /// language toggle notifications, and static reset hygiene across Unity 6.6 skipped Domain Reloads.
    /// </summary>
    public sealed class GameLocalizationTests
    {
        [SetUp]
        public void SetUp()
        {
            GameLocalization.ResetStaticState();
        }

        [TearDown]
        public void TearDown()
        {
            GameLocalization.ResetStaticState();
        }

        [Test]
        public void DefaultLanguage_IsEnglishAcrossAllPlayerFacingStrings()
        {
            Assert.AreEqual(GameLanguage.English, GameLocalization.CurrentLanguage);
            Assert.IsFalse(GameLocalization.IsVietnamese);

            Assert.AreEqual("PLAY", GameLocalization.TitlePlay);
            Assert.AreEqual("AUDIO: ON", GameLocalization.AudioToggle(false));
            Assert.AreEqual("AUDIO: OFF", GameLocalization.AudioToggle(true));
            Assert.AreEqual("LANG: EN", GameLocalization.LanguageButtonLabel);
            Assert.AreEqual("LORD OF SHADOWS", GameLocalization.BossName);
            Assert.AreEqual("LORD OF SHADOWS - PHASE II", GameLocalization.BossHpBarTitle(2));
            Assert.AreEqual("DAWN SURVIVED - VICTORY", GameLocalization.EndRunOutcomeTitle(true));
            Assert.AreEqual("THE SPARK FADED - DEFEAT", GameLocalization.EndRunOutcomeTitle(false));
            Assert.AreEqual("Lantern Bolt", GameLocalization.GetItemDisplayName("lantern_bolt", "Lantern Bolt"));
            StringAssert.Contains("Lord of Shadows", GameLocalization.BossSpawnDialogue);
            StringAssert.Contains("wrath", GameLocalization.BossPhase2Dialogue);
        }

        [Test]
        public void ToggleLanguage_SwitchesToVietnameseAndBackToEnglishAndRaisesEvent()
        {
            int eventCount = 0;
            GameLanguage lastNotified = GameLanguage.English;
            GameLocalization.OnLanguageChanged += lang =>
            {
                eventCount++;
                lastNotified = lang;
            };

            GameLocalization.ToggleLanguage();
            Assert.AreEqual(1, eventCount);
            Assert.AreEqual(GameLanguage.Vietnamese, lastNotified);
            Assert.IsTrue(GameLocalization.IsVietnamese);

            Assert.AreEqual("CHƠI", GameLocalization.TitlePlay);
            Assert.AreEqual("ÂM THANH: BẬT", GameLocalization.AudioToggle(false));
            Assert.AreEqual("ÂM THANH: TẮT", GameLocalization.AudioToggle(true));
            Assert.AreEqual("NGÔN NGỮ: VI", GameLocalization.LanguageButtonLabel);
            Assert.AreEqual("CHÚA TỂ BÓNG TỐI", GameLocalization.BossName);
            Assert.AreEqual("CHÚA TỂ BÓNG TỐI - PHA II", GameLocalization.BossHpBarTitle(2));
            Assert.AreEqual("Tia Đèn Lồng", GameLocalization.GetItemDisplayName("lantern_bolt", "Lantern Bolt"));
            Assert.AreEqual("Lưỡi Hái Tử Thần", GameLocalization.GetItemDisplayName("reaper_scythe", "Reaper Scythe"));
            Assert.AreEqual("Hồi 20 Máu", GameLocalization.GetItemDisplayName("fallback_heal_20", "Heal 20 HP"));
            StringAssert.Contains("Chúa Tể Bóng Tối", GameLocalization.BossSpawnDialogue);
            StringAssert.Contains("cơn thịnh nộ", GameLocalization.BossPhase2Dialogue);

            GameLocalization.ToggleLanguage();
            Assert.AreEqual(2, eventCount);
            Assert.AreEqual(GameLanguage.English, lastNotified);
            Assert.IsFalse(GameLocalization.IsVietnamese);
            Assert.AreEqual("PLAY", GameLocalization.TitlePlay);
            Assert.AreEqual("LANG: EN", GameLocalization.LanguageButtonLabel);
        }
    }
}
