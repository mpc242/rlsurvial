using System;
using UnityEngine;

namespace LastSpark.Presentation.Hud
{
    /// <summary>
    /// Pure deterministic gauge ratio, low-HP threshold, and <c>MM:SS / 08:00</c> survival clock
    /// helpers for the Combat HUD (<c>Story 8-1</c>, <c>TR-ui-001</c>).
    /// Zero division-by-zero risks, zero mutable static state, and zero per-call GC on span formatting.
    /// </summary>
    public static class HudRatioCalculator
    {
        /// <summary>Fixed low-HP Last-Breath Surge threshold notch ratio (<c>30% = 0.30f</c>).</summary>
        public const float LowHpThresholdRatio = 0.30f;

        /// <summary>Default MVP survival target duration in seconds (<c>480s = 08:00</c>).</summary>
        public const float DefaultRunTargetDurationSeconds = 480f;

        private static readonly string[] CachedTwoDigitStrings = BuildTwoDigitLookup();

        /// <summary>
        /// Computes normalized <c>hp_bar_fill_ratio</c> clamped to <c>[0f, 1f]</c>.
        /// Returns <c>0.0f</c> whenever <paramref name="maxHp"/> is <c>&lt;= 0</c>.
        /// </summary>
        public static float ComputeHpFillRatio(int currentHp, int maxHp)
        {
            if (maxHp <= 0 || currentHp <= 0)
            {
                return 0f;
            }

            if (currentHp >= maxHp)
            {
                return 1f;
            }

            return Mathf.Clamp01((float)currentHp / maxHp);
        }

        /// <summary>
        /// Computes normalized Boss or generic float gauge fill ratio clamped to <c>[0f, 1f]</c>.
        /// Returns <c>0.0f</c> on non-positive denominator or non-finite inputs.
        /// </summary>
        public static float ComputeNormalizedRatio(float currentValue, float maxValue)
        {
            if (float.IsNaN(currentValue) || float.IsInfinity(currentValue) ||
                float.IsNaN(maxValue) || float.IsInfinity(maxValue) ||
                maxValue <= 0f || currentValue <= 0f)
            {
                return 0f;
            }

            return Mathf.Clamp01(currentValue / maxValue);
        }

        /// <summary>
        /// Computes normalized <c>xp_bar_fill_ratio</c> clamped to <c>[0f, 1f]</c>.
        /// Returns <c>0.0f</c> when <paramref name="xpToNextLevel"/> is <c>&lt;= 0</c>.
        /// </summary>
        public static float ComputeXpFillRatio(int currentXp, int xpToNextLevel)
        {
            if (xpToNextLevel <= 0 || currentXp <= 0)
            {
                return 0f;
            }

            if (currentXp >= xpToNextLevel)
            {
                return 1f;
            }

            return Mathf.Clamp01((float)currentXp / xpToNextLevel);
        }

        /// <summary>
        /// Computes normalized <c>surge_cooldown_fill_ratio</c> clamped to <c>[0f, 1f]</c>.
        /// Returns <c>0.0f</c> when <paramref name="cooldownMaxSeconds"/> is <c>&lt;= 0</c> or non-finite.
        /// </summary>
        public static float ComputeSurgeCooldownRatio(float remainingCooldownSeconds, float cooldownMaxSeconds)
        {
            return ComputeNormalizedRatio(remainingCooldownSeconds, cooldownMaxSeconds);
        }

        /// <summary>
        /// Returns whether the HP ratio meets or drops below the <c>30%</c> Surge threshold notch.
        /// Returns <c>false</c> when <paramref name="maxHp"/> is invalid (<c>&lt;= 0</c>) or dead (<c>&lt;= 0</c>).
        /// </summary>
        public static bool IsAtOrBelowSurgeThreshold(int currentHp, int maxHp)
        {
            if (maxHp <= 0 || currentHp <= 0)
            {
                return false;
            }

            return ComputeHpFillRatio(currentHp, maxHp) <= LowHpThresholdRatio + 0.0001f;
        }

