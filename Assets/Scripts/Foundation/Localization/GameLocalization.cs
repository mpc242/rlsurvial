using System;
using UnityEngine;

namespace LastSpark.Foundation.Localization
{
    /// <summary>
    /// Supported in-game UI and dialogue display languages (English default).
    /// </summary>
    public enum GameLanguage
    {
        /// <summary>Default English localization.</summary>
        English = 0,

        /// <summary>Vietnamese localization.</summary>
        Vietnamese = 1
    }

    /// <summary>
    /// Centralized runtime localization lookup for all player-facing UI labels, upgrade cards,
    /// end-run stats, and Boss dialogue lines (<c>English</c> default + <c>Vietnamese</c>).
    /// Resets cleanly on Unity 6.6 skipped Domain Reloads via <see cref="RuntimeInitializeOnLoadMethodAttribute"/>.
    /// </summary>
    public static class GameLocalization
    {
        private static GameLanguage currentLanguage = GameLanguage.English;

        /// <summary>Raised whenever <see cref="CurrentLanguage"/> changes.</summary>
        public static event Action<GameLanguage> OnLanguageChanged;

        /// <summary>Currently active display language (<see cref="GameLanguage.English"/> by default).</summary>
        public static GameLanguage CurrentLanguage => currentLanguage;

        /// <summary>True when Vietnamese is currently active.</summary>
        public static bool IsVietnamese => currentLanguage == GameLanguage.Vietnamese;

        /// <summary>Switches active language and notifies all bound UI presenters immediately.</summary>
        public static void SetLanguage(GameLanguage language)
        {
            if (currentLanguage == language)
            {
                return;
            }

            currentLanguage = language;
            OnLanguageChanged?.Invoke(currentLanguage);
        }

        /// <summary>Toggles between English and Vietnamese.</summary>
        public static void ToggleLanguage()
        {
            SetLanguage(currentLanguage == GameLanguage.English
                ? GameLanguage.Vietnamese
                : GameLanguage.English);
        }

