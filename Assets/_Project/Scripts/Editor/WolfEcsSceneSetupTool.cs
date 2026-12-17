using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using WolfPack.Ecs;
using WolfPack.Input;
using WolfPack.Installers;
using WolfPack.Movement;
using WolfPack.UI.Views;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Editor
{
    public static class WolfEcsSceneSetupTool
    {
        private const string WolfFbxPath = "Assets/_Project/Models/toon-wolf-animated/source/Wolf.fbx";
        private const string AnimatorControllerPath = "Assets/_Project/Animations/WolfAnimatorController.controller";
        private const string WolfEcsPrefabPath = "Assets/_Project/Prefabs/Units/WolfUnitEcs.prefab";
        private const string OrderMarkerPrefabPath = "Assets/_Project/Prefabs/WorldTargets/OrderMarker.prefab";
        private const string AttackTargetPrefabPath = "Assets/_Project/Prefabs/WorldTargets/AttackTarget.prefab";
        private const string ResourcePointPrefabPath = "Assets/_Project/Prefabs/WorldTargets/ResourcePoint.prefab";
        private const string GroundDecalPrefabPath = "Assets/_Project/Prefabs/Vfx/GroundDecal.prefab";
        private const string ChunkBurstVfxPrefabPath = "Assets/_Project/Prefabs/Vfx/ChunkBurstVfx.prefab";
        private const string EcsScenePath = "Assets/_Project/Scenes/WolfPackEcsScene.unity";

        private const string GroupSettingsPath = "Assets/_Project/Settings/Movement/GroupMovementSettings.asset";
        private const string CrowdSteeringSettingsPath = "Assets/_Project/Settings/Movement/CrowdSteeringSettings.asset";
        private const string EnvironmentSettingsPath = "Assets/_Project/Settings/Movement/EnvironmentSettings.asset";
        private const string WolfSettingsPath = "Assets/_Project/Settings/Units/WolfUnitSettings.asset";
        private const string PackSpawnSettingsPath = "Assets/_Project/Settings/Spawning/PackSpawnSettings.asset";
        private const string PackVfxSettingsPath = "Assets/_Project/Settings/Vfx/PackVfxSettings.asset";
        private const string WorldTargetsSettingsPath = "Assets/_Project/Settings/World/WorldTargetsSettings.asset";
        private const string CameraSettingsPath = "Assets/_Project/Settings/Camera/RtsCameraSettings.asset";
        private const string InputSettingsPath = "Assets/_Project/Settings/Input/InputSettings.asset";

        [MenuItem("Tools/Wolf Pack/Setup ECS Wolf Prefab & Scene")]
        public static void SetupEcsScene()
        {
            AnimatorController controller = LoadRequiredAsset<AnimatorController>(AnimatorControllerPath);
            GroupMovementConfig groupSettings = LoadRequiredAsset<GroupMovementConfig>(GroupSettingsPath);
            CrowdSteeringSettings steeringSettings = LoadRequiredAsset<CrowdSteeringSettings>(CrowdSteeringSettingsPath);
            EnvironmentSettings environmentSettings = LoadRequiredAsset<EnvironmentSettings>(EnvironmentSettingsPath);
            WolfUnitConfig wolfSettings = LoadRequiredAsset<WolfUnitConfig>(WolfSettingsPath);
            PackSpawnSettings packSpawnSettings = LoadRequiredAsset<PackSpawnSettings>(PackSpawnSettingsPath);
            PackVfxSettings packVfxSettings = LoadRequiredAsset<PackVfxSettings>(PackVfxSettingsPath);
            WorldTargetsSettings worldTargetsSettings = LoadRequiredAsset<WorldTargetsSettings>(WorldTargetsSettingsPath);
            RtsCameraSettings cameraSettings = LoadRequiredAsset<RtsCameraSettings>(CameraSettingsPath);
            InputSettings inputSettings = LoadRequiredAsset<InputSettings>(InputSettingsPath);
            OrderMarkerView orderMarkerPrefab = LoadRequiredComponent<OrderMarkerView>(OrderMarkerPrefabPath);
            AttackTargetView attackTargetPrefab = LoadRequiredComponent<AttackTargetView>(AttackTargetPrefabPath);
            ResourcePointView resourcePointPrefab = LoadRequiredComponent<ResourcePointView>(ResourcePointPrefabPath);
            GroundDecalView groundDecalPrefab = LoadRequiredComponent<GroundDecalView>(GroundDecalPrefabPath);
            ChunkBurstVfxView chunkBurstVfxPrefab = LoadRequiredComponent<ChunkBurstVfxView>(ChunkBurstVfxPrefabPath);

            WolfEcsView wolfEcsPrefab = CreateOrUpdateWolfEcsPrefab(controller);

            BuildEcsScene(
                groupSettings,
                steeringSettings,
                environmentSettings,
                wolfSettings,
                packSpawnSettings,
                packVfxSettings,
                worldTargetsSettings,
                cameraSettings,
                inputSettings,
                wolfEcsPrefab,
                orderMarkerPrefab,
                attackTargetPrefab,
                resourcePointPrefab,
                groundDecalPrefab,
                chunkBurstVfxPrefab);

            EnsureSceneInBuildSettings(EcsScenePath);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[WolfEcsSceneSetupTool] WolfUnitEcs.prefab & WolfPackEcsScene.unity generated cleanly! Open WolfPackEcsScene and press Play.");
        }

        private static WolfEcsView CreateOrUpdateWolfEcsPrefab(AnimatorController controller)
        {
            GameObject fbxAsset = LoadRequiredAsset<GameObject>(WolfFbxPath);
            Material selectionMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_SelectionRing.mat", new Color(0.08f, 0.72f, 0.34f, 1f), 0.2f);
            Material rankMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_AlphaCrown.mat", new Color(1f, 0.82f, 0.15f, 1f));
            Material barBgMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarBg.mat", new Color(0.12f, 0.12f, 0.14f, 1f));
            Material wolfHpFillMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_WolfHealthGreen.mat", new Color(0.22f, 0.90f, 0.36f, 1f));

            // Lightweight Humble View prefab: NO NavMeshAgent, NO MoveAgent, NO MovingGroupAgent, NO WolfUnitFacade!
            GameObject root = new GameObject("WolfUnitEcs");
            try
            {
                CapsuleCollider collider = root.AddComponent<CapsuleCollider>();
                collider.center = new Vector3(0f, 0.65f, 0f);
                collider.radius = 0.55f;
                collider.height = 1.3f;

                WolfEcsView ecsView = root.AddComponent<WolfEcsView>();

                GameObject visualPivot = new GameObject("Visual");
                visualPivot.transform.SetParent(root.transform, false);

                GameObject modelInstance = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
                modelInstance.name = "WolfModel";
                modelInstance.transform.SetParent(visualPivot.transform, false);
                modelInstance.transform.localPosition = Vector3.zero;
                modelInstance.transform.localRotation = Quaternion.identity;

                Animator animator = modelInstance.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = modelInstance.AddComponent<Animator>();
                }

                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

                WolfAnimatorView animatorView = visualPivot.AddComponent<WolfAnimatorView>();
                WolfProjectSetupTool.SetSerializedReference(animatorView, "_animator", animator);

                GameObject ring = new GameObject("SelectionRing");
                ring.transform.SetParent(root.transform, false);
                ring.transform.localPosition = new Vector3(0f, 0.08f, 0f);
                LineRenderer ringLine = ring.AddComponent<LineRenderer>();
                ringLine.sharedMaterial = selectionMat;
                ringLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                ringLine.receiveShadows = false;
                WolfSelectionVisual.BuildHollowRingGeometry(ringLine, 1.08f, 0.08f);
                ring.SetActive(false);

                WolfSelectionVisual selectionVisual = root.AddComponent<WolfSelectionVisual>();
                WolfProjectSetupTool.SetSerializedReference(selectionVisual, "_selectionRing", ring);
                WolfProjectSetupTool.SetSerializedReference(selectionVisual, "_ringLineRenderer", ringLine);

                GameObject rankCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rankCube.name = "RankIndicator";
                rankCube.transform.SetParent(root.transform, false);
                rankCube.transform.localPosition = new Vector3(0f, 2.05f, 0f);
                rankCube.transform.localRotation = Quaternion.Euler(45f, 45f, 45f);
                rankCube.transform.localScale = new Vector3(0.24f, 0.24f, 0.24f);
                UnityEngine.Object.DestroyImmediate(rankCube.GetComponent<Collider>());
                Renderer rankRenderer = rankCube.GetComponent<Renderer>();
                rankRenderer.sharedMaterial = rankMat;
                rankRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rankRenderer.receiveShadows = false;
                WolfRankIndicatorView rankIndicatorView = rankCube.AddComponent<WolfRankIndicatorView>();
                WolfProjectSetupTool.SetSerializedReference(rankIndicatorView, "_cubeRenderer", rankRenderer);

                WorldHealthBarView wolfHealthBar = WolfProjectSetupTool.AttachWorldHealthBar(root.transform, 1.65f, barBgMat, wolfHpFillMat);
                wolfHealthBar.transform.localScale = new Vector3(0.65f, 0.65f, 1f);

                WolfProjectSetupTool.SetSerializedReference(ecsView, "_animatorView", animatorView);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_selectionVisual", selectionVisual);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_rankIndicatorView", rankIndicatorView);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_healthBarView", wolfHealthBar);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_bodyCollider", collider);

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, WolfEcsPrefabPath);
                return savedPrefab.GetComponent<WolfEcsView>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void BuildEcsScene(
            GroupMovementConfig groupSettings,
            CrowdSteeringSettings steeringSettings,
            EnvironmentSettings environmentSettings,
            WolfUnitConfig wolfSettings,
            PackSpawnSettings packSpawnSettings,
            PackVfxSettings packVfxSettings,
            WorldTargetsSettings worldTargetsSettings,
            RtsCameraSettings cameraSettings,
            InputSettings inputSettings,
            WolfEcsView wolfEcsPrefab,
            OrderMarkerView orderMarkerPrefab,
            AttackTargetView attackTargetPrefab,
            ResourcePointView resourcePointPrefab,
            GroundDecalView groundDecalPrefab,
            ChunkBurstVfxView chunkBurstVfxPrefab)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // 1. Identical Winter Arena Environment & NavMesh as WolfPackTestScene
            WolfProjectSetupTool.CreateWinterArenaEnvironmentAndNavMesh();

            // 2. Identical Camera Setup
            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                GameObject camGo = new GameObject("Main Camera");
                mainCam = camGo.AddComponent<Camera>();
                camGo.tag = "MainCamera";
            }

            mainCam.transform.position = new Vector3(0f, 32f, -32f);
            mainCam.transform.rotation = Quaternion.Euler(48f, 0f, 0f);
            mainCam.clearFlags = CameraClearFlags.SolidColor;
            mainCam.backgroundColor = new Color(0.70f, 0.78f, 0.88f, 1f);
            if (mainCam.GetComponent<RtsCameraController>() == null)
            {
                mainCam.gameObject.AddComponent<RtsCameraController>();
            }

            // 3. Systems & Pool Containers
            GameObject systemsRoot = new GameObject("Systems");
            FlowFieldDebugView flowFieldDebugView = systemsRoot.AddComponent<FlowFieldDebugView>();
            GameObject wolfPoolContainer = new GameObject("WolfEcsPool");
            wolfPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject markerPoolContainer = new GameObject("OrderMarkerPool");
            markerPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject attackTargetPoolContainer = new GameObject("AttackTargetPool");
            attackTargetPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject resourcePointPoolContainer = new GameObject("ResourcePointPool");
            resourcePointPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject decalPoolContainer = new GameObject("GroundDecalPool");
            decalPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject vfxPoolContainer = new GameObject("ChunkBurstVfxPool");
            vfxPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject spawnCenter = new GameObject("SpawnCenter");
            spawnCenter.transform.SetParent(systemsRoot.transform, false);
            spawnCenter.transform.position = new Vector3(0f, 0f, -4f);

            // 4. EventSystem (New Input System)
            GameObject eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            eventSystemGo.AddComponent<InputSystemUIInputModule>();

            // 5. HUD Canvas (ECS HUD + SelectionBox + F2 PerformanceOverlay + F1 BalanceWindow)
            TMP_FontAsset uiFont = WolfProjectSetupTool.CreateOrLoadCyrillicFontAsset();
            (EcsHudView ecsHudView, SelectionBoxView selectionBoxView, PerformanceOverlayView perfOverlayView, RuntimeBalanceWindowView balanceWindowView) = CreateEcsHudCanvas(uiFont);

            // 6. Zenject SceneContext (InfrastructureInstaller + EcsSceneInstaller)
            GameObject contextGo = new GameObject("SceneContext");
            SceneContext sceneContext = contextGo.AddComponent<SceneContext>();

            InfrastructureInstaller infraInstaller = contextGo.AddComponent<InfrastructureInstaller>();
            WolfProjectSetupTool.SetSerializedReference(infraInstaller, "_sceneCamera", mainCam);
            WolfProjectSetupTool.SetSerializedReference(infraInstaller, "_cameraSettings", cameraSettings);
            WolfProjectSetupTool.SetSerializedReference(infraInstaller, "_inputSettings", inputSettings);

            EcsSceneInstaller ecsInstaller = contextGo.AddComponent<EcsSceneInstaller>();
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_wolfUnitConfig", wolfSettings);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_steeringSettings", steeringSettings);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_movementConfig", groupSettings);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_environmentSettings", environmentSettings);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_packVfxSettings", packVfxSettings);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_packSpawnSettings", packSpawnSettings);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_worldTargetsSettings", worldTargetsSettings);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_wolfEcsPrefab", wolfEcsPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_wolfPoolContainer", wolfPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_orderMarkerPrefab", orderMarkerPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_markerPoolContainer", markerPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_attackTargetPrefab", attackTargetPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_attackTargetPoolContainer", attackTargetPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_resourcePointPrefab", resourcePointPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_resourcePointPoolContainer", resourcePointPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_groundDecalPrefab", groundDecalPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_decalPoolContainer", decalPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_chunkBurstVfxPrefab", chunkBurstVfxPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_vfxPoolContainer", vfxPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_spawnCenterTransform", spawnCenter.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_ecsHudView", ecsHudView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_selectionBoxView", selectionBoxView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_performanceOverlayView", perfOverlayView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_runtimeBalanceWindowView", balanceWindowView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_flowFieldDebugView", flowFieldDebugView);

            sceneContext.Installers = new MonoInstaller[]
            {
                infraInstaller,
                ecsInstaller
            };

            EditorSceneManager.SaveScene(scene, EcsScenePath);
        }

        private static (EcsHudView, SelectionBoxView, PerformanceOverlayView, RuntimeBalanceWindowView) CreateEcsHudCanvas(TMP_FontAsset uiFont)
        {
            GameObject canvasGo = new GameObject("HUD_Canvas");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            GameObject panelGo = new GameObject("EcsHudPanel");
            panelGo.transform.SetParent(canvasGo.transform, false);
            RectTransform panelRect = panelGo.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0f, 1f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);
            panelRect.anchoredPosition = new Vector2(16f, -16f);
            panelRect.sizeDelta = new Vector2(360f, 240f);

            Image panelBg = panelGo.AddComponent<Image>();
            panelBg.color = new Color(0.06f, 0.09f, 0.14f, 0.84f);

            VerticalLayoutGroup vLayout = panelGo.AddComponent<VerticalLayoutGroup>();
            vLayout.padding = new RectOffset(12, 12, 10, 10);
            vLayout.spacing = 6f;
            vLayout.childControlWidth = true;
            vLayout.childControlHeight = true;
            vLayout.childForceExpandWidth = true;
            vLayout.childForceExpandHeight = false;

            ContentSizeFitter fitter = panelGo.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            TMP_Text headerText = WolfProjectSetupTool.CreateLabel(panelGo.transform, "WolfPack ECS (EcsProto)", 16f, FontStyles.Bold, new Color(0.45f, 0.90f, 1.0f, 1f), uiFont);
            TMP_Text statsText = WolfProjectSetupTool.CreateLabel(panelGo.transform, "Волки: 0 (в пуле: 0) | Выбрано: 0", 13.5f, FontStyles.Normal, new Color(0.90f, 0.95f, 1.0f, 1f), uiFont);

            Transform spawnRow = WolfProjectSetupTool.CreateButtonRow(panelGo.transform);
            Button btnSpawn1 = WolfProjectSetupTool.CreateButton(spawnRow, "+1 Волк", new Color(0.18f, 0.52f, 0.32f, 1f), uiFont);
            Button btnSpawn5 = WolfProjectSetupTool.CreateButton(spawnRow, "+5 Волков", new Color(0.16f, 0.48f, 0.38f, 1f), uiFont);
            Button btnSpawn50 = WolfProjectSetupTool.CreateButton(spawnRow, "+50 Волков", new Color(0.14f, 0.42f, 0.56f, 1f), uiFont);

            Transform targetRow = WolfProjectSetupTool.CreateButtonRow(panelGo.transform);
            Button btnSpawnEnemy = WolfProjectSetupTool.CreateButton(targetRow, "+ Враг", new Color(0.72f, 0.24f, 0.18f, 1f), uiFont);
            Button btnSpawnFood = WolfProjectSetupTool.CreateButton(targetRow, "+ Еда", new Color(0.76f, 0.54f, 0.14f, 1f), uiFont);

            Transform actionRow = WolfProjectSetupTool.CreateButtonRow(panelGo.transform);
            Button btnSelectAll = WolfProjectSetupTool.CreateButton(actionRow, "Выбрать всех (Space)", new Color(0.24f, 0.40f, 0.62f, 1f), uiFont);
            Button btnReset = WolfProjectSetupTool.CreateButton(actionRow, "Сбросить стаю", new Color(0.52f, 0.18f, 0.22f, 1f), uiFont);

            Button btnFormation = WolfProjectSetupTool.CreateButton(panelGo.transform, "Строй: Рой (Swarm)", new Color(0.32f, 0.28f, 0.56f, 1f), uiFont);
            TMP_Text formationBtnText = btnFormation.GetComponentInChildren<TMP_Text>();

            TMP_Text hintText = WolfProjectSetupTool.CreateLabel(
                panelGo.transform,
                "ЛКМ/Рамка: выбор | Space: всех | ПКМ: строй/атака/еда | F: атака-ход\nF1: баланс | F2: FPS | F3: телем. 6с | F4: Flow Field",
                11.5f,
                FontStyles.Italic,
                new Color(0.75f, 0.82f, 0.90f, 1f),
                uiFont);

            EcsHudView hudView = canvasGo.AddComponent<EcsHudView>();
            WolfProjectSetupTool.SetSerializedReference(hudView, "_headerText", headerText);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_statsText", statsText);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_formationButtonText", formationBtnText);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_hintText", hintText);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_spawnOneButton", btnSpawn1);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_spawnFiveButton", btnSpawn5);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_spawnFiftyButton", btnSpawn50);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_resetPackButton", btnReset);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_cycleFormationButton", btnFormation);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_selectAllButton", btnSelectAll);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_spawnEnemyButton", btnSpawnEnemy);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_spawnFoodButton", btnSpawnFood);

            SelectionBoxView selectionBoxView = WolfProjectSetupTool.CreateSelectionBox(canvasGo, canvas);
            PerformanceOverlayView perfOverlayView = WolfProjectSetupTool.CreatePerformanceOverlay(canvasGo, uiFont);
            RuntimeBalanceWindowView balanceWindowView = WolfProjectSetupTool.CreateRuntimeBalanceWindow(canvasGo, uiFont);

            return (hudView, selectionBoxView, perfOverlayView, balanceWindowView);
        }

        private static void EnsureSceneInBuildSettings(string scenePath)
        {
            List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            for (int i = 0; i < scenes.Count; i++)
            {
                if (string.Equals(scenes[i].path, scenePath, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            scenes.Add(new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static T LoadRequiredAsset<T>(string path) where T : UnityEngine.Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                throw new InvalidOperationException($"[WolfEcsSceneSetupTool] Required asset not found at '{path}'. Run 'Tools/Wolf Pack/Setup Wolf Assets & Test Scene' first.");
            }

            return asset;
        }

        private static T LoadRequiredComponent<T>(string prefabPath) where T : Component
        {
            GameObject go = LoadRequiredAsset<GameObject>(prefabPath);
            T component = go.GetComponent<T>();
            if (component == null)
            {
                throw new InvalidOperationException($"[WolfEcsSceneSetupTool] Prefab '{prefabPath}' does not contain component '{typeof(T).Name}'.");
            }

            return component;
        }
    }
}