        /// <summary>
        /// Formats survival clock into <c>MM:SS / 08:00</c> clamped cleanly within <c>[0, targetDurationSeconds]</c>.
        /// </summary>
        public static string FormatSurvivalClock(
            float elapsedSeconds,
            float targetDurationSeconds = DefaultRunTargetDurationSeconds)
        {
            Span<char> buffer = stackalloc char[13];
            int length = WriteSurvivalClock(buffer, elapsedSeconds, targetDurationSeconds);
            return new string(buffer.Slice(0, length));
        }

        /// <summary>
        /// Zero-allocation span writer for <c>MM:SS / 08:00</c> display formatting.
        /// Writes exactly <c>13</c> ASCII characters when <paramref name="destination"/> has capacity <c>&gt;= 13</c>.
        /// </summary>
        public static int WriteSurvivalClock(
            Span<char> destination,
            float elapsedSeconds,
            float targetDurationSeconds = DefaultRunTargetDurationSeconds)
        {
            if (destination.Length < 13)
            {
                return 0;
            }

            float safeTarget = (float.IsNaN(targetDurationSeconds) || float.IsInfinity(targetDurationSeconds) || targetDurationSeconds <= 0f)
                ? DefaultRunTargetDurationSeconds
                : targetDurationSeconds;

            float safeElapsed = (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) || elapsedSeconds < 0f)
                ? 0f
                : Mathf.Min(elapsedSeconds, safeTarget);

            int totalElapsedSec = Mathf.FloorToInt(safeElapsed);
            int totalTargetSec = Mathf.Max(0, Mathf.FloorToInt(safeTarget));

            int eMin = Mathf.Clamp(totalElapsedSec / 60, 0, 99);
            int eSec = Mathf.Clamp(totalElapsedSec % 60, 0, 59);
            int tMin = Mathf.Clamp(totalTargetSec / 60, 0, 99);
            int tSec = Mathf.Clamp(totalTargetSec % 60, 0, 59);

            WriteTwoDigits(destination, 0, eMin);
            destination[2] = ':';
            WriteTwoDigits(destination, 3, eSec);
            destination[5] = ' ';
            destination[6] = '/';
            destination[7] = ' ';
            WriteTwoDigits(destination, 8, tMin);
            destination[10] = ':';
            WriteTwoDigits(destination, 11, tSec);
            return 13;
        }

        /// <summary>
        /// Formats Surge active (<c>0.0s–5.0s</c>) or integer cooldown (<c>1s–25s</c>) countdown cleanly.
        /// Uses pre-cached strings for integer cooldown values (<c>00s..60s</c>) with zero allocation.
        /// </summary>
        public static string FormatSurgeCountdown(float remainingSeconds, bool isActiveState)
        {
            if (float.IsNaN(remainingSeconds) || float.IsInfinity(remainingSeconds) || remainingSeconds <= 0f)
            {
                return isActiveState ? "0.0s" : "00s";
            }

            if (isActiveState)
            {
                return $"{remainingSeconds:0.0}s";
            }

            int wholeSeconds = Mathf.Clamp(Mathf.CeilToInt(remainingSeconds), 0, 99);
            return wholeSeconds < CachedTwoDigitStrings.Length
                ? CachedTwoDigitStrings[wholeSeconds]
                : $"{wholeSeconds:00}s";
        }

        private static void WriteTwoDigits(Span<char> buffer, int startIndex, int value)
        {
            int clamped = Mathf.Clamp(value, 0, 99);
            buffer[startIndex] = (char)('0' + (clamped / 10));
            buffer[startIndex + 1] = (char)('0' + (clamped % 10));
        }

        private static string[] BuildTwoDigitLookup()
        {
            var table = new string[61];
            for (int i = 0; i < table.Length; i++)
            {
                table[i] = $"{i:00}s";
            }

            return table;
        }
    }
}