        /// <summary>Resets static state to default English and clears listeners (for tests &amp; skipped Domain Reload).</summary>
        public static void ResetStaticState()
        {
            currentLanguage = GameLanguage.English;
            OnLanguageChanged = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void OnSubsystemRegistration()
        {
            ResetStaticState();
        }

        // ---- Title Screen ----

        public static string TitlePlay => IsVietnamese ? "CHƠI" : "PLAY";

        public static string AudioToggle(bool muted) => IsVietnamese
            ? (muted ? "ÂM THANH: TẮT" : "ÂM THANH: BẬT")
            : (muted ? "AUDIO: OFF" : "AUDIO: ON");

        public static string LanguageButtonLabel => IsVietnamese ? "NGÔN NGỮ: VI" : "LANG: EN";

        public static string TitleControlsHint => IsVietnamese
            ? "WASD / Mũi tên: Di chuyển  |  Tự động bắn  |  Surge < 30% HP  |  Esc / P: Tạm dừng"
            : "WASD / Arrows: Move  |  Auto-Weapons Fire  |  Surge < 30% HP  |  Esc / P: Pause";

        // ---- Loading Screen ----

        public static string LoadingTitle => IsVietnamese ? "ĐANG VÀO NGHĨA ĐỊA" : "ENTERING GRAVEYARD";

        public static string LoadingTip => IsVietnamese
            ? "Đang thắp đèn lồng và triệu hồi màn đêm..."
            : "Igniting the lantern and summoning the night...";

        // ---- Combat HUD ----

        public static string HudLevel(int level) => IsVietnamese ? $"CẤP {level}" : $"LV {level}";

        public static string SurgeReady => IsVietnamese ? "SẴN SÀNG" : "READY";

        public static string SurgeLocked => IsVietnamese ? "ĐÃ KHÓA" : "LOCKED";

        public static string SurgeActive(string formattedTime) =>
            IsVietnamese ? $"KÍCH HOẠT {formattedTime}" : $"ACTIVE {formattedTime}";

        public static string SurgeCooldown(string formattedTime) =>
            IsVietnamese ? $"HỒI {formattedTime}" : $"CD {formattedTime}";

        public static string HudKills(int kills) => IsVietnamese ? $"HẠ GỤC {kills}" : $"KILLS {kills}";

        public static string HudPauseButton => IsVietnamese ? "|| TẠM DỪNG" : "|| PAUSE";

        public static string BossName => IsVietnamese ? "CHÚA TỂ BÓNG TỐI" : "LORD OF SHADOWS";

        public static string BossHpBarTitle(int phase) => phase >= 2
            ? (IsVietnamese ? "CHÚA TỂ BÓNG TỐI - PHA II" : "LORD OF SHADOWS - PHASE II")
            : BossName;

        public static string BossHpBarText(int phase, int currentHp, int maxHp) =>
            $"{BossHpBarTitle(phase)}  {currentHp}/{maxHp}";

        // ---- Boss Dialogues & Pace Tier Titles ----

        public static string PaceTierTitle(int tier)
        {
            switch (Mathf.Clamp(tier, 1, 4))
            {
                case 2:
                    return IsVietnamese ? "Mốc 2: Trỗi Dậy" : "Tier 2: Rising Dark";
                case 3:
                    return IsVietnamese ? "Mốc 3: Bao Vây" : "Tier 3: Encircled";
                case 4:
                    return IsVietnamese ? "Mốc 4: Cuồng Nộ" : "Tier 4: Abyssal Fury";
                default:
                    return IsVietnamese ? "Mốc 1: Khởi Đầu" : "Tier 1: Awakening";
            }
        }

        public static string PaceTierDialogue(int tier)
        {
            switch (Mathf.Clamp(tier, 1, 4))
            {
                case 2:
                    return IsVietnamese
                        ? "Ngươi vẫn còn đứng vững sao? Để xem binh đoàn xương cốt và dơi đêm xé nát ngươi!"
                        : "Still standing? Let my legion of bones and night bats tear you apart!";
                case 3:
                    return IsVietnamese
                        ? "Đừng hòng đứng yên một chỗ! Bóng tối sẽ nuốt chửng mọi kẻ chùn bước!"
                        : "Stand still and perish! The shadows swallow all who falter!";
                case 4:
                    return IsVietnamese
                        ? "Bình minh sẽ không bao giờ tới đâu! Toàn bộ quái vật địa ngục, tràn lên!"
                        : "Dawn will never come! Every horror of the abyss, surge forth!";
                default:
                    return IsVietnamese
                        ? "Ngọn đèn nhỏ bé kia... liệu ngươi cầm cự được bao lâu trong màn đêm của ta?"
                        : "That tiny lantern... how long can you endure inside my night?";
            }
        }

        public static string BossSpawnDialogue => IsVietnamese
            ? "Kẻ giữ lửa ngu ngốc... Ta là Chúa Tể Bóng Tối — đích thân ta sẽ dập tắt tàn lửa của ngươi!"
            : "Foolish flame-bearer... I am the Lord of Shadows — I will snuff out your spark myself!";

        public static string BossPhase2Dialogue => IsVietnamese
            ? "Không thể nào! Ngọn lửa này dám thiêu đốt cả bóng tối?! Hãy nếm thử cơn thịnh nộ thật sự!"
            : "Impossible! Your flame dares to scorch the darkness?! Taste my true wrath!";

        // ---- Pause Modal ----

        public static string PauseHeader => IsVietnamese ? "TẠM DỪNG" : "PAUSED";
        public static string PauseResume => IsVietnamese ? "TIẾP TỤC" : "RESUME";
        public static string PauseRestart => IsVietnamese ? "CHƠI LẠI" : "RESTART";
        public static string PauseTitleScreen => IsVietnamese ? "MÀN HÌNH CHỜ" : "TITLE SCREEN";

        // ---- Level-Up Draft Modal ----

        public static string DraftHeader(int level) => IsVietnamese
            ? $"CẤP {level} - CHỌN NÂNG CẤP"
            : $"LEVEL {level} - CHOOSE AN UPGRADE";

        public static string DraftFootnote => IsVietnamese
            ? "Nhấn phím [1] [2] [3] hoặc Bấm vào thẻ"
            : "Press [1] [2] [3] or Click a card";

        public static string DraftBadgeFallback => IsVietnamese ? "DỰ PHÒNG" : "FALLBACK";
        public static string DraftBadgeNew => IsVietnamese ? "MỚI" : "NEW";
        public static string DraftBadgeSynergy => IsVietnamese ? "CẤP 3 CỘNG HƯỞNG" : "LV 3 SYNERGY";
        public static string DraftBadgeLevel(int nextLevel) => IsVietnamese ? $"CẤP {nextLevel}" : $"LV {nextLevel}";

        // ---- End-Run Screen ----

        public static string EndRunOutcomeTitle(bool victory) => victory
            ? (IsVietnamese ? "SỐNG SÓT ĐẾN BÌNH MINH - CHIẾN THẮNG" : "DAWN SURVIVED - VICTORY")
            : (IsVietnamese ? "TÀN LỬA ĐÃ TẮT - THẤT BẠI" : "THE SPARK FADED - DEFEAT");

        public static string EndRunTime(string formattedClock) =>
            IsVietnamese ? $"THỜI GIAN  {formattedClock}" : $"TIME  {formattedClock}";

        public static string EndRunLevel(int level) =>
            IsVietnamese ? $"CẤP ĐỘ  {level}" : $"LEVEL  {level}";

        public static string EndRunKills(int kills) =>
            IsVietnamese ? $"HẠ GỤC  {kills}" : $"KILLS  {kills}";

        public static string EndRunClutches(int clutches) =>
            IsVietnamese ? $"LẬT KÈO SURGE  {clutches}" : $"CLUTCHES  {clutches}";

        public static string EndRunBreakdownHeader =>
            IsVietnamese ? "THỐNG KÊ SÁT THƯƠNG VŨ KHÍ" : "WEAPON DAMAGE BREAKDOWN";

        public static string EndRunPlayAgain => IsVietnamese ? "CHƠI LẠI" : "PLAY AGAIN";
        public static string EndRunTitleButton => IsVietnamese ? "MÀN HÌNH CHỜ" : "TITLE";

        // ---- Weapons, Passives & Fallback Cards ----

        public static string GetItemDisplayName(string itemId, string fallbackEnglishName)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return fallbackEnglishName ?? string.Empty;
            }

