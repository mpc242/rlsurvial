using System;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Progression;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Pooling;
using UnityEditor;
using UnityEngine;

namespace LastSpark.Editor
{
    /// <summary>
    /// Dockable Unity Editor Admin Tool window (<c>Last Spark/Admin Tool</c>) for rapid QA and playtesting.
    /// Allows live switching of monster wave config profiles (Config 1 Current vs Config 2 Original),
    /// weapon/passive/bonus-stat level overrides, wave pace milestone time-jumps, Boss Phase 1/2 switching,
    /// and player testing cheats (Full Heal, God Mode, No-Cooldown Surge).
    /// Editor-only — excluded automatically from Player/WebGL builds.
    /// </summary>
    [InitializeOnLoad]
    public sealed class LastSparkAdminWindow : EditorWindow
    {
        private const string EditorPrefsMonsterProfileKey = "LastSpark.Admin.MonsterPacingProfile";

        private enum LoadoutPanelTab
        {
            None = 0,
            Weapons = 1,
            Passives = 2,
            BonusStats = 3
        }

        private Vector2 scrollPos;
        private LoadoutPanelTab activeLoadoutTab = LoadoutPanelTab.None;

        private WaveDirector cachedWaveDirector;
        private AutoWeaponManager cachedWeaponManager;
        private HealthDamageService cachedHealthService;
        private LastBreathSurgeController cachedSurgeController;
        private XpDraftService cachedXpDraftService;
        private RunStateManager cachedRunStateManager;
        private ObjectPoolService cachedPoolService;

        private double lastRepaintTime;

        static LastSparkAdminWindow()
        {
            EditorApplication.playModeStateChanged -= HandlePlayModeStateChanged;
            EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
        }

        /// <summary>Opens or focuses the dockable Last Spark Admin Tool window from the Unity menu bar.</summary>
        [MenuItem("Last Spark/Admin Tool %#a", priority = 0)]
        public static void ShowWindow()
        {
            LastSparkAdminWindow window = GetWindow<LastSparkAdminWindow>("Last Spark Admin");
            window.minSize = new Vector2(410f, 520f);
            window.Show();
        }

        private static MonsterPacingConfigProfile SavedProfile
        {
            get
            {
                int raw = EditorPrefs.GetInt(EditorPrefsMonsterProfileKey, (int)MonsterPacingConfigProfile.Config1Current);
                return raw == (int)MonsterPacingConfigProfile.Config2Original
                    ? MonsterPacingConfigProfile.Config2Original
                    : MonsterPacingConfigProfile.Config1Current;
            }
            set => EditorPrefs.SetInt(EditorPrefsMonsterProfileKey, (int)value);
        }

        private static void HandlePlayModeStateChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode)
            {
                return;
            }

            MonsterPacingConfigProfile saved = SavedProfile;
            if (saved == MonsterPacingConfigProfile.Config1Current)
            {
                return;
            }

