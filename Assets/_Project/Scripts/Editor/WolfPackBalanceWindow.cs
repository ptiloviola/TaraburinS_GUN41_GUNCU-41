using UnityEditor;
using UnityEngine;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Editor
{
    public sealed class WolfPackBalanceWindow : EditorWindow
    {
        private const string WolfSettingsPath = "Assets/_Project/Settings/Units/WolfUnitSettings.asset";
        private const string SteeringSettingsPath = "Assets/_Project/Settings/Movement/CrowdSteeringSettings.asset";
        private const string GroupSettingsPath = "Assets/_Project/Settings/Movement/GroupMovementSettings.asset";
        private const string EnvironmentSettingsPath = "Assets/_Project/Settings/Movement/EnvironmentSettings.asset";
        private const string PackSpawnSettingsPath = "Assets/_Project/Settings/Spawning/PackSpawnSettings.asset";
        private const string WorldTargetsSettingsPath = "Assets/_Project/Settings/World/WorldTargetsSettings.asset";
        private const string CameraSettingsPath = "Assets/_Project/Settings/Camera/RtsCameraSettings.asset";
        private const string InputSettingsPath = "Assets/_Project/Settings/Input/InputSettings.asset";

        private static readonly string[] TabTitles =
        {
            "Особи (Wolf Unit)",
            "Стая и Движение",
            "Мир, Спавн и Камера"
        };

        private int _selectedTab;
        private Vector2 _scrollPosition;

        private WolfUnitConfig _wolfSettings;
        private CrowdSteeringSettings _steeringSettings;
        private GroupMovementConfig _groupSettings;
        private EnvironmentSettings _environmentSettings;
        private PackSpawnSettings _spawnSettings;
        private WorldTargetsSettings _worldSettings;
        private RtsCameraSettings _cameraSettings;
        private InputSettings _inputSettings;

        [MenuItem("Tools/Wolf Pack/Pack & Unit Balance Dashboard")]
        public static void OpenWindow()
        {
            WolfPackBalanceWindow window = GetWindow<WolfPackBalanceWindow>("Wolf Pack Balance");
            window.minSize = new Vector2(460f, 540f);
            window.Show();
        }

        private void OnEnable()
        {
            LoadSettingsAssets();
        }

        private void LoadSettingsAssets()
        {
            _wolfSettings = AssetDatabase.LoadAssetAtPath<WolfUnitConfig>(WolfSettingsPath);
            _steeringSettings = AssetDatabase.LoadAssetAtPath<CrowdSteeringSettings>(SteeringSettingsPath);
            _groupSettings = AssetDatabase.LoadAssetAtPath<GroupMovementConfig>(GroupSettingsPath);
            _environmentSettings = AssetDatabase.LoadAssetAtPath<EnvironmentSettings>(EnvironmentSettingsPath);
            _spawnSettings = AssetDatabase.LoadAssetAtPath<PackSpawnSettings>(PackSpawnSettingsPath);
            _worldSettings = AssetDatabase.LoadAssetAtPath<WorldTargetsSettings>(WorldTargetsSettingsPath);
            _cameraSettings = AssetDatabase.LoadAssetAtPath<RtsCameraSettings>(CameraSettingsPath);
            _inputSettings = AssetDatabase.LoadAssetAtPath<InputSettings>(InputSettingsPath);
        }

        private void OnGUI()
        {
            DrawHeaderAndPresets();

            _selectedTab = GUILayout.Toolbar(_selectedTab, TabTitles, GUILayout.Height(28f));
            EditorGUILayout.Space(6f);

            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition);

            if (_selectedTab == 0)
            {
                DrawSettingsCard("Поведение и баланс особи (WolfUnitSettings)", _wolfSettings);
            }
            else if (_selectedTab == 1)
            {
                DrawSettingsCard("Стайная симуляция и капсулы (CrowdSteeringSettings)", _steeringSettings);
                EditorGUILayout.Space(8f);
                DrawSettingsCard("Формации, Рой и углы (GroupMovementSettings)", _groupSettings);
            }
            else
            {
                DrawSettingsCard("Окружение и турникет (EnvironmentSettings)", _environmentSettings);
                EditorGUILayout.Space(8f);
                DrawSettingsCard("Спавн стаи и пул (PackSpawnSettings)", _spawnSettings);
                EditorGUILayout.Space(8f);
                DrawSettingsCard("Цели и ресурсы (WorldTargetsSettings)", _worldSettings);
                EditorGUILayout.Space(8f);
                DrawSettingsCard("RTS-камера (RtsCameraSettings)", _cameraSettings);
                EditorGUILayout.Space(8f);
                DrawSettingsCard("Ввод (InputSettings)", _inputSettings);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawHeaderAndPresets()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Центр настройки стаи (работает в реальном времени в Play Mode)", EditorStyles.boldLabel);
            if (GUILayout.Button("Обновить", GUILayout.Width(80f)))
            {
                LoadSettingsAssets();
            }

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Быстрые пресеты поведения стаи:", EditorStyles.miniBoldLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Спокойная стая"))
            {
                ApplyCalmPreset();
            }

            if (GUILayout.Button("Сбалансированная"))
            {
                ApplyBalancedPreset();
            }

            if (GUILayout.Button("Голодная грызня"))
            {
                ApplyHardcorePreset();
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(4f);
        }

        private static void DrawSettingsCard(string title, ScriptableObject asset)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            if (asset != null && GUILayout.Button("Показать ассет", GUILayout.Width(110f)))
            {
                EditorGUIUtility.PingObject(asset);
                Selection.activeObject = asset;
            }

            EditorGUILayout.EndHorizontal();

            if (asset == null)
            {
                EditorGUILayout.HelpBox("Ассет настроек не найден. Запустите Tools -> Wolf Pack -> Setup Wolf Assets & Test Scene.", MessageType.Warning);
                EditorGUILayout.EndVertical();
                return;
            }

            SerializedObject so = new SerializedObject(asset);
            so.Update();

            SerializedProperty balanceProp = so.FindProperty("_balance");
            if (balanceProp != null)
            {
                SerializedProperty iter = balanceProp.Copy();
                SerializedProperty end = iter.GetEndProperty();
                bool enterChildren = true;
                while (iter.NextVisible(enterChildren) && !SerializedProperty.EqualContents(iter, end))
                {
                    enterChildren = false;
                    EditorGUILayout.PropertyField(iter, true);
                }
            }

            if (so.ApplyModifiedProperties())
            {
                EditorUtility.SetDirty(asset);
            }

            EditorGUILayout.EndVertical();
        }

        private void ApplyCalmPreset()
        {
            ApplyWolfPreset(
                dominanceDecay: 0.2f,
                hungryDecayMult: 1.6f,
                hungerDecay: 0.6f,
                duelChance: 0.10f,
                hungerAggression: 1.5f,
                duelLoserDmg: 15f,
                rankSpeedBonus: 0.15f,
                rankDmgBonus: 0.35f,
                satietyDmgBonus: 0.25f,
                satiatedRestChance: 0.50f);

            ApplySteeringPreset(wanderAmp: 0.9f, highRankAvoidWeight: 1.0f, hardOverlap: 0.72f);
        }

        private void ApplyBalancedPreset()
        {
            ApplyWolfPreset(
                dominanceDecay: 0.55f,
                hungryDecayMult: 2.6f,
                hungerDecay: 1.2f,
                duelChance: 0.26f,
                hungerAggression: 2.8f,
                duelLoserDmg: 28f,
                rankSpeedBonus: 0.22f,
                rankDmgBonus: 0.55f,
                satietyDmgBonus: 0.35f,
                satiatedRestChance: 0.35f);

            ApplySteeringPreset(wanderAmp: 1.15f, highRankAvoidWeight: 1.25f, hardOverlap: 0.72f);
        }

        private void ApplyHardcorePreset()
        {
            ApplyWolfPreset(
                dominanceDecay: 1.1f,
                hungryDecayMult: 3.5f,
                hungerDecay: 2.4f,
                duelChance: 0.45f,
                hungerAggression: 3.6f,
                duelLoserDmg: 40f,
                rankSpeedBonus: 0.30f,
                rankDmgBonus: 0.75f,
                satietyDmgBonus: 0.45f,
                satiatedRestChance: 0.25f);

            ApplySteeringPreset(wanderAmp: 1.45f, highRankAvoidWeight: 1.6f, hardOverlap: 0.80f);
        }

        private void ApplyWolfPreset(
            float dominanceDecay,
            float hungryDecayMult,
            float hungerDecay,
            float duelChance,
            float hungerAggression,
            float duelLoserDmg,
            float rankSpeedBonus,
            float rankDmgBonus,
            float satietyDmgBonus,
            float satiatedRestChance)
        {
            if (_wolfSettings == null) return;

            SerializedObject so = new SerializedObject(_wolfSettings);
            SerializedProperty b = so.FindProperty("_balance");
            if (b == null) return;

            SetFloat(b, "DominanceDecayPerSecond", dominanceDecay);
            SetFloat(b, "HungryDominanceDecayMultiplier", hungryDecayMult);
            SetFloat(b, "HungerDecayPerSecond", hungerDecay);
            SetFloat(b, "DuelChancePerCheck", duelChance);
            SetFloat(b, "HungerAggressionMultiplier", hungerAggression);
            SetFloat(b, "DuelLoserDamage", duelLoserDmg);
            SetFloat(b, "RankSpeedBonusMax", rankSpeedBonus);
            SetFloat(b, "RankDamageBonusMax", rankDmgBonus);
            SetFloat(b, "SatietyDamageBonusMax", satietyDmgBonus);
            SetFloat(b, "SatiatedIdleRestChance", satiatedRestChance);

            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(_wolfSettings);
        }

        private void ApplySteeringPreset(float wanderAmp, float highRankAvoidWeight, float hardOverlap)
        {
            if (_steeringSettings == null) return;

            SerializedObject so = new SerializedObject(_steeringSettings);
            SerializedProperty b = so.FindProperty("_balance");
            if (b == null) return;

            SetFloat(b, "LateralWanderAmplitude", wanderAmp);
            SetFloat(b, "HighRankAvoidanceWeight", highRankAvoidWeight);
            SetFloat(b, "HardOverlapResolution", hardOverlap);

            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(_steeringSettings);
        }

        private static void SetFloat(SerializedProperty parent, string name, float value)
        {
            SerializedProperty prop = parent.FindPropertyRelative(name);
            if (prop != null)
            {
                prop.floatValue = value;
            }
        }
    }
}