            if (!IsVietnamese)
            {
                switch (itemId)
                {
                    case "lantern_bolt": return "Lantern Bolt";
                    case "pumpkin_orbit": return "Pumpkin Orbit";
                    case "reaper_scythe": return "Reaper Scythe";
                    case "ember_nova": return "Ember Nova";
                    case "quickstep_boots": return "Quickstep Boots";
                    case "soul_magnet": return "Soul Magnet";
                    case "ignite_core": return "Ignite Core";
                    case "blood_ember": return "Blood Ember";
                    case "fallback_heal_20": return "Heal 20 HP";
                    case "fallback_damage_8pct": return "+8% Run Damage";
                    case "fallback_essence_15": return "+15 Essence";
                    default: return fallbackEnglishName ?? itemId;
                }
            }

            switch (itemId)
            {
                case "lantern_bolt": return "Tia Đèn Lồng";
                case "pumpkin_orbit": return "Bí Ngô Quỹ Đạo";
                case "reaper_scythe": return "Lưỡi Hái Tử Thần";
                case "ember_nova": return "Vòng Lửa Tàn Tro";
                case "quickstep_boots": return "Giày Bước Nhanh";
                case "soul_magnet": return "Nam Châm Linh Hồn";
                case "ignite_core": return "Lõi Khai Hỏa";
                case "blood_ember": return "Huyết Tàn Tro";
                case "fallback_heal_20": return "Hồi 20 Máu";
                case "fallback_damage_8pct": return "+8% Sát Thương Ván";
                case "fallback_essence_15": return "+15 Tinh Chất";
                default: return fallbackEnglishName ?? itemId;
            }
        }

