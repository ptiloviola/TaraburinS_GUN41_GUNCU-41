using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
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
        private const string BakedFurMeshPath = "Assets/_Project/Models/WolfBody_FurData.asset";
        private const string StylizedArtMatPath = "Assets/_Project/Materials/Mat_WolfStylizedArt.mat";
        private const string AnisoCoatMatPath = "Assets/_Project/Materials/Mat_WolfAnisoCoat.mat";
        private const string RealisticFurMatPath = "Assets/_Project/Materials/Mat_WolfRealisticFur.mat";
        private const string WolfEyeMatPath = "Assets/_Project/Materials/Mat_WolfEye.mat";
        private const string AnimatorControllerPath = "Assets/_Project/Animations/WolfAnimatorController.controller";
        private const string WolfEcsPrefabPath = "Assets/_Project/Prefabs/Units/WolfUnitEcs.prefab";
        private const string OrderMarkerPrefabPath = "Assets/_Project/Prefabs/WorldTargets/OrderMarker.prefab";
        private const string HunterSourcePrefabPath = "Assets/GAMWILL/Zombie Shooter Series Farmer Cowboy/Prefab/T_Pose.prefab";
        private const string HunterAnimRoot = "Assets/GAMWILL/Zombie Shooter Series Farmer Cowboy/Animation/";
        private const string HunterMuzzleMatPath = "Assets/GAMWILL/Zombie Shooter Series Farmer Cowboy/Material/Muzzle.mat";
        private const string HunterAnimatorControllerPath = "Assets/_Project/Animations/HunterAnimatorController.controller";
        private const string HunterEcsPrefabPath = "Assets/_Project/Prefabs/WorldTargets/HunterEnemyEcs.prefab";
        private const string BurgerMushroomPrefabPath = "Assets/_Project/Prefabs/WorldTargets/BurgerMushroom.prefab";
        private const string SheepWhiteSourcePrefabPath = "Assets/UrsaAnimation/LOW POLY CUBIC - Goat and Sheep Pack/Prefabs_Standard/SK_Sheep_white.prefab";
        private const string SheepGreySourcePrefabPath = "Assets/UrsaAnimation/LOW POLY CUBIC - Goat and Sheep Pack/Prefabs_Standard/SK_Sheep_dark.prefab";
        private const string SheepAnimRoot = "Assets/UrsaAnimation/LOW POLY CUBIC - Goat and Sheep Pack/Animation/Goat&Sheep/";
        private const string SheepAnimatorControllerPath = "Assets/_Project/Animations/SheepAnimatorController.controller";
        private const string WhiteSheepEcsPrefabPath = "Assets/_Project/Prefabs/WorldTargets/WhiteSheepEcs.prefab";
        private const string GreySheepEcsPrefabPath = "Assets/_Project/Prefabs/WorldTargets/GreySheepEcs.prefab";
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
            GroundDecalView groundDecalPrefab = LoadRequiredComponent<GroundDecalView>(GroundDecalPrefabPath);
            ChunkBurstVfxView chunkBurstVfxPrefab = LoadRequiredComponent<ChunkBurstVfxView>(ChunkBurstVfxPrefabPath);

            WolfEcsView wolfEcsPrefab = CreateOrUpdateWolfEcsPrefab(controller);
            OptimizeGroundDecalPrefab(GroundDecalPrefabPath);
            AnimatorController hunterController = CreateOrUpdateHunterAnimatorController();
            AnimatorController sheepController = CreateOrUpdateSheepAnimatorController();
            AssetDatabase.SaveAssets();

            HunterEcsView hunterEcsPrefab = CreateOrUpdateHunterEcsPrefab(hunterController);
            BurgerMushroomView burgerPrefab = CreateOrUpdateBurgerMushroomPrefab();
            SheepEcsView whiteSheepPrefab = CreateOrUpdateSheepEcsPrefab(SheepWhiteSourcePrefabPath, WhiteSheepEcsPrefabPath, "WhiteSheepEcs", ResourceType.WhiteSheep, sheepController);
            SheepEcsView greySheepPrefab = CreateOrUpdateSheepEcsPrefab(SheepGreySourcePrefabPath, GreySheepEcsPrefabPath, "GreySheepEcs", ResourceType.GreySheep, sheepController);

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
                hunterEcsPrefab,
                burgerPrefab,
                whiteSheepPrefab,
                greySheepPrefab,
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

                // Phase 2.1b: Wire baked fur mesh (UV2=restPos+weight, UV3=restNormal) + WolfCoatVisual (Stylized/AnisoCoat/32-shell LOD + Eye LOD)
                Mesh bakedFurMesh = AssetDatabase.LoadAssetAtPath<Mesh>(BakedFurMeshPath);
                Material anisoCoatMat = AssetDatabase.LoadAssetAtPath<Material>(AnisoCoatMatPath);
                Material stylizedArtMat = AssetDatabase.LoadAssetAtPath<Material>(StylizedArtMatPath);
                Material realisticFurMat = AssetDatabase.LoadAssetAtPath<Material>(RealisticFurMatPath);
                Material wolfEyeMat = AssetDatabase.LoadAssetAtPath<Material>(WolfEyeMatPath);

                SkinnedMeshRenderer bodyRenderer = null;
                SkinnedMeshRenderer eyeRenderer = null;
                SkinnedMeshRenderer[] skinnedRenderers = modelInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int sIdx = 0; sIdx < skinnedRenderers.Length; sIdx++)
                {
                    SkinnedMeshRenderer smr = skinnedRenderers[sIdx];
                    if (smr.name.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        eyeRenderer = smr;
                    }
                    else if (bodyRenderer == null)
                    {
                        bodyRenderer = smr;
                    }
                }

                Material originalBodyMat = bodyRenderer != null ? bodyRenderer.sharedMaterial : null;
                Material originalEyeMat = eyeRenderer != null ? eyeRenderer.sharedMaterial : null;

                if (bodyRenderer != null)
                {
                    if (bakedFurMesh != null)
                    {
                        bodyRenderer.sharedMesh = bakedFurMesh;
                    }
                    else
                    {
                        Debug.LogWarning($"[WolfEcsSceneSetupTool] '{BakedFurMeshPath}' not found. Run 'Tools/Wolf Pack/Setup Wolf Look-Dev Scene' first for optimal fur/coat shaders.");
                    }

                    if (anisoCoatMat != null)
                    {
                        bodyRenderer.sharedMaterial = anisoCoatMat;
                    }
                }

                if (eyeRenderer != null)
                {
                    eyeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    eyeRenderer.receiveShadows = false;
                    eyeRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                    eyeRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                    if (wolfEyeMat != null)
                    {
                        eyeRenderer.sharedMaterial = wolfEyeMat;
                    }
                }

                WolfCoatVisual coatVisual = root.AddComponent<WolfCoatVisual>();
                WolfProjectSetupTool.SetSerializedReference(coatVisual, "_bodyRenderer", bodyRenderer);
                WolfProjectSetupTool.SetSerializedReference(coatVisual, "_eyeRenderer", eyeRenderer);
                WolfProjectSetupTool.SetSerializedReference(coatVisual, "_anisoCoatMaterial", anisoCoatMat);
                WolfProjectSetupTool.SetSerializedReference(coatVisual, "_stylizedArtMaterial", stylizedArtMat);
                WolfProjectSetupTool.SetSerializedReference(coatVisual, "_realisticFurMaterial", realisticFurMat);
                WolfProjectSetupTool.SetSerializedReference(coatVisual, "_originalBodyMaterial", originalBodyMat);
                WolfProjectSetupTool.SetSerializedReference(coatVisual, "_wolfEyeMaterial", wolfEyeMat);
                WolfProjectSetupTool.SetSerializedReference(coatVisual, "_originalEyeMaterial", originalEyeMat);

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
                rankRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                rankRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                WolfRankIndicatorView rankIndicatorView = rankCube.AddComponent<WolfRankIndicatorView>();
                WolfProjectSetupTool.SetSerializedReference(rankIndicatorView, "_cubeRenderer", rankRenderer);

                WorldHealthBarView wolfHealthBar = WolfProjectSetupTool.AttachWorldHealthBar(root.transform, 1.65f, barBgMat, wolfHpFillMat);
                wolfHealthBar.transform.localScale = new Vector3(0.65f, 0.65f, 1f);
                Renderer[] hpRenderers = wolfHealthBar.GetComponentsInChildren<Renderer>(true);
                for (int rIdx = 0; rIdx < hpRenderers.Length; rIdx++)
                {
                    hpRenderers[rIdx].lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                    hpRenderers[rIdx].reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                }

                // Mini red Patrol Flag icon floating above patrolling scouts (hidden by default, no shadows/probes, GPU instanced!)
                Material flagPoleMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_PatrolFlagPole.mat", new Color(0.82f, 0.85f, 0.90f, 1f));
                Material flagClothMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_PatrolFlagRed.mat", new Color(0.92f, 0.16f, 0.14f, 1f));
                EnableGpuInstancing(flagPoleMat);
                EnableGpuInstancing(flagClothMat);
                GameObject patrolFlagIcon = new GameObject("PatrolFlagIndicator");
                patrolFlagIcon.transform.SetParent(root.transform, false);
                patrolFlagIcon.transform.localPosition = new Vector3(0.38f, 2.02f, 0f);
                CreatePrimitivePart(patrolFlagIcon.transform, "MiniPole", PrimitiveType.Cylinder, new Vector3(0f, 0.24f, 0f), Vector3.zero, new Vector3(0.055f, 0.28f, 0.055f), flagPoleMat);
                CreatePrimitivePart(patrolFlagIcon.transform, "MiniCloth", PrimitiveType.Cube, new Vector3(0.20f, 0.39f, 0f), Vector3.zero, new Vector3(0.38f, 0.24f, 0.05f), flagClothMat);
                Renderer[] miniFlagRenderers = patrolFlagIcon.GetComponentsInChildren<Renderer>(true);
                for (int rIdx = 0; rIdx < miniFlagRenderers.Length; rIdx++)
                {
                    miniFlagRenderers[rIdx].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    miniFlagRenderers[rIdx].receiveShadows = false;
                    miniFlagRenderers[rIdx].lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                    miniFlagRenderers[rIdx].reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                }
                patrolFlagIcon.SetActive(false);

                WolfProjectSetupTool.SetSerializedReference(ecsView, "_animatorView", animatorView);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_selectionVisual", selectionVisual);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_rankIndicatorView", rankIndicatorView);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_healthBarView", wolfHealthBar);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_bodyCollider", collider);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_patrolFlagIndicator", patrolFlagIcon);
                WolfProjectSetupTool.SetSerializedReference(ecsView, "_coatVisual", coatVisual);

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
            SheepEcsView whiteSheepPrefab,
            SheepEcsView greySheepPrefab,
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
            HowlWaveDebugView howlWaveDebugView = systemsRoot.AddComponent<HowlWaveDebugView>();
            GameObject wolfPoolContainer = new GameObject("WolfEcsPool");
            wolfPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject markerPoolContainer = new GameObject("OrderMarkerPool");
            markerPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject attackTargetPoolContainer = new GameObject("AttackTargetPool");
            attackTargetPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject resourcePointPoolContainer = new GameObject("ResourcePointPool");
            resourcePointPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject whiteSheepPoolContainer = new GameObject("WhiteSheepPool");
            whiteSheepPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject greySheepPoolContainer = new GameObject("GreySheepPool");
            greySheepPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject decalPoolContainer = new GameObject("GroundDecalPool");
            decalPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject vfxPoolContainer = new GameObject("ChunkBurstVfxPool");
            vfxPoolContainer.transform.SetParent(systemsRoot.transform, false);
            GameObject spawnCenter = new GameObject("SpawnCenter");
            spawnCenter.transform.SetParent(systemsRoot.transform, false);
            spawnCenter.transform.position = new Vector3(0f, 0f, -4f);

            // 3 Hunter Spawn & Escape Portals (North-West, North-East Pen, South-East)
            Transform[] hunterPortals =
            {
                CreateHunterPortal(systemsRoot.transform, "HunterPortal_NorthWest", new Vector3(-54f, 0f, 54f)),
                CreateHunterPortal(systemsRoot.transform, "HunterPortal_NorthEastPen", new Vector3(36f, 0f, 44f)),
                CreateHunterPortal(systemsRoot.transform, "HunterPortal_SouthEast", new Vector3(54f, 0f, -54f))
            };

            // 5 Movable Red Patrol Flags around the arena perimeter (P0.3)
            Transform[] patrolFlags =
            {
                CreatePatrolFlag(systemsRoot.transform, 0, new Vector3(-34f, 0f, -26f)),
                CreatePatrolFlag(systemsRoot.transform, 1, new Vector3(-38f, 0f, 34f)),
                CreatePatrolFlag(systemsRoot.transform, 2, new Vector3(0f, 0f, 42f)),
                CreatePatrolFlag(systemsRoot.transform, 3, new Vector3(38f, 0f, 20f)),
                CreatePatrolFlag(systemsRoot.transform, 4, new Vector3(34f, 0f, -34f))
            };

            // 4. EventSystem (New Input System)
            GameObject eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            eventSystemGo.AddComponent<InputSystemUIInputModule>();

            // 5. HUD Canvas (ECS HUD + ContextActionMenu + SelectionBox + F2 PerformanceOverlay + F1 BalanceWindow)
            TMP_FontAsset uiFont = WolfProjectSetupTool.CreateOrLoadCyrillicFontAsset();
            (Transform wolfLair, LairCounterView lairCounterView) = CreateWolfLair(systemsRoot.transform, new Vector3(0f, 0f, -44f), uiFont);
            (EcsHudView ecsHudView, ContextActionMenuView contextMenuView, SelectionBoxView selectionBoxView, PerformanceOverlayView perfOverlayView, RuntimeBalanceWindowView balanceWindowView) = CreateEcsHudCanvas(uiFont);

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
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_whiteSheepPrefab", whiteSheepPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_whiteSheepPoolContainer", whiteSheepPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_greySheepPrefab", greySheepPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_greySheepPoolContainer", greySheepPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_groundDecalPrefab", groundDecalPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_decalPoolContainer", decalPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_chunkBurstVfxPrefab", chunkBurstVfxPrefab);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_vfxPoolContainer", vfxPoolContainer.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_spawnCenterTransform", spawnCenter.transform);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_lairTransform", wolfLair);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_lairCounterView", lairCounterView);
            SetSerializedTransformArray(ecsInstaller, "_hunterPortalTransforms", hunterPortals);
            SetSerializedTransformArray(ecsInstaller, "_patrolWaypointTransforms", patrolFlags);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_ecsHudView", ecsHudView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_contextActionMenuView", contextMenuView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_selectionBoxView", selectionBoxView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_performanceOverlayView", perfOverlayView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_runtimeBalanceWindowView", balanceWindowView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_flowFieldDebugView", flowFieldDebugView);
            WolfProjectSetupTool.SetSerializedReference(ecsInstaller, "_howlWaveDebugView", howlWaveDebugView);

            sceneContext.Installers = new MonoInstaller[]
            {
                infraInstaller,
                ecsInstaller
            };

            EditorSceneManager.SaveScene(scene, EcsScenePath);
        }

        private static (EcsHudView, ContextActionMenuView, SelectionBoxView, PerformanceOverlayView, RuntimeBalanceWindowView) CreateEcsHudCanvas(TMP_FontAsset uiFont)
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
            Button btnSpawnEnemy = WolfProjectSetupTool.CreateButton(targetRow, "+ Охотник", new Color(0.72f, 0.24f, 0.18f, 1f), uiFont);
            Button btnSpawnFood = WolfProjectSetupTool.CreateButton(targetRow, "+ Бургер", new Color(0.76f, 0.54f, 0.14f, 1f), uiFont);

            Transform sheepRow = WolfProjectSetupTool.CreateButtonRow(panelGo.transform);
            Button btnSpawnWhiteSheep = WolfProjectSetupTool.CreateButton(sheepRow, "+ Белая овца", new Color(0.56f, 0.58f, 0.62f, 1f), uiFont);
            Button btnSpawnGreySheep = WolfProjectSetupTool.CreateButton(sheepRow, "+ Серая овца", new Color(0.32f, 0.35f, 0.40f, 1f), uiFont);

            Transform actionRow = WolfProjectSetupTool.CreateButtonRow(panelGo.transform);
            Button btnSelectAll = WolfProjectSetupTool.CreateButton(actionRow, "Всех (Space)", new Color(0.24f, 0.40f, 0.62f, 1f), uiFont);
            Button btnDismiss = WolfProjectSetupTool.CreateButton(actionRow, "Распустить (Del)", new Color(0.58f, 0.36f, 0.20f, 1f), uiFont);
            Button btnReset = WolfProjectSetupTool.CreateButton(actionRow, "Сброс", new Color(0.52f, 0.18f, 0.22f, 1f), uiFont);

            Transform patrolRow = WolfProjectSetupTool.CreateButtonRow(panelGo.transform);
            Button btnAssignPatrol = WolfProjectSetupTool.CreateButton(patrolRow, "Патруль (P)", new Color(0.76f, 0.20f, 0.18f, 1f), uiFont);
            Button btnCancelPatrol = WolfProjectSetupTool.CreateButton(patrolRow, "Снять патруль (U)", new Color(0.38f, 0.36f, 0.42f, 1f), uiFont);

            Transform modeRow = WolfProjectSetupTool.CreateButtonRow(panelGo.transform);
            Button btnFormation = WolfProjectSetupTool.CreateButton(modeRow, "Строй: Рой (Swarm)", new Color(0.32f, 0.28f, 0.56f, 1f), uiFont);
            TMP_Text formationBtnText = btnFormation.GetComponentInChildren<TMP_Text>();
            Button btnCorpseDespawn = WolfProjectSetupTool.CreateButton(modeRow, "Трупы: лежат", new Color(0.28f, 0.34f, 0.40f, 1f), uiFont);
            TMP_Text corpseDespawnBtnText = btnCorpseDespawn.GetComponentInChildren<TMP_Text>();

            TMP_Text hintText = WolfProjectSetupTool.CreateLabel(
                panelGo.transform,
                "ЛКМ/Рамка: выбор | Space: всех | V: орбита волка | K: урон\nПКМ: строй/атака/еда | F: атака-ход | F1-F5: баланс/оверлеи",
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
            WolfProjectSetupTool.SetSerializedReference(hudView, "_spawnWhiteSheepButton", btnSpawnWhiteSheep);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_spawnGreySheepButton", btnSpawnGreySheep);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_dismissSelectedButton", btnDismiss);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_assignPatrolButton", btnAssignPatrol);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_cancelPatrolButton", btnCancelPatrol);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_toggleCorpseDespawnButton", btnCorpseDespawn);
            WolfProjectSetupTool.SetSerializedReference(hudView, "_corpseDespawnButtonText", corpseDespawnBtnText);

            ContextActionMenuView contextMenuView = CreateContextActionMenu(canvasGo, uiFont);
            SelectionBoxView selectionBoxView = WolfProjectSetupTool.CreateSelectionBox(canvasGo, canvas);
            PerformanceOverlayView perfOverlayView = WolfProjectSetupTool.CreatePerformanceOverlay(canvasGo, uiFont);
            RuntimeBalanceWindowView balanceWindowView = WolfProjectSetupTool.CreateRuntimeBalanceWindow(canvasGo, uiFont);

            return (hudView, contextMenuView, selectionBoxView, perfOverlayView, balanceWindowView);
        }

        private static AnimatorController CreateOrUpdateHunterAnimatorController()
        {
            AnimatorController existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(HunterAnimatorControllerPath);
            if (existing != null && existing.layers != null && existing.layers.Length > 0
                && existing.layers[0].stateMachine != null && existing.layers[0].stateMachine.states.Length >= 6)
            {
                return existing;
            }

            EnsureClipLoopSetting(HunterAnimRoot + "Idle_Gun.fbx", true);
            EnsureClipLoopSetting(HunterAnimRoot + "Run_Front.fbx", true);
            EnsureClipLoopSetting(HunterAnimRoot + "Run_Back.fbx", true);
            EnsureClipLoopSetting(HunterAnimRoot + "Run_Shooter.fbx", true);
            EnsureClipLoopSetting(HunterAnimRoot + "Run_Damage.fbx", false);
            EnsureClipLoopSetting(HunterAnimRoot + "Death.fbx", false);

            if (existing != null)
            {
                AssetDatabase.DeleteAsset(HunterAnimatorControllerPath);
            }

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(HunterAnimatorControllerPath);
            AnimatorStateMachine sm = controller.layers[0].stateMachine;

            AnimatorState idle = AddHunterState(sm, "Idle_Gun", LoadFirstClipFromFbx(HunterAnimRoot + "Idle_Gun.fbx"), new Vector3(240f, 60f, 0f));
            AddHunterState(sm, "Run_Front", LoadFirstClipFromFbx(HunterAnimRoot + "Run_Front.fbx"), new Vector3(240f, 130f, 0f));
            AddHunterState(sm, "Run_Back", LoadFirstClipFromFbx(HunterAnimRoot + "Run_Back.fbx"), new Vector3(240f, 200f, 0f));
            AddHunterState(sm, "Run_Shooter", LoadFirstClipFromFbx(HunterAnimRoot + "Run_Shooter.fbx"), new Vector3(480f, 60f, 0f));
            AddHunterState(sm, "Run_Damage", LoadFirstClipFromFbx(HunterAnimRoot + "Run_Damage.fbx"), new Vector3(480f, 130f, 0f));
            AddHunterState(sm, "Death", LoadFirstClipFromFbx(HunterAnimRoot + "Death.fbx"), new Vector3(480f, 200f, 0f));
            sm.defaultState = idle;

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(HunterAnimatorControllerPath, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<AnimatorController>(HunterAnimatorControllerPath);
        }

        private static HunterEcsView CreateOrUpdateHunterEcsPrefab(AnimatorController hunterController)
        {
            GameObject sourcePrefab = LoadRequiredAsset<GameObject>(HunterSourcePrefabPath);
            Material muzzleMat = AssetDatabase.LoadAssetAtPath<Material>(HunterMuzzleMatPath);
            Material barBgMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarBg.mat", new Color(0.12f, 0.12f, 0.14f, 1f));
            Material barFillMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarRed.mat", new Color(0.95f, 0.24f, 0.24f, 1f));
            Material tracerMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HunterTracer.mat", new Color(1.0f, 0.85f, 0.28f, 1f));

            GameObject root = new GameObject("HunterEnemyEcs");
            try
            {
                CapsuleCollider collider = root.AddComponent<CapsuleCollider>();
                collider.center = new Vector3(0f, 1.05f, 0f);
                collider.radius = 0.65f;
                collider.height = 2.1f;

                NavMeshAgent navAgent = root.AddComponent<NavMeshAgent>();
                navAgent.radius = 0.55f;
                navAgent.height = 2.0f;
                navAgent.speed = 4.4f;
                navAgent.angularSpeed = 540f;
                navAgent.acceleration = 18f;
                navAgent.stoppingDistance = 0.25f;
                navAgent.autoBraking = false;
                navAgent.updateRotation = false;
                navAgent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;

                GameObject modelInstance = (GameObject)PrefabUtility.InstantiatePrefab(sourcePrefab);
                modelInstance.name = "CowboyModel";
                modelInstance.transform.SetParent(root.transform, false);
                modelInstance.transform.localPosition = Vector3.zero;
                modelInstance.transform.localRotation = Quaternion.identity;
                modelInstance.transform.localScale = Vector3.one * 1.18f;

                Animator animator = modelInstance.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = modelInstance.AddComponent<Animator>();
                }

                animator.runtimeAnimatorController = hunterController;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform muzzleBone = FindChildRecursive(modelInstance.transform, "Muzzle_Bone");
                GameObject muzzlePointGo = new GameObject("MuzzlePoint");
                if (muzzleBone != null)
                {
                    muzzlePointGo.transform.SetParent(muzzleBone, false);
                    muzzlePointGo.transform.localPosition = Vector3.zero;
                }
                else
                {
                    muzzlePointGo.transform.SetParent(root.transform, false);
                    muzzlePointGo.transform.localPosition = new Vector3(0.2f, 1.25f, 0.95f);
                }

                GameObject muzzleFlash = GameObject.CreatePrimitive(PrimitiveType.Quad);
                muzzleFlash.name = "MuzzleFlash";
                // Parent under root (scale 1.0) instead of Muzzle_Bone (scale 0.001 in FBX) so flash stays visible!
                muzzleFlash.transform.SetParent(root.transform, false);
                muzzleFlash.transform.localPosition = new Vector3(0.2f, 1.25f, 0.95f);
                muzzleFlash.transform.localScale = Vector3.one * 0.55f;
                UnityEngine.Object.DestroyImmediate(muzzleFlash.GetComponent<Collider>());
                Renderer flashRenderer = muzzleFlash.GetComponent<Renderer>();
                flashRenderer.sharedMaterial = muzzleMat != null ? muzzleMat : tracerMat;
                flashRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                flashRenderer.receiveShadows = false;
                muzzleFlash.SetActive(false);

                GameObject tracerGo = new GameObject("BulletTracer");
                tracerGo.transform.SetParent(root.transform, false);
                LineRenderer tracerLine = tracerGo.AddComponent<LineRenderer>();
                tracerLine.useWorldSpace = true;
                tracerLine.positionCount = 2;
                tracerLine.startWidth = 0.09f;
                tracerLine.endWidth = 0.03f;
                tracerLine.sharedMaterial = tracerMat;
                tracerLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                tracerLine.receiveShadows = false;
                tracerLine.enabled = false;

                WorldHealthBarView healthBar = WolfProjectSetupTool.AttachWorldHealthBar(root.transform, 2.55f, barBgMat, barFillMat);
                HunterEcsView hunterView = root.AddComponent<HunterEcsView>();
                WolfProjectSetupTool.SetSerializedReference(hunterView, "_healthBarView", healthBar);
                WolfProjectSetupTool.SetSerializedReference(hunterView, "_animator", animator);
                WolfProjectSetupTool.SetSerializedReference(hunterView, "_muzzlePoint", muzzlePointGo.transform);
                WolfProjectSetupTool.SetSerializedReference(hunterView, "_muzzleFlashObject", muzzleFlash);
                WolfProjectSetupTool.SetSerializedReference(hunterView, "_tracerLine", tracerLine);
                WolfProjectSetupTool.SetSerializedReference(hunterView, "_bodyCollider", collider);
                WolfProjectSetupTool.SetSerializedReference(hunterView, "_navMeshAgent", navAgent);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, HunterEcsPrefabPath);
                return saved.GetComponent<HunterEcsView>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static ContextActionMenuView CreateContextActionMenu(GameObject canvasGo, TMP_FontAsset uiFont)
        {
            GameObject menuPanel = new GameObject("ContextActionMenu");
            menuPanel.transform.SetParent(canvasGo.transform, false);

            RectTransform rect = menuPanel.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 0f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(215f, 112f);

            Image bg = menuPanel.AddComponent<Image>();
            bg.color = new Color(0.06f, 0.08f, 0.13f, 0.94f);

            VerticalLayoutGroup layout = menuPanel.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(8, 8, 8, 8);
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            ContentSizeFitter fitter = menuPanel.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            TMP_Text titleText = WolfProjectSetupTool.CreateLabel(menuPanel.transform, "Действие", 13.5f, FontStyles.Bold, new Color(0.95f, 0.85f, 0.45f, 1f), uiFont);
            Button eatButton = WolfProjectSetupTool.CreateButton(menuPanel.transform, "Съесть", new Color(0.24f, 0.54f, 0.24f, 1f), uiFont);
            Button carryButton = WolfProjectSetupTool.CreateButton(menuPanel.transform, "Нести в Логово", new Color(0.24f, 0.36f, 0.64f, 1f), uiFont);

            ContextActionMenuView view = canvasGo.AddComponent<ContextActionMenuView>();
            WolfProjectSetupTool.SetSerializedReference(view, "_panelRect", rect);
            WolfProjectSetupTool.SetSerializedReference(view, "_titleText", titleText);
            WolfProjectSetupTool.SetSerializedReference(view, "_eatButton", eatButton);
            WolfProjectSetupTool.SetSerializedReference(view, "_eatButtonText", eatButton.GetComponentInChildren<TMP_Text>());
            WolfProjectSetupTool.SetSerializedReference(view, "_carryButton", carryButton);
            WolfProjectSetupTool.SetSerializedReference(view, "_carryButtonText", carryButton.GetComponentInChildren<TMP_Text>());

            menuPanel.SetActive(false);
            return view;
        }

        private static BurgerMushroomView CreateOrUpdateBurgerMushroomPrefab()
        {
            Material stemMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_BurgerStem.mat", new Color(0.90f, 0.85f, 0.72f, 1f));
            Material bunMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_BurgerBun.mat", new Color(0.86f, 0.58f, 0.20f, 1f));
            Material pattyMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_BurgerPatty.mat", new Color(0.38f, 0.17f, 0.08f, 1f));
            Material lettuceMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_BurgerLettuce.mat", new Color(0.22f, 0.70f, 0.22f, 1f));
            Material cheeseMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_BurgerCheese.mat", new Color(0.98f, 0.78f, 0.12f, 1f));
            Material sesameMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_BurgerSesame.mat", new Color(0.98f, 0.94f, 0.78f, 1f));
            EnableGpuInstancing(stemMat);
            EnableGpuInstancing(bunMat);
            EnableGpuInstancing(pattyMat);
            EnableGpuInstancing(lettuceMat);
            EnableGpuInstancing(cheeseMat);
            EnableGpuInstancing(sesameMat);
            Material barBgMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarBg.mat", new Color(0.12f, 0.12f, 0.14f, 1f));
            Material barFillMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarGold.mat", new Color(0.96f, 0.76f, 0.18f, 1f));

            GameObject root = new GameObject("BurgerMushroom");
            try
            {
                SphereCollider collider = root.AddComponent<SphereCollider>();
                collider.center = new Vector3(0f, 0.65f, 0f);
                collider.radius = 0.88f;

                GameObject visualRoot = new GameObject("VisualRoot");
                visualRoot.transform.SetParent(root.transform, false);

                // Mushroom stem sprouting from snow
                CreatePrimitivePart(visualRoot.transform, "Stem", PrimitiveType.Cylinder, new Vector3(0f, 0.16f, 0f), Vector3.zero, new Vector3(0.42f, 0.16f, 0.42f), stemMat);
                // Bottom golden bun
                CreatePrimitivePart(visualRoot.transform, "BunBottom", PrimitiveType.Cylinder, new Vector3(0f, 0.36f, 0f), Vector3.zero, new Vector3(1.18f, 0.11f, 1.18f), bunMat);
                // Juicy beef patty
                CreatePrimitivePart(visualRoot.transform, "Patty", PrimitiveType.Cylinder, new Vector3(0f, 0.54f, 0f), Vector3.zero, new Vector3(1.24f, 0.10f, 1.24f), pattyMat);
                // Crisp lettuce leaf
                CreatePrimitivePart(visualRoot.transform, "Lettuce", PrimitiveType.Cube, new Vector3(0f, 0.67f, 0f), new Vector3(0f, 22f, 0f), new Vector3(1.14f, 0.08f, 1.14f), lettuceMat);
                // Melted cheddar cheese slice
                CreatePrimitivePart(visualRoot.transform, "Cheese", PrimitiveType.Cube, new Vector3(0f, 0.74f, 0f), new Vector3(0f, 67f, 0f), new Vector3(1.06f, 0.06f, 1.06f), cheeseMat);
                // Domed top bun
                CreatePrimitivePart(visualRoot.transform, "BunTop", PrimitiveType.Sphere, new Vector3(0f, 0.84f, 0f), Vector3.zero, new Vector3(1.22f, 0.56f, 1.22f), bunMat);
                // Sesame seeds on top
                CreatePrimitivePart(visualRoot.transform, "Sesame_1", PrimitiveType.Cube, new Vector3(0.22f, 1.09f, 0.16f), new Vector3(12f, 20f, -15f), new Vector3(0.10f, 0.04f, 0.06f), sesameMat);
                CreatePrimitivePart(visualRoot.transform, "Sesame_2", PrimitiveType.Cube, new Vector3(-0.24f, 1.08f, 0.12f), new Vector3(10f, -35f, 18f), new Vector3(0.10f, 0.04f, 0.06f), sesameMat);
                CreatePrimitivePart(visualRoot.transform, "Sesame_3", PrimitiveType.Cube, new Vector3(0.04f, 1.11f, -0.22f), new Vector3(-16f, 45f, 0f), new Vector3(0.10f, 0.04f, 0.06f), sesameMat);
                CreatePrimitivePart(visualRoot.transform, "Sesame_4", PrimitiveType.Cube, new Vector3(-0.18f, 1.07f, -0.20f), new Vector3(-14f, -18f, 14f), new Vector3(0.10f, 0.04f, 0.06f), sesameMat);
                CreatePrimitivePart(visualRoot.transform, "Sesame_5", PrimitiveType.Cube, new Vector3(0.26f, 1.06f, -0.14f), new Vector3(-10f, 70f, -16f), new Vector3(0.10f, 0.04f, 0.06f), sesameMat);

                WorldHealthBarView healthBar = WolfProjectSetupTool.AttachWorldHealthBar(root.transform, 1.75f, barBgMat, barFillMat);
                BurgerMushroomView view = root.AddComponent<BurgerMushroomView>();
                WolfProjectSetupTool.SetSerializedReference(view, "_healthBarView", healthBar);
                WolfProjectSetupTool.SetSerializedReference(view, "_visualRoot", visualRoot.transform);
                WolfProjectSetupTool.SetSerializedReference(view, "_bodyCollider", collider);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, BurgerMushroomPrefabPath);
                return saved.GetComponent<BurgerMushroomView>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static AnimatorController CreateOrUpdateSheepAnimatorController()
        {
            AnimatorController existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(SheepAnimatorControllerPath);
            if (existing != null && existing.layers != null && existing.layers.Length > 0
                && existing.layers[0].stateMachine != null && existing.layers[0].stateMachine.states.Length >= 4)
            {
                return existing;
            }

            EnsureClipLoopSetting(SheepAnimRoot + "GoatSheep_Idle.fbx", true);
            EnsureClipLoopSetting(SheepAnimRoot + "GoatSheep_Walk_Forward.fbx", true);
            EnsureClipLoopSetting(SheepAnimRoot + "GoatSheep_Eating.fbx", true);
            EnsureClipLoopSetting(SheepAnimRoot + "GoatSheep_Death.fbx", false);

            if (existing != null)
            {
                AssetDatabase.DeleteAsset(SheepAnimatorControllerPath);
            }

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(SheepAnimatorControllerPath);
            AnimatorStateMachine sm = controller.layers[0].stateMachine;

            AnimatorState idle = AddHunterState(sm, "Idle", LoadFirstClipFromFbx(SheepAnimRoot + "GoatSheep_Idle.fbx"), new Vector3(240f, 60f, 0f));
            AddHunterState(sm, "Walk", LoadFirstClipFromFbx(SheepAnimRoot + "GoatSheep_Walk_Forward.fbx"), new Vector3(240f, 130f, 0f));
            AddHunterState(sm, "Eat", LoadFirstClipFromFbx(SheepAnimRoot + "GoatSheep_Eating.fbx"), new Vector3(240f, 200f, 0f));
            AddHunterState(sm, "Death", LoadFirstClipFromFbx(SheepAnimRoot + "GoatSheep_Death.fbx"), new Vector3(480f, 60f, 0f));
            sm.defaultState = idle;

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(SheepAnimatorControllerPath, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<AnimatorController>(SheepAnimatorControllerPath);
        }

        private static SheepEcsView CreateOrUpdateSheepEcsPrefab(
            string sourcePrefabPath,
            string targetPrefabPath,
            string prefabName,
            ResourceType sheepType,
            AnimatorController sheepController)
        {
            GameObject sourcePrefab = LoadRequiredAsset<GameObject>(sourcePrefabPath);
            Material barBgMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarBg.mat", new Color(0.12f, 0.12f, 0.14f, 1f));
            Material barFillMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarGold.mat", new Color(0.96f, 0.76f, 0.18f, 1f));

            GameObject root = new GameObject(prefabName);
            try
            {
                CapsuleCollider collider = root.AddComponent<CapsuleCollider>();
                collider.center = new Vector3(0f, 0.55f, 0f);
                collider.radius = 0.62f;
                collider.height = 1.25f;

                GameObject visualRoot = new GameObject("VisualRoot");
                visualRoot.transform.SetParent(root.transform, false);

                GameObject modelInstance = (GameObject)PrefabUtility.InstantiatePrefab(sourcePrefab);
                PrefabUtility.UnpackPrefabInstance(modelInstance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                modelInstance.name = "SheepModel";
                modelInstance.transform.SetParent(visualRoot.transform, false);
                modelInstance.transform.localPosition = Vector3.zero;
                modelInstance.transform.localRotation = Quaternion.identity;
                modelInstance.transform.localScale = Vector3.one * 1.15f;

                // Strip demo MonoBehaviours from Goat&Sheep pack (e.g. UrsaAnimation.AnimationController) that hijack Animator!
                MonoBehaviour[] packScripts = modelInstance.GetComponentsInChildren<MonoBehaviour>(true);
                for (int s = 0; s < packScripts.Length; s++)
                {
                    if (packScripts[s] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(packScripts[s]);
                    }
                }

                Animator animator = modelInstance.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = modelInstance.AddComponent<Animator>();
                }

                animator.runtimeAnimatorController = sheepController;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                WorldHealthBarView healthBar = WolfProjectSetupTool.AttachWorldHealthBar(root.transform, 1.55f, barBgMat, barFillMat);
                healthBar.transform.localScale = new Vector3(0.68f, 0.68f, 1f);

                SheepEcsView view = root.AddComponent<SheepEcsView>();
                WolfProjectSetupTool.SetSerializedReference(view, "_healthBarView", healthBar);
                WolfProjectSetupTool.SetSerializedReference(view, "_animator", animator);
                WolfProjectSetupTool.SetSerializedReference(view, "_visualRoot", visualRoot.transform);
                WolfProjectSetupTool.SetSerializedReference(view, "_bodyCollider", collider);

                SerializedObject so = new SerializedObject(view);
                SerializedProperty typeProp = so.FindProperty("_sheepType");
                if (typeProp != null)
                {
                    typeProp.enumValueIndex = (int)sheepType;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, targetPrefabPath);
                return saved.GetComponent<SheepEcsView>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static (Transform, LairCounterView) CreateWolfLair(Transform parent, Vector3 worldPosition, TMP_FontAsset uiFont)
        {
            Material rockMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_LairRock.mat", new Color(0.32f, 0.35f, 0.42f, 1f));
            Material snowCapMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_LairSnowCap.mat", new Color(0.88f, 0.94f, 0.99f, 1f));
            Material darkInteriorMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_LairCaveDark.mat", new Color(0.08f, 0.08f, 0.11f, 1f));
            Material emberMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_LairEmber.mat", new Color(1.0f, 0.56f, 0.14f, 1f));

            GameObject lair = new GameObject("WolfLair");
            lair.transform.SetParent(parent, false);
            lair.transform.position = worldPosition;
            lair.transform.rotation = Quaternion.identity;
            lair.transform.localScale = Vector3.one * 1.55f;

            // Low-poly rocky cave arch + snowy cap + cozy warm beacon fire pit (no colliders to keep NavMesh clean)
            CreatePrimitivePart(lair.transform, "Rock_Left", PrimitiveType.Cube, new Vector3(-2.1f, 1.3f, 0.2f), new Vector3(0f, 14f, -12f), new Vector3(1.8f, 2.8f, 2.8f), rockMat);
            CreatePrimitivePart(lair.transform, "Rock_Right", PrimitiveType.Cube, new Vector3(2.1f, 1.3f, 0.2f), new Vector3(0f, -18f, 12f), new Vector3(1.8f, 2.8f, 2.8f), rockMat);
            CreatePrimitivePart(lair.transform, "Rock_Back", PrimitiveType.Cube, new Vector3(0f, 1.5f, -1.6f), new Vector3(8f, 0f, 0f), new Vector3(4.8f, 3.2f, 1.6f), rockMat);
            CreatePrimitivePart(lair.transform, "Rock_Roof", PrimitiveType.Cube, new Vector3(0f, 2.85f, -0.2f), new Vector3(-6f, 0f, 0f), new Vector3(5.2f, 1.2f, 3.8f), rockMat);
            CreatePrimitivePart(lair.transform, "SnowCap", PrimitiveType.Cube, new Vector3(0f, 3.45f, -0.2f), new Vector3(-6f, 0f, 0f), new Vector3(4.9f, 0.45f, 3.5f), snowCapMat);
            CreatePrimitivePart(lair.transform, "CaveInterior", PrimitiveType.Cube, new Vector3(0f, 1.15f, -0.35f), Vector3.zero, new Vector3(2.9f, 2.2f, 1.8f), darkInteriorMat);
            CreatePrimitivePart(lair.transform, "LairBeacon", PrimitiveType.Sphere, new Vector3(0f, 0.42f, 2.35f), Vector3.zero, new Vector3(0.85f, 0.45f, 0.85f), emberMat);

            // Floating semi-transparent world-space resource counter above the Lair roof
            GameObject counterRoot = new GameObject("LairCounterBillboard");
            counterRoot.transform.SetParent(lair.transform, false);
            counterRoot.transform.localPosition = new Vector3(0f, 5.1f, 0f);
            counterRoot.transform.localScale = Vector3.one * 0.014f;

            Canvas worldCanvas = counterRoot.AddComponent<Canvas>();
            worldCanvas.renderMode = RenderMode.WorldSpace;
            RectTransform canvasRect = counterRoot.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(760f, 118f);

            Image panelBg = counterRoot.AddComponent<Image>();
            panelBg.color = new Color(0.06f, 0.09f, 0.14f, 0.58f);

            GameObject textGo = new GameObject("CounterText");
            textGo.transform.SetParent(counterRoot.transform, false);
            RectTransform textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(24f, 12f);
            textRect.offsetMax = new Vector2(-24f, -12f);

            TextMeshProUGUI tmp = textGo.AddComponent<TextMeshProUGUI>();
            tmp.font = uiFont;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 14f;
            tmp.fontSizeMax = 25f;
            tmp.fontSize = 24f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.color = new Color(1f, 0.96f, 0.80f, 1f);
            tmp.text = "ЛОГОВО\nБургеры: 0  |  Белые овцы: 0  |  Серые овцы: 0";

            LairCounterView counterView = counterRoot.AddComponent<LairCounterView>();
            WolfProjectSetupTool.SetSerializedReference(counterView, "_counterText", tmp);

            return (lair.transform, counterView);
        }

        private static void CreatePrimitivePart(
            Transform parent,
            string name,
            PrimitiveType type,
            Vector3 localPos,
            Vector3 localEuler,
            Vector3 localScale,
            Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
        }

        private static Transform CreatePatrolFlag(Transform parent, int waypointIndex, Vector3 worldPosition)
        {
            Material poleMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_PatrolFlagPole.mat", new Color(0.82f, 0.85f, 0.90f, 1f));
            Material clothMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_PatrolFlagRed.mat", new Color(0.92f, 0.16f, 0.14f, 1f));
            Material hoverClothMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_PatrolFlagHover.mat", new Color(1.0f, 0.78f, 0.16f, 1f));
            Material ghostMat = CreateOrLoadTransparentGhostMaterial("Assets/_Project/Materials/Mat_PatrolFlagGhost.mat", new Color(1.0f, 0.38f, 0.32f, 0.45f));

            Vector3 sampledPos = NavMeshQueryHelper.SampleNavMeshOrFallback(worldPosition, worldPosition);

            GameObject root = new GameObject($"PatrolFlag_{waypointIndex + 1}");
            root.transform.SetParent(parent, false);
            root.transform.position = sampledPos;

            CapsuleCollider triggerCol = root.AddComponent<CapsuleCollider>();
            triggerCol.isTrigger = true;
            triggerCol.center = new Vector3(0f, 1.8f, 0f);
            triggerCol.radius = 0.95f;
            triggerCol.height = 3.8f;

            GameObject visualRoot = new GameObject("VisualRoot");
            visualRoot.transform.SetParent(root.transform, false);

            // Glowing hover contour ring at flag base (shown on mouseover)
            GameObject hoverRing = new GameObject("HoverRing");
            hoverRing.transform.SetParent(root.transform, false);
            hoverRing.transform.localPosition = new Vector3(0f, 0.12f, 0f);
            LineRenderer hoverLine = hoverRing.AddComponent<LineRenderer>();
            hoverLine.sharedMaterial = hoverClothMat;
            hoverLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            hoverLine.receiveShadows = false;
            WolfSelectionVisual.BuildHollowRingGeometry(hoverLine, 1.15f, 0.11f);
            hoverRing.SetActive(false);

            GameObject baseGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            baseGo.name = "PoleBase";
            baseGo.transform.SetParent(visualRoot.transform, false);
            baseGo.transform.localPosition = new Vector3(0f, 0.10f, 0f);
            baseGo.transform.localScale = new Vector3(0.72f, 0.10f, 0.72f);
            UnityEngine.Object.DestroyImmediate(baseGo.GetComponent<Collider>());
            Renderer baseR = baseGo.GetComponent<Renderer>();
            baseR.sharedMaterial = poleMat;

            GameObject poleGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            poleGo.name = "Pole";
            poleGo.transform.SetParent(visualRoot.transform, false);
            poleGo.transform.localPosition = new Vector3(0f, 1.75f, 0f);
            poleGo.transform.localScale = new Vector3(0.14f, 1.75f, 0.14f);
            UnityEngine.Object.DestroyImmediate(poleGo.GetComponent<Collider>());
            Renderer poleR = poleGo.GetComponent<Renderer>();
            poleR.sharedMaterial = poleMat;

            GameObject clothGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clothGo.name = "FlagCloth";
            clothGo.transform.SetParent(visualRoot.transform, false);
            clothGo.transform.localPosition = new Vector3(0.75f, 2.95f, 0f);
            clothGo.transform.localScale = new Vector3(1.45f, 0.85f, 0.08f);
            UnityEngine.Object.DestroyImmediate(clothGo.GetComponent<Collider>());
            Renderer clothR = clothGo.GetComponent<Renderer>();
            clothR.sharedMaterial = clothMat;

            PatrolFlagView flagView = root.AddComponent<PatrolFlagView>();
            SerializedObject so = new SerializedObject(flagView);
            so.FindProperty("_waypointIndex").intValue = waypointIndex;
            so.FindProperty("_visualRoot").objectReferenceValue = visualRoot.transform;
            so.FindProperty("_hoverHighlightRing").objectReferenceValue = hoverRing;
            so.FindProperty("_normalPoleMaterial").objectReferenceValue = poleMat;
            so.FindProperty("_normalClothMaterial").objectReferenceValue = clothMat;
            so.FindProperty("_hoverClothMaterial").objectReferenceValue = hoverClothMat;
            so.FindProperty("_draggingGhostMaterial").objectReferenceValue = ghostMat;
            SerializedProperty rendProp = so.FindProperty("_flagRenderers");
            rendProp.arraySize = 3;
            rendProp.GetArrayElementAtIndex(0).objectReferenceValue = baseR;
            rendProp.GetArrayElementAtIndex(1).objectReferenceValue = poleR;
            rendProp.GetArrayElementAtIndex(2).objectReferenceValue = clothR;
            so.ApplyModifiedPropertiesWithoutUndo();

            return root.transform;
        }

        private static Material CreateOrLoadTransparentGhostMaterial(string path, Color color)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader shader = Shader.Find("Standard");
                mat = new Material(shader);
                mat.SetFloat("_Mode", 3f); // Transparent
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.EnableKeyword("_ALPHABLEND_ON");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = 3000;
                mat.color = color;
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.color = color;
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static Transform CreateHunterPortal(Transform parent, string portalName, Vector3 worldPosition)
        {
            Material frameMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HunterPortalFrame.mat", new Color(0.22f, 0.14f, 0.10f, 1f));
            Material glowMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HunterPortalGlow.mat", new Color(0.88f, 0.24f, 0.12f, 1f));

            GameObject portal = new GameObject(portalName);
            portal.transform.SetParent(parent, false);
            portal.transform.position = worldPosition;
            portal.transform.rotation = Quaternion.LookRotation(new Vector3(-worldPosition.x, 0f, -worldPosition.z).normalized, Vector3.up);

            CreatePortalBox(portal.transform, "Pillar_Left", new Vector3(-1.45f, 1.8f, 0f), new Vector3(0.45f, 3.6f, 0.55f), frameMat);
            CreatePortalBox(portal.transform, "Pillar_Right", new Vector3(1.45f, 1.8f, 0f), new Vector3(0.45f, 3.6f, 0.55f), frameMat);
            CreatePortalBox(portal.transform, "Arch_Top", new Vector3(0f, 3.65f, 0f), new Vector3(3.45f, 0.55f, 0.65f), frameMat);
            CreatePortalBox(portal.transform, "PortalEnergy", new Vector3(0f, 1.75f, 0f), new Vector3(2.45f, 3.25f, 0.12f), glowMat);

            return portal.transform;
        }

        private static void SetSerializedTransformArray(UnityEngine.Object target, string propertyName, Transform[] values)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop != null && prop.isArray)
            {
                prop.arraySize = values.Length;
                for (int i = 0; i < values.Length; i++)
                {
                    prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
                }

                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void CreatePortalBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.receiveShadows = false;
        }

        private static void EnsureClipLoopSetting(string fbxPath, bool shouldLoop)
        {
            ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null)
            {
                return;
            }

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
            {
                clips = importer.defaultClipAnimations;
            }

            bool changed = false;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i].loopTime != shouldLoop)
                {
                    clips[i].loopTime = shouldLoop;
                    changed = true;
                }
            }

            if (changed)
            {
                importer.clipAnimations = clips;
                importer.SaveAndReimport();
            }
        }

        private static AnimationClip LoadFirstClipFromFbx(string fbxPath)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    return clip;
                }
            }

            throw new InvalidOperationException($"[WolfEcsSceneSetupTool] No AnimationClip found inside '{fbxPath}'.");
        }

        private static AnimatorState AddHunterState(AnimatorStateMachine sm, string stateName, AnimationClip clip, Vector3 pos)
        {
            AnimatorState state = sm.AddState(stateName, pos);
            state.motion = clip;
            return state;
        }

        private static Transform FindChildRecursive(Transform root, string targetName)
        {
            if (root == null) return null;
            if (string.Equals(root.name, targetName, StringComparison.OrdinalIgnoreCase)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindChildRecursive(root.GetChild(i), targetName);
                if (found != null) return found;
            }

            return null;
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

        private static void EnableGpuInstancing(Material mat)
        {
            if (mat != null && !mat.enableInstancing)
            {
                mat.enableInstancing = true;
                EditorUtility.SetDirty(mat);
            }
        }

        private static void OptimizeGroundDecalPrefab(string prefabPath)
        {
            GameObject prefabContents = PrefabUtility.LoadPrefabContents(prefabPath);
            if (prefabContents == null)
            {
                return;
            }

            try
            {
                bool changed = false;
                Renderer[] renderers = prefabContents.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)
                    {
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        changed = true;
                    }
                    if (r.receiveShadows)
                    {
                        r.receiveShadows = false;
                        changed = true;
                    }
                    if (r.lightProbeUsage != UnityEngine.Rendering.LightProbeUsage.Off)
                    {
                        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                        changed = true;
                    }
                    if (r.reflectionProbeUsage != UnityEngine.Rendering.ReflectionProbeUsage.Off)
                    {
                        r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                        changed = true;
                    }

                    EnableGpuInstancing(r.sharedMaterial);
                }

                if (changed)
                {
                    PrefabUtility.SaveAsPrefabAsset(prefabContents, prefabPath);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabContents);
            }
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