            // Defer one editor tick so SceneGameplayBootstrapper & WaveDirector.Awake finish initializing.
            EditorApplication.delayCall += () =>
            {
                if (!EditorApplication.isPlaying)
                {
                    return;
                }

                WaveDirector director = FindAnyObjectByType<WaveDirector>();
                if (director != null)
                {
                    director.SetMonsterPacingProfile(saved);
                }
            };
        }

        private void OnEnable()
        {
            EditorApplication.update -= HandleEditorUpdate;
            EditorApplication.update += HandleEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.update -= HandleEditorUpdate;
        }

        private void HandleEditorUpdate()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            if (now - lastRepaintTime >= 0.12d)
            {
                lastRepaintTime = now;
                Repaint();
            }
        }

        private void ResolveSceneServices()
        {
            if (!EditorApplication.isPlaying)
            {
                cachedWaveDirector = null;
                cachedWeaponManager = null;
                cachedHealthService = null;
                cachedSurgeController = null;
                cachedXpDraftService = null;
                cachedRunStateManager = null;
                cachedPoolService = null;
                return;
            }

            if (cachedWaveDirector == null) cachedWaveDirector = FindAnyObjectByType<WaveDirector>();
            if (cachedWeaponManager == null) cachedWeaponManager = FindAnyObjectByType<AutoWeaponManager>();
            if (cachedHealthService == null) cachedHealthService = FindAnyObjectByType<HealthDamageService>();
            if (cachedSurgeController == null) cachedSurgeController = FindAnyObjectByType<LastBreathSurgeController>();
            if (cachedXpDraftService == null) cachedXpDraftService = FindAnyObjectByType<XpDraftService>();
            if (cachedRunStateManager == null) cachedRunStateManager = FindAnyObjectByType<RunStateManager>();
            if (cachedPoolService == null) cachedPoolService = FindAnyObjectByType<ObjectPoolService>();
        }

        private void OnGUI()
        {
            ResolveSceneServices();

            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);
            EditorGUILayout.Space(6f);

            DrawHeaderBanner();
            EditorGUILayout.Space(8f);

            DrawMonsterConfigSection();
            EditorGUILayout.Space(8f);

            DrawLoadoutAndStatsSection();
            EditorGUILayout.Space(8f);

            DrawPaceMilestoneTimeSection();
            EditorGUILayout.Space(8f);

            DrawBossControlSection();
            EditorGUILayout.Space(8f);

            DrawPlayerCheatSection();
            EditorGUILayout.Space(10f);

            EditorGUILayout.EndScrollView();
        }

        private void DrawHeaderBanner()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUIStyle titleStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 14,
                    alignment = TextAnchor.MiddleCenter
                };
                EditorGUILayout.LabelField("LAST SPARK — ADMIN TOOL", titleStyle);

                if (!EditorApplication.isPlaying)
                {
                    EditorGUILayout.HelpBox(
                        "Đang ở Edit Mode. Bạn có thể chọn trước Config Quái (1 / 2) bên dưới; nhấn Play để điều khiển vũ khí, nội tại, thời gian, Boss và người chơi trực tiếp.",
                        MessageType.Info);
                    return;
                }

                string phaseText = cachedRunStateManager != null ? cachedRunStateManager.CurrentPhase.ToString() : "N/A";
                string clockText = cachedWaveDirector != null ? FormatClock(cachedWaveDirector.ElapsedSeconds) : "00:00";
                int paceTier = cachedWaveDirector != null ? cachedWaveDirector.CurrentPaceTier : 1;
                string hpText = cachedHealthService != null ? $"{cachedHealthService.CurrentHp}/{cachedHealthService.MaxHp}" : "-";
                int level = cachedXpDraftService != null ? cachedXpDraftService.CurrentLevel : 1;
                int enemyCount = cachedPoolService != null && cachedPoolService.IsInitialized ? cachedPoolService.ActiveEnemyCount : 0;

                EditorGUILayout.LabelField(
                    $"Trạng thái: {phaseText}  |  Thời gian: {clockText} (Mốc {paceTier})",
                    EditorStyles.miniBoldLabel);
                EditorGUILayout.LabelField(
                    $"HP: {hpText}  |  Level: {level}  |  Quái trên sân: {enemyCount}",
                    EditorStyles.miniLabel);
            }
        }

        private void DrawMonsterConfigSection()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("1. Config Quái (Monster Pacing Profile)", EditorStyles.boldLabel);

                MonsterPacingConfigProfile currentProfile = cachedWaveDirector != null
                    ? cachedWaveDirector.ActiveMonsterPacingProfile
                    : SavedProfile;

                bool isConfig2 = currentProfile == MonsterPacingConfigProfile.Config2Original;

                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = isConfig2 ? new Color(1.0f, 0.58f, 0.42f) : new Color(0.55f, 0.88f, 0.65f);

                string buttonText = isConfig2
                    ? "Đang dùng: CONFIG 2 (Bản gốc)  —  Bấm để đổi sang CONFIG 1"
                    : "Đang dùng: CONFIG 1 (Hiện tại)  —  Bấm để đổi sang CONFIG 2";

                if (GUILayout.Button(buttonText, GUILayout.Height(30f)))
                {
                    MonsterPacingConfigProfile nextProfile = isConfig2
                        ? MonsterPacingConfigProfile.Config1Current
                        : MonsterPacingConfigProfile.Config2Original;
                    SavedProfile = nextProfile;
                    if (cachedWaveDirector != null)
                    {
                        cachedWaveDirector.SetMonsterPacingProfile(nextProfile);
                    }
                }

                GUI.backgroundColor = prevBg;

                string summary = isConfig2
                    ? "Config 2 (Bản gốc):\n" +
                      "• Mốc 1 (0:00): Spawn 0.82x | HP 0.78x | Speed 0.94x | KB 1.00\n" +
                      "• Mốc 2 (1:30 / Lv5): Spawn 1.20x | HP 1.15x | Speed 1.08x | KB 0.85\n" +
                      "• Mốc 3 (3:30 / Lv10): Spawn 1.50x | HP 1.65x | Speed 1.20x | KB 0.60\n" +
                      "• Mốc 4 (6:00 / Lv15): Spawn 1.85x | HP 2.45x | Speed 1.32x | KB 0.40\n" +
                      "• Scaling vượt Lv15: BẬT (+0.05x HP/lv, +0.012x Speed/lv)"
                    : "Config 1 (Hiện tại):\n" +
                      "• Mốc 1 (0:00): Spawn 0.60x | HP 0.60x | Speed 0.60x | KB 1.00\n" +
                      "• Mốc 2 (1:30 / Lv5): Spawn 0.62x | HP 0.62x | Speed 0.62x | KB 0.85\n" +
                      "• Mốc 3 (3:30 / Lv10): Spawn 0.64x | HP 0.64x | Speed 0.64x | KB 0.60\n" +
                      "• Mốc 4 (6:00 / Lv15): Spawn 0.66x | HP 0.66x | Speed 0.66x | KB 0.40\n" +
                      "• Scaling vượt Lv15: TẮT";

                EditorGUILayout.LabelField(summary, EditorStyles.wordWrappedMiniLabel);
            }
        }

        private void DrawLoadoutAndStatsSection()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("2. Vũ Khí, Nội Tại & Phụ Kiện / Chỉ Số Cộng Thêm", EditorStyles.boldLabel);

                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawCategoryToggleButton("Vũ khí", LoadoutPanelTab.Weapons);
                    DrawCategoryToggleButton("Nội tại", LoadoutPanelTab.Passives);
                    DrawCategoryToggleButton("Phụ kiện / Chỉ số", LoadoutPanelTab.BonusStats);
                }

                if (activeLoadoutTab == LoadoutPanelTab.None)
                {
                    EditorGUILayout.LabelField(
                        "Bấm 1 trong 3 nút trên để mở danh sách điều chỉnh cấp độ (+/-).",
                        EditorStyles.centeredGreyMiniLabel);
                    return;
                }

                EditorGUILayout.Space(4f);

                if (!EditorApplication.isPlaying || cachedWeaponManager == null)
                {
                    EditorGUILayout.HelpBox("Vào Play Mode để điều chỉnh trực tiếp Vũ khí / Nội tại / Chỉ số.", MessageType.Warning);
                    return;
                }

                switch (activeLoadoutTab)
                {
                    case LoadoutPanelTab.Weapons:
                        DrawWeaponsList();
                        break;
                    case LoadoutPanelTab.Passives:
                        DrawPassivesList();
                        break;
                    case LoadoutPanelTab.BonusStats:
                        DrawBonusStatsList();
                        break;
                }
            }
        }

        private void DrawCategoryToggleButton(string label, LoadoutPanelTab tab)
        {
            bool selected = activeLoadoutTab == tab;
            Color prevBg = GUI.backgroundColor;
            if (selected)
            {
                GUI.backgroundColor = new Color(0.45f, 0.78f, 1.0f);
            }

            string display = selected ? $"▼ {label}" : $"► {label}";
            if (GUILayout.Button(display, GUILayout.Height(26f)))
            {
                activeLoadoutTab = selected ? LoadoutPanelTab.None : tab;
            }

            GUI.backgroundColor = prevBg;
        }

        private void DrawWeaponsList()
        {
            IReadOnlyList<WeaponConfigSO> catalog = cachedWeaponManager.WeaponCatalog;
            if (catalog == null || catalog.Count == 0)
            {
                EditorGUILayout.LabelField("Không tìm thấy danh sách vũ khí.", EditorStyles.miniLabel);
                return;
            }

            for (int i = 0; i < catalog.Count; i++)
            {
                WeaponConfigSO weapon = catalog[i];
                if (weapon == null)
                {
                    continue;
                }

                int currentLevel = cachedWeaponManager.GetWeaponLevel(weapon.WeaponId);
                int maxLevel = Mathf.Min(weapon.MaxLevel, AutoWeaponManager.MaxUpgradeLevel);
                string levelText = currentLevel > 0 ? $"Lv {currentLevel} / {maxLevel}" : "Chưa có (Lv 0)";

                DrawStepperRow(
                    title: weapon.DisplayName,
                    valueText: levelText,
                    canDecrement: currentLevel > 0,
                    canIncrement: currentLevel < maxLevel,
                    onDecrement: () => cachedWeaponManager.SetWeaponLevelAdmin(weapon.WeaponId, currentLevel - 1),
                    onIncrement: () => cachedWeaponManager.SetWeaponLevelAdmin(weapon.WeaponId, currentLevel + 1));
            }
        }

        private void DrawPassivesList()
        {
            IReadOnlyList<PassiveConfigSO> catalog = cachedWeaponManager.PassiveCatalog;
            if (catalog == null || catalog.Count == 0)
            {
                EditorGUILayout.LabelField("Không tìm thấy danh sách nội tại.", EditorStyles.miniLabel);
                return;
            }

            for (int i = 0; i < catalog.Count; i++)
            {
                PassiveConfigSO passive = catalog[i];
                if (passive == null)
                {
                    continue;
                }

                int currentLevel = cachedWeaponManager.GetPassiveLevel(passive.PassiveId);
                int maxLevel = Mathf.Min(passive.MaxLevel, AutoWeaponManager.MaxUpgradeLevel);
                string levelText = currentLevel > 0 ? $"Lv {currentLevel} / {maxLevel}" : "Chưa có (Lv 0)";

                DrawStepperRow(
                    title: passive.DisplayName,
                    valueText: levelText,
                    canDecrement: currentLevel > 0,
                    canIncrement: currentLevel < maxLevel,
                    onDecrement: () => cachedWeaponManager.SetPassiveLevelAdmin(passive.PassiveId, currentLevel - 1),
                    onIncrement: () => cachedWeaponManager.SetPassiveLevelAdmin(passive.PassiveId, currentLevel + 1));
            }
        }

        private void DrawBonusStatsList()
        {
            int dmgStacks = cachedWeaponManager.FallbackDamageStacks;
            DrawStepperRow(
                title: "Run Damage Bonus (+8%/cấp)",
                valueText: $"Lv {dmgStacks} / 25 (+{dmgStacks * 8}%)",
                canDecrement: dmgStacks > 0,
                canIncrement: dmgStacks < 25,
                onDecrement: () => cachedWeaponManager.SetFallbackDamageStacksAdmin(dmgStacks - 1),
                onIncrement: () => cachedWeaponManager.SetFallbackDamageStacksAdmin(dmgStacks + 1));

            int moveStacks = cachedWeaponManager.AdminMoveSpeedBonusStacks;
            DrawStepperRow(
                title: "Bonus Move Speed (+10%/cấp)",
                valueText: $"Lv {moveStacks} / 10 (+{moveStacks * 10}%)",
                canDecrement: moveStacks > 0,
                canIncrement: moveStacks < 10,
                onDecrement: () => cachedWeaponManager.SetAdminBonusStatStacks(moveSpeedStacks: moveStacks - 1),
                onIncrement: () => cachedWeaponManager.SetAdminBonusStatStacks(moveSpeedStacks: moveStacks + 1));

            int asStacks = cachedWeaponManager.AdminAttackSpeedBonusStacks;
            DrawStepperRow(
                title: "Bonus Attack Speed (+10%/cấp)",
                valueText: $"Lv {asStacks} / 10 (+{asStacks * 10}%)",
                canDecrement: asStacks > 0,
                canIncrement: asStacks < 10,
                onDecrement: () => cachedWeaponManager.SetAdminBonusStatStacks(attackSpeedStacks: asStacks - 1),
                onIncrement: () => cachedWeaponManager.SetAdminBonusStatStacks(attackSpeedStacks: asStacks + 1));

            int hpStacks = cachedWeaponManager.AdminMaxHpBonusStacks;
            DrawStepperRow(
                title: "Bonus Max HP (+20/cấp)",
                valueText: $"Lv {hpStacks} / 10 (+{hpStacks * 20} HP)",
                canDecrement: hpStacks > 0,
                canIncrement: hpStacks < 10,
                onDecrement: () => cachedWeaponManager.SetAdminBonusStatStacks(maxHpStacks: hpStacks - 1),
                onIncrement: () => cachedWeaponManager.SetAdminBonusStatStacks(maxHpStacks: hpStacks + 1));

            int armorStacks = cachedWeaponManager.AdminFlatArmorBonusStacks;
            DrawStepperRow(
                title: "Bonus Flat Armor (+2/cấp)",
                valueText: $"Lv {armorStacks} / 10 (+{armorStacks * 2})",
                canDecrement: armorStacks > 0,
                canIncrement: armorStacks < 10,
                onDecrement: () => cachedWeaponManager.SetAdminBonusStatStacks(flatArmorStacks: armorStacks - 1),
                onIncrement: () => cachedWeaponManager.SetAdminBonusStatStacks(flatArmorStacks: armorStacks + 1));

            int magnetStacks = cachedWeaponManager.AdminMagnetBonusStacks;
            DrawStepperRow(
                title: "Bonus XP Magnet (+25%/cấp)",
                valueText: $"Lv {magnetStacks} / 4 (+{magnetStacks * 25}%)",
                canDecrement: magnetStacks > 0,
                canIncrement: magnetStacks < 4,
                onDecrement: () => cachedWeaponManager.SetAdminBonusStatStacks(magnetStacks: magnetStacks - 1),
                onIncrement: () => cachedWeaponManager.SetAdminBonusStatStacks(magnetStacks: magnetStacks + 1));

            if (cachedXpDraftService != null)
            {
                int playerLv = cachedXpDraftService.CurrentLevel;
                DrawStepperRow(
                    title: "Player Level",
                    valueText: $"Lv {playerLv} / 25",
                    canDecrement: playerLv > 1,
                    canIncrement: playerLv < 25,
                    onDecrement: () => cachedXpDraftService.SetLevelAdmin(playerLv - 1),
                    onIncrement: () => cachedXpDraftService.SetLevelAdmin(playerLv + 1));
            }
        }

        private static void DrawStepperRow(
            string title,
            string valueText,
            bool canDecrement,
            bool canIncrement,
            Action onDecrement,
            Action onIncrement)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                // Left framed box containing item name & current level/value
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox, GUILayout.Height(26f)))
                {
                    EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    EditorGUILayout.LabelField(valueText, EditorStyles.miniLabel, GUILayout.Width(120f));
                }

                // Right-hand [-] and [+] stepper buttons
                using (new EditorGUI.DisabledScope(!canDecrement))
                {
                    if (GUILayout.Button("-", GUILayout.Width(30f), GUILayout.Height(28f)))
                    {
                        onDecrement?.Invoke();
                    }
                }

                using (new EditorGUI.DisabledScope(!canIncrement))
                {
                    if (GUILayout.Button("+", GUILayout.Width(30f), GUILayout.Height(28f)))
                    {
                        onIncrement?.Invoke();
                    }
                }
            }
        }

        private void DrawPaceMilestoneTimeSection()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("3. Thời Gian Ván Đấu Theo Nhịp Game", EditorStyles.boldLabel);

                using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || cachedWaveDirector == null))
                {
                    int activeTier = cachedWaveDirector != null ? cachedWaveDirector.CurrentPaceTier : 0;

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DrawMilestoneButton("0:00\n(Mốc 1)", 0f, activeTier == 1);
                        DrawMilestoneButton("1:30\n(Mốc 2)", 90f, activeTier == 2);
                        DrawMilestoneButton("3:30\n(Mốc 3)", 210f, activeTier == 3);
                        DrawMilestoneButton("6:00\n(Mốc 4)", 360f, activeTier == 4);
                    }

                    EditorGUILayout.Space(2f);
                    if (GUILayout.Button("Nhảy tới 8:00 (Triệu hồi Boss cuối)", GUILayout.Height(24f)))
                    {
                        cachedWaveDirector.JumpToPaceMilestoneAdmin(cachedWaveDirector.TargetDurationSeconds);
                    }
                }
            }
        }

        private void DrawMilestoneButton(string label, float targetSeconds, bool isActive)
        {
            Color prevBg = GUI.backgroundColor;
            if (isActive && EditorApplication.isPlaying)
            {
                GUI.backgroundColor = new Color(1.0f, 0.84f, 0.38f);
            }

            if (GUILayout.Button(label, GUILayout.Height(36f)))
            {
                cachedWaveDirector.JumpToPaceMilestoneAdmin(targetSeconds);
            }

            GUI.backgroundColor = prevBg;
        }

        private void DrawBossControlSection()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("4. Tuỳ Chỉnh Boss Cuối", EditorStyles.boldLabel);

                bool hasBoss = cachedWaveDirector != null &&
                               cachedWaveDirector.ActiveBoss != null &&
                               !cachedWaveDirector.ActiveBoss.IsDead &&
                               !cachedWaveDirector.ActiveBoss.IsPooled;

                string bossStatus = hasBoss
                    ? $"Boss đang hoạt động — Phase {cachedWaveDirector.BossPhase}  |  HP: {Mathf.CeilToInt(cachedWaveDirector.ActiveBoss.CurrentHp)} / {Mathf.CeilToInt(cachedWaveDirector.ActiveBoss.MaxHp)}"
                    : "Boss chưa xuất hiện (bấm Phase 1 hoặc Phase 2 để triệu hồi ngay).";
                EditorGUILayout.LabelField(bossStatus, EditorStyles.miniLabel);

                using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || cachedWaveDirector == null))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        Color prevBg = GUI.backgroundColor;
                        if (hasBoss && cachedWaveDirector.BossPhase == 1)
                        {
                            GUI.backgroundColor = new Color(0.55f, 0.82f, 1.0f);
                        }

                        if (GUILayout.Button("Boss Phase 1", GUILayout.Height(28f)))
                        {
                            cachedWaveDirector.SetBossPhaseAdmin(1);
                        }

                        GUI.backgroundColor = hasBoss && cachedWaveDirector.BossPhase == 2
                            ? new Color(1.0f, 0.38f, 0.50f)
                            : prevBg;

                        if (GUILayout.Button("Boss Phase 2 (Cuồng Nộ)", GUILayout.Height(28f)))
                        {
                            cachedWaveDirector.SetBossPhaseAdmin(2);
                        }

                        GUI.backgroundColor = prevBg;
                    }
                }
            }
        }

        private void DrawPlayerCheatSection()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("5. Tuỳ Chỉnh Người Chơi", EditorStyles.boldLabel);

                using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || cachedHealthService == null))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Hồi đầy HP", GUILayout.Height(28f)))
                        {
                            cachedHealthService.HealFullAdmin();
                        }

                        bool godMode = cachedHealthService != null && cachedHealthService.IsAdminGodMode;
                        Color prevBg = GUI.backgroundColor;
                        GUI.backgroundColor = godMode ? new Color(0.42f, 0.92f, 0.55f) : prevBg;

                        if (GUILayout.Button(godMode ? "Bất tử: ON" : "Bất tử: OFF", GUILayout.Height(28f)))
                        {
                            cachedHealthService.SetAdminGodMode(!godMode);
                        }

                        GUI.backgroundColor = prevBg;
                    }
                }

                EditorGUILayout.Space(2f);

                using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || cachedSurgeController == null))
                {
                    Color prevBg = GUI.backgroundColor;
                    if (cachedSurgeController != null && cachedSurgeController.IsSurgeActive)
                    {
                        GUI.backgroundColor = new Color(1.0f, 0.72f, 0.30f);
                    }

                    if (GUILayout.Button("Kích hoạt Surge (Không Cooldown)", GUILayout.Height(30f)))
                    {
                        cachedSurgeController.ActivateSurgeAdminNoCooldown();
                    }

                    GUI.backgroundColor = prevBg;
                }
            }
        }

        private static string FormatClock(float seconds)
        {
            int total = Mathf.Max(0, Mathf.FloorToInt(seconds));
            int mins = total / 60;
            int secs = total % 60;
            return $"{mins:00}:{secs:00}";
        }
    }
}