        public static string GetItemShortSlotCode(string itemId, string fallbackDisplayName, int level)
        {
            if (IsVietnamese)
            {
                switch (itemId)
                {
                    case "lantern_bolt": return $"ĐÈN {level}";
                    case "pumpkin_orbit": return $"BÍ {level}";
                    case "reaper_scythe": return $"HÁI {level}";
                    case "ember_nova": return $"LỬA {level}";
                    case "quickstep_boots": return $"GIÀ {level}";
                    case "soul_magnet": return $"NAM {level}";
                    case "ignite_core": return $"LÕI {level}";
                    case "blood_ember": return $"HUY {level}";
                }
            }

            string source = string.IsNullOrEmpty(fallbackDisplayName) ? itemId : fallbackDisplayName;
            if (string.IsNullOrEmpty(source))
            {
                return $"L{level}";
            }

            string prefix = source.Length >= 3
                ? source.Substring(0, 3).ToUpperInvariant()
                : source.ToUpperInvariant();
            return $"{prefix} {level}";
        }

        public static string GetUpgradeDescription(string itemId, int nextLevel, string fallbackDescription)
        {
            if (string.IsNullOrEmpty(itemId) || !IsVietnamese)
            {
                return fallbackDescription ?? string.Empty;
            }

            switch (itemId)
            {
                case "lantern_bolt":
                    if (nextLevel <= 1) return "Bắn 1 tia lửa vào kẻ địch gần nhất trong 10u.";
                    if (nextLevel == 2) return "Bắn 2 tia lửa tập trung (-15% hồi chiêu).";
                    return "Thức tỉnh: 3 tia xuyên thấu + 1 tia tách nhánh.";

                case "pumpkin_orbit":
                    if (nextLevel <= 1) return "2 bí ngô xoay quanh người (bán kính 2.2u, hồi đánh 0.70s).";
                    if (nextLevel == 2) return "3 bí ngô xoay quanh người.";
                    return "Thức tỉnh: 4 bí ngô, +35% tốc xoay, bán kính 2.7u.";

                case "reaper_scythe":
                    if (nextLevel <= 1) return "Ném 1 lưỡi hái xuyên thấu theo hướng nhìn.";
                    if (nextLevel == 2) return "+25% tầm ném & kích thước lưỡi hái (-15% hồi chiêu).";
                    return "Thức tỉnh: Boomerang quay về bám theo người chơi.";

                case "ember_nova":
                    if (nextLevel <= 1) return "Sóng lửa tỏa tròn 3.2u kèm đẩy lùi 0.22u.";
                    if (nextLevel == 2) return "Mở rộng bán kính sóng lửa lên 4.0u (-15% hồi chiêu).";
                    return "Thức tỉnh: Phát nổ 2 đợt sóng lửa mỗi lần kích hoạt.";

                case "quickstep_boots":
                    if (nextLevel <= 1) return "+8% Tốc độ di chuyển.";
                    if (nextLevel == 2) return "+16% Tốc độ di chuyển.";
                    return "+24% Tốc độ di chuyển.";

                case "soul_magnet":
                    if (nextLevel <= 1) return "+25% Tầm hút ngọc XP.";
                    if (nextLevel == 2) return "+50% Tầm hút ngọc XP.";
                    return "+75% Tầm hút ngọc XP.";

                case "ignite_core":
                    if (nextLevel <= 1) return "+12% Sát thương, +10% Tốc đánh.";
                    if (nextLevel == 2) return "+24% Sát thương, +20% Tốc đánh.";
                    return "+36% Sát thương, +30% Tốc đánh.";

                case "blood_ember":
                    if (nextLevel <= 1) return "+15% Máu tối đa, +2 Giáp.";
                    if (nextLevel == 2) return "+30% Máu tối đa, +4 Giáp.";
                    return "+45% Máu tối đa, +6 Giáp.";

                case "fallback_heal_20":
                    return "Hồi ngay lập tức 20 HP.";

                case "fallback_damage_8pct":
                    return "Tăng 8% sát thương vũ khí trong ván (tối đa +200%).";

                case "fallback_essence_15":
                    return "Nhận +15 Tinh Chất khi hoàn thành ván đấu.";

                default:
                    return fallbackDescription ?? string.Empty;
            }
        }
    }
}
