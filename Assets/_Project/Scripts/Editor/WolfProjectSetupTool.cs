using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using WolfPack.Input;
using WolfPack.Installers;
using WolfPack.Movement;
using WolfPack.UI.Views;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Editor
{
    public static class WolfProjectSetupTool
    {
        private const string WolfFbxPath = "Assets/_Project/Models/toon-wolf-animated/source/Wolf.fbx";
        private const string AnimatorControllerPath = "Assets/_Project/Animations/WolfAnimatorController.controller";
        private const string GroupSettingsPath = "Assets/_Project/Settings/Movement/GroupMovementSettings.asset";
        private const string CrowdSteeringSettingsPath = "Assets/_Project/Settings/Movement/CrowdSteeringSettings.asset";
        private const string WolfSettingsPath = "Assets/_Project/Settings/Units/WolfUnitSettings.asset";
        private const string WorldTargetsSettingsPath = "Assets/_Project/Settings/World/WorldTargetsSettings.asset";
        private const string PackSpawnSettingsPath = "Assets/_Project/Settings/Spawning/PackSpawnSettings.asset";
        private const string CameraSettingsPath = "Assets/_Project/Settings/Camera/RtsCameraSettings.asset";
        private const string InputSettingsPath = "Assets/_Project/Settings/Input/InputSettings.asset";
        private const string WolfPrefabPath = "Assets/_Project/Prefabs/Units/WolfUnit.prefab";
        private const string OrderMarkerPrefabPath = "Assets/_Project/Prefabs/WorldTargets/OrderMarker.prefab";
        private const string FormationSlotPrefabPath = "Assets/_Project/Prefabs/WorldTargets/FormationSlotMarker.prefab";
        private const string AttackTargetPrefabPath = "Assets/_Project/Prefabs/WorldTargets/AttackTarget.prefab";
        private const string ResourcePointPrefabPath = "Assets/_Project/Prefabs/WorldTargets/ResourcePoint.prefab";
        private const string TestScenePath = "Assets/_Project/Scenes/WolfPackTestScene.unity";
        private const string SourceTtfFontPath = "Assets/TextMesh Pro/Fonts/LiberationSans.ttf";
        private const string CyrillicFontAssetPath = "Assets/_Project/Fonts/WolfPack_Cyrillic_SDF.asset";

        private static readonly string[] LoopingClipShortNames =
        {
            "A Wait",
            "Move_Walk",
            "Move_Walk_Curve_L",
            "Move_Walk_Curve_R",
            "Move_Trot",
            "Move_Trot_Curve_L",
            "Move_Trot_Curve_R",
            "Move_Run",
            "Move_Run_Curve_L",
            "Move_Run_Curve_R",
            "Eat"
        };

        private static readonly string[] RequiredStateNames =
        {
            "A Wait",
            "Wait_Random_A",
            "Wait_Random_B",
            "Wait_Random_C",
            "Wait_Random_D",
            "Howling",
            "Move_Walk",
            "Move_Trot",
            "Move_Run",
            "Attack_Attack_St",
            "Attack_Attack_Short",
            "Attack_Attack_Long",
            "Attack_Attack_Ed",
            "Eat_St",
            "Eat",
            "Eat_Ed",
            "Ex_Roar",
            "Notice",
            "BackStep",
            "Dead",
            "Appear"
        };

        [MenuItem("Tools/Wolf Pack/Setup Wolf Assets & Test Scene")]
        public static void SetupAll()
        {
            EnsureDirectories();
            ConfigureWolfFbxClips();
            AnimatorController controller = CreateOrUpdateAnimatorController();

            GroupMovementConfig groupSettings = CreateOrLoadAsset<GroupMovementConfig>(GroupSettingsPath);
            CrowdSteeringSettings steeringSettings = CreateOrLoadAsset<CrowdSteeringSettings>(CrowdSteeringSettingsPath);
            WolfUnitConfig wolfSettings = CreateOrLoadAsset<WolfUnitConfig>(WolfSettingsPath);
            WorldTargetsSettings worldTargetsSettings = CreateOrLoadAsset<WorldTargetsSettings>(WorldTargetsSettingsPath);
            PackSpawnSettings packSpawnSettings = CreateOrLoadAsset<PackSpawnSettings>(PackSpawnSettingsPath);
            RtsCameraSettings cameraSettings = CreateOrLoadAsset<RtsCameraSettings>(CameraSettingsPath);
            InputSettings inputSettings = CreateOrLoadAsset<InputSettings>(InputSettingsPath);

            EnsureWolfConfigDefaults(wolfSettings);
            EnsureGroupConfigDefaults(groupSettings);
            EnsureSteeringSettingsDefaults(steeringSettings);

            WolfUnitFacade wolfPrefab = CreateOrUpdateWolfPrefab(controller);
            OrderMarkerView orderMarkerPrefab = CreateOrUpdateOrderMarkerPrefab();
            GameObject formationSlotPrefab = CreateOrUpdateFormationSlotPrefab();
            AttackTargetView attackTargetPrefab = CreateOrUpdateAttackTargetPrefab();
            ResourcePointView resourcePointPrefab = CreateOrUpdateResourcePointPrefab();

            BuildTestScene(
                groupSettings,
                steeringSettings,
                wolfSettings,
                worldTargetsSettings,
                packSpawnSettings,
                cameraSettings,
                inputSettings,
                wolfPrefab,
                orderMarkerPrefab,
                formationSlotPrefab,
                attackTargetPrefab,
                resourcePointPrefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[WolfProjectSetupTool] Setup completed! Open WolfPackTestScene and press Play.");
        }

        private static void EnsureDirectories()
        {
            string[] folders =
            {
                "Assets/_Project/Animations",
                "Assets/_Project/Settings",
                "Assets/_Project/Settings/Movement",
                "Assets/_Project/Settings/Units",
                "Assets/_Project/Settings/World",
                "Assets/_Project/Settings/Spawning",
                "Assets/_Project/Settings/Camera",
                "Assets/_Project/Settings/Input",
                "Assets/_Project/Prefabs",
                "Assets/_Project/Prefabs/Units",
                "Assets/_Project/Prefabs/WorldTargets",
                "Assets/_Project/Materials",
                "Assets/_Project/Fonts"
            };

            for (int i = 0; i < folders.Length; i++)
            {
                if (!Directory.Exists(folders[i]))
                {
                    Directory.CreateDirectory(folders[i]);
                }
            }

            AssetDatabase.Refresh();
        }

        private static void ConfigureWolfFbxClips()
        {
            ModelImporter importer = AssetImporter.GetAtPath(WolfFbxPath) as ModelImporter;
            if (importer == null)
            {
                throw new InvalidOperationException($"Wolf FBX not found at '{WolfFbxPath}'.");
            }

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
            {
                clips = importer.defaultClipAnimations;
            }

            HashSet<string> loopingSet = new HashSet<string>(LoopingClipShortNames, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < clips.Length; i++)
            {
                string shortName = ExtractShortClipName(clips[i].name);
                if (loopingSet.Contains(shortName))
                {
                    clips[i].loopTime = true;
                    clips[i].loopPose = true;
                }
            }

            importer.clipAnimations = clips;
            importer.SaveAndReimport();
        }

        private static AnimatorController CreateOrUpdateAnimatorController()
        {
            UnityEngine.Object[] fbxAssets = AssetDatabase.LoadAllAssetsAtPath(WolfFbxPath);
            Dictionary<string, AnimationClip> clipsByShortName = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < fbxAssets.Length; i++)
            {
                if (fbxAssets[i] is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    string shortName = ExtractShortClipName(clip.name);
                    clipsByShortName[shortName] = clip;
                }
            }

            if (File.Exists(AnimatorControllerPath))
            {
                AssetDatabase.DeleteAsset(AnimatorControllerPath);
            }

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(AnimatorControllerPath);
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("Turn", AnimatorControllerParameterType.Float);

            AnimatorStateMachine rootStateMachine = controller.layers[0].stateMachine;

            // Create 2D Freeform Cartesian Locomotion Blend Tree (Turn [-1..1] x Speed [0..1])
            AnimatorState locomotionState = rootStateMachine.AddState("Locomotion", new Vector3(0f, 0f, 0f));
            BlendTree locomotionTree = new BlendTree
            {
                name = "LocomotionBlendTree",
                blendType = BlendTreeType.FreeformCartesian2D,
                blendParameter = "Turn",
                blendParameterY = "Speed",
                useAutomaticThresholds = false
            };

            AssetDatabase.AddObjectToAsset(locomotionTree, controller);
            locomotionState.motion = locomotionTree;

            AddBlendChild(locomotionTree, clipsByShortName, "A Wait", new Vector2(0f, 0f));
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Walk_Curve_L", new Vector2(-1f, 0.33f));
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Walk", new Vector2(0f, 0.33f));
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Walk_Curve_R", new Vector2(1f, 0.33f));
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Trot_Curve_L", new Vector2(-1f, 0.66f));
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Trot", new Vector2(0f, 0.66f));
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Trot_Curve_R", new Vector2(1f, 0.66f));
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Run_Curve_L", new Vector2(-1f, 1f));
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Run", new Vector2(0f, 1f));
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Run_Curve_R", new Vector2(1f, 1f));

            for (int i = 0; i < RequiredStateNames.Length; i++)
            {
                string stateName = RequiredStateNames[i];
                AnimatorState state = rootStateMachine.AddState(stateName, new Vector3(260f, i * 48f, 0f));
                if (clipsByShortName.TryGetValue(stateName, out AnimationClip clip))
                {
                    state.motion = clip;
                }
                else
                {
                    Debug.LogWarning($"[WolfProjectSetupTool] Clip '{stateName}' not found in '{WolfFbxPath}'.");
                }

                if (stateName == "A Wait")
                {
                    rootStateMachine.defaultState = state;
                }
            }

            EditorUtility.SetDirty(controller);
            return controller;
        }

        private static WolfUnitFacade CreateOrUpdateWolfPrefab(AnimatorController controller)
        {
            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(WolfFbxPath);
            if (fbxAsset == null)
            {
                throw new InvalidOperationException($"Wolf FBX prefab not found at '{WolfFbxPath}'.");
            }

            Material selectionMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_SelectionRing.mat", new Color(0.15f, 0.95f, 0.35f, 1f));

            GameObject root = new GameObject("WolfUnit");
            try
            {
                NavMeshAgent agent = root.AddComponent<NavMeshAgent>();
                agent.radius = 0.72f;
                agent.height = 1.2f;
                agent.speed = 4.5f;
                agent.angularSpeed = 420f;
                agent.acceleration = 16f;
                agent.stoppingDistance = 0.2f;
                agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;

                CapsuleCollider collider = root.AddComponent<CapsuleCollider>();
                collider.center = new Vector3(0f, 0.65f, 0f);
                collider.radius = 0.55f;
                collider.height = 1.3f;

                NavMeshObstacle corpseObstacle = root.AddComponent<NavMeshObstacle>();
                corpseObstacle.shape = NavMeshObstacleShape.Capsule;
                corpseObstacle.center = new Vector3(0f, 0.55f, 0f);
                corpseObstacle.radius = 0.72f;
                corpseObstacle.height = 1.1f;
                corpseObstacle.carving = true;
                corpseObstacle.enabled = false;

                MoveAgent moveAgent = root.AddComponent<MoveAgent>();
                MovingGroupAgent groupAgent = root.AddComponent<MovingGroupAgent>();
                WolfUnitFacade facade = root.AddComponent<WolfUnitFacade>();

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

                WolfAnimatorView animatorView = visualPivot.AddComponent<WolfAnimatorView>();
                SetSerializedReference(animatorView, "_animator", animator);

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
                SetSerializedReference(selectionVisual, "_selectionRing", ring);
                SetSerializedReference(selectionVisual, "_ringLineRenderer", ringLine);

                Material rankMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_AlphaCrown.mat", new Color(1f, 0.82f, 0.15f, 1f));
                GameObject rankCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rankCube.name = "RankIndicator";
                rankCube.transform.SetParent(root.transform, false);
                rankCube.transform.localPosition = new Vector3(0f, 2.05f, 0f);
                rankCube.transform.localRotation = Quaternion.Euler(45f, 45f, 45f);
                rankCube.transform.localScale = new Vector3(0.24f, 0.24f, 0.24f);
                UnityEngine.Object.DestroyImmediate(rankCube.GetComponent<Collider>());
                rankCube.GetComponent<Renderer>().sharedMaterial = rankMat;
                WolfRankIndicatorView rankIndicatorView = rankCube.AddComponent<WolfRankIndicatorView>();
                SetSerializedReference(rankIndicatorView, "_cubeRenderer", rankCube.GetComponent<Renderer>());

                Material barBgMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarBg.mat", new Color(0.12f, 0.12f, 0.14f, 1f));
                Material wolfHpFillMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_WolfHealthGreen.mat", new Color(0.22f, 0.90f, 0.36f, 1f));
                WorldHealthBarView wolfHealthBar = AttachWorldHealthBar(root.transform, 1.65f, barBgMat, wolfHpFillMat);
                wolfHealthBar.transform.localScale = new Vector3(0.65f, 0.65f, 1f);

                SetSerializedReference(moveAgent, "_navMeshAgent", agent);
                SetSerializedReference(groupAgent, "_moveAgent", moveAgent);
                SetSerializedReference(facade, "_moveAgent", moveAgent);
                SetSerializedReference(facade, "_groupAgent", groupAgent);
                SetSerializedReference(facade, "_animatorView", animatorView);
                SetSerializedReference(facade, "_selectionVisual", selectionVisual);
                SetSerializedReference(facade, "_rankIndicatorView", rankIndicatorView);
                SetSerializedReference(facade, "_healthBarView", wolfHealthBar);
                SetSerializedReference(facade, "_bodyCollider", collider);
                SetSerializedReference(facade, "_corpseObstacle", corpseObstacle);

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, WolfPrefabPath);
                return savedPrefab.GetComponent<WolfUnitFacade>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static OrderMarkerView CreateOrUpdateOrderMarkerPrefab()
        {
            Material markerMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_OrderMarker.mat", new Color(0.2f, 0.85f, 1f, 1f));
            GameObject root = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            root.name = "OrderMarker";
            try
            {
                UnityEngine.Object.DestroyImmediate(root.GetComponent<Collider>());
                root.transform.localScale = new Vector3(0.5f, 0.04f, 0.5f);
                root.GetComponent<Renderer>().sharedMaterial = markerMat;
                root.AddComponent<OrderMarkerView>();

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, OrderMarkerPrefabPath);
                return savedPrefab.GetComponent<OrderMarkerView>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static GameObject CreateOrUpdateFormationSlotPrefab()
        {
            Material slotMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_FormationSlot.mat", new Color(0.3f, 0.95f, 0.9f, 1f));
            GameObject root = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            root.name = "FormationSlotMarker";
            try
            {
                UnityEngine.Object.DestroyImmediate(root.GetComponent<Collider>());
                root.transform.localScale = new Vector3(0.95f, 0.03f, 0.95f);
                root.GetComponent<Renderer>().sharedMaterial = slotMat;
                return PrefabUtility.SaveAsPrefabAsset(root, FormationSlotPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static AttackTargetView CreateOrUpdateAttackTargetPrefab()
        {
            Material attackMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_AttackTarget.mat", new Color(0.85f, 0.18f, 0.18f, 1f));
            Material barBgMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarBg.mat", new Color(0.12f, 0.12f, 0.14f, 1f));
            Material barFillMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarRed.mat", new Color(0.95f, 0.24f, 0.24f, 1f));

            GameObject root = new GameObject("AttackTarget");
            try
            {
                GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                body.name = "Body";
                body.transform.SetParent(root.transform, false);
                body.transform.localPosition = new Vector3(0f, 1.1f, 0f);
                body.transform.localScale = new Vector3(1.35f, 1.1f, 1.35f);
                body.GetComponent<Renderer>().sharedMaterial = attackMat;

                NavMeshObstacle obs = root.AddComponent<NavMeshObstacle>();
                obs.shape = NavMeshObstacleShape.Capsule;
                obs.center = new Vector3(0f, 1.1f, 0f);
                obs.radius = 0.8f;
                obs.height = 2.2f;
                obs.carving = true;

                WorldHealthBarView healthBar = AttachWorldHealthBar(root.transform, 2.75f, barBgMat, barFillMat);

                AttackTargetView targetView = root.AddComponent<AttackTargetView>();
                SetSerializedFloat(targetView, "_maxHealth", 120f);
                SetSerializedFloat(targetView, "_interactionRadius", 2.4f);
                SetSerializedReference(targetView, "_healthBarView", healthBar);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, AttackTargetPrefabPath);
                return saved.GetComponent<AttackTargetView>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static ResourcePointView CreateOrUpdateResourcePointPrefab()
        {
            Material resourceMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_ResourcePoint.mat", new Color(0.92f, 0.75f, 0.2f, 1f));
            Material barBgMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarBg.mat", new Color(0.12f, 0.12f, 0.14f, 1f));
            Material barFillMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_HealthBarYellow.mat", new Color(0.98f, 0.82f, 0.18f, 1f));

            GameObject root = new GameObject("ResourcePoint");
            try
            {
                GameObject body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                body.name = "Body";
                body.transform.SetParent(root.transform, false);
                body.transform.localPosition = new Vector3(0f, 0.5f, 0f);
                body.transform.localScale = new Vector3(1.6f, 0.9f, 1.6f);
                body.GetComponent<Renderer>().sharedMaterial = resourceMat;

                NavMeshObstacle obs = root.AddComponent<NavMeshObstacle>();
                obs.shape = NavMeshObstacleShape.Capsule;
                obs.center = new Vector3(0f, 0.5f, 0f);
                obs.radius = 0.85f;
                obs.height = 1.0f;
                obs.carving = true;

                WorldHealthBarView healthBar = AttachWorldHealthBar(root.transform, 1.75f, barBgMat, barFillMat);

                ResourcePointView resourceView = root.AddComponent<ResourcePointView>();
                SetSerializedFloat(resourceView, "_maxHealth", 100f);
                SetSerializedFloat(resourceView, "_interactionRadius", 2.35f);
                SetSerializedReference(resourceView, "_healthBarView", healthBar);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, ResourcePointPrefabPath);
                return saved.GetComponent<ResourcePointView>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static WorldHealthBarView AttachWorldHealthBar(Transform parent, float height, Material bgMat, Material fillMat)
        {
            GameObject barRoot = new GameObject("HealthBar");
            barRoot.transform.SetParent(parent, false);
            barRoot.transform.localPosition = new Vector3(0f, height, 0f);

            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bg.name = "Background";
            bg.transform.SetParent(barRoot.transform, false);
            bg.transform.localScale = new Vector3(1.7f, 0.22f, 0.06f);
            UnityEngine.Object.DestroyImmediate(bg.GetComponent<Collider>());
            bg.GetComponent<Renderer>().sharedMaterial = bgMat;

            GameObject fill = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fill.name = "Fill";
            fill.transform.SetParent(barRoot.transform, false);
            fill.transform.localPosition = new Vector3(0f, 0f, -0.02f);
            fill.transform.localScale = new Vector3(1.6f, 0.16f, 0.06f);
            UnityEngine.Object.DestroyImmediate(fill.GetComponent<Collider>());
            fill.GetComponent<Renderer>().sharedMaterial = fillMat;

            WorldHealthBarView barView = barRoot.AddComponent<WorldHealthBarView>();
            SetSerializedReference(barView, "_fillBarTransform", fill.transform);
            return barView;
        }

        private static void BuildTestScene(
            GroupMovementConfig groupSettings,
            CrowdSteeringSettings steeringSettings,
            WolfUnitConfig wolfSettings,
            WorldTargetsSettings worldTargetsSettings,
            PackSpawnSettings packSpawnSettings,
            RtsCameraSettings cameraSettings,
            InputSettings inputSettings,
            WolfUnitFacade wolfPrefab,
            OrderMarkerView orderMarkerPrefab,
            GameObject formationSlotPrefab,
            AttackTargetView attackTargetPrefab,
            ResourcePointView resourcePointPrefab)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            Material groundMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_Ground.mat", new Color(0.32f, 0.48f, 0.28f, 1f));
            Material hillMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_Hill.mat", new Color(0.38f, 0.52f, 0.30f, 1f));
            Material obstacleMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_StaticObstacle.mat", new Color(0.45f, 0.45f, 0.48f, 1f));
            Material dynamicObsMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_DynamicObstacle.mat", new Color(0.85f, 0.42f, 0.15f, 1f));

            // 1. Environment + Relief + NavMeshSurface
            GameObject envRoot = new GameObject("Environment");
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(envRoot.transform, false);
            ground.transform.localScale = new Vector3(7f, 1f, 7f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMat;

            CreateSlopeHill(envRoot.transform, "Hill_NorthWest", new Vector3(-16f, 0.35f, 14f), new Vector3(10f, 0.8f, 8f), new Vector3(5f, 15f, 0f), hillMat);
            CreateSlopeHill(envRoot.transform, "Hill_SouthEast", new Vector3(17f, 0.35f, -14f), new Vector3(10f, 0.8f, 9f), new Vector3(-5f, -20f, 4f), hillMat);

            CreateStaticObstacle(envRoot.transform, "Wall_Corner_A", new Vector3(0f, 1.5f, 6f), new Vector3(8f, 3f, 1.4f), obstacleMat);
            CreateStaticObstacle(envRoot.transform, "Wall_Corner_B", new Vector3(4f, 1.5f, 2f), new Vector3(1.4f, 3f, 7f), obstacleMat);
            CreateStaticObstacle(envRoot.transform, "Pillar_West", new Vector3(-9f, 1.5f, -3f), new Vector3(3f, 3f, 3f), obstacleMat);

            CreateMovingObstacle(envRoot.transform, "DynamicObstacle_1", new Vector3(-2f, 1f, -9f), new Vector3(3.5f, 2f, 1.2f), Vector3.right, 5f, 1.1f, dynamicObsMat);
            CreateMovingObstacle(envRoot.transform, "DynamicObstacle_2", new Vector3(10f, 1f, 3f), new Vector3(1.2f, 2f, 3.5f), Vector3.forward, 4.5f, 0.9f, dynamicObsMat);

            NavMeshSurface navSurface = envRoot.AddComponent<NavMeshSurface>();
            navSurface.collectObjects = CollectObjects.Children;
            navSurface.BuildNavMesh();

            // 2. Camera
            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                GameObject camGo = new GameObject("Main Camera");
                mainCam = camGo.AddComponent<Camera>();
                camGo.tag = "MainCamera";
            }

            mainCam.transform.position = new Vector3(0f, 21f, -21f);
            mainCam.transform.rotation = Quaternion.Euler(48f, 0f, 0f);
            if (mainCam.GetComponent<RtsCameraController>() == null)
            {
                mainCam.gameObject.AddComponent<RtsCameraController>();
            }

            // 3. Systems & Pool Containers
            GameObject systemsRoot = new GameObject("Systems");
            GameObject groupManagerGo = new GameObject("MovingGroupManager");
            groupManagerGo.transform.SetParent(systemsRoot.transform, false);
            MovingGroupManager groupManager = groupManagerGo.AddComponent<MovingGroupManager>();

            GameObject wolfPoolContainer = new GameObject("WolfPoolContainer");
            wolfPoolContainer.transform.SetParent(systemsRoot.transform, false);

            GameObject markerPoolContainer = new GameObject("OrderMarkerPoolContainer");
            markerPoolContainer.transform.SetParent(systemsRoot.transform, false);

            GameObject targetsPoolContainer = new GameObject("WorldTargetsPoolContainer");
            targetsPoolContainer.transform.SetParent(systemsRoot.transform, false);

            GameObject spawnCenter = new GameObject("PackSpawnCenter");
            spawnCenter.transform.SetParent(systemsRoot.transform, false);
            spawnCenter.transform.position = new Vector3(-2f, 0f, -2f);

            // 4. EventSystem (New Input System)
            GameObject eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            eventSystemGo.AddComponent<InputSystemUIInputModule>();

            // 5. Strict MVP HUD Canvas & Tactical Visuals
            TMP_FontAsset cyrillicFont = CreateOrLoadCyrillicFontAsset();
            (ControlHudView hudView, SelectionBoxView selectionBoxView, ContextTooltipView tooltipView) = CreateHudCanvas(cyrillicFont);

            FormationPreviewView formationPreviewView = CreateFormationPreview(systemsRoot.transform, formationSlotPrefab);
            OrderQueueLineView orderQueueLineView = CreateOrderQueueLine(systemsRoot.transform);

            // 6. Zenject SceneContext + Modular Installers
            GameObject contextGo = new GameObject("SceneContext");
            SceneContext sceneContext = contextGo.AddComponent<SceneContext>();

            InfrastructureInstaller infraInstaller = contextGo.AddComponent<InfrastructureInstaller>();
            SetSerializedReference(infraInstaller, "_sceneCamera", mainCam);
            SetSerializedReference(infraInstaller, "_cameraSettings", cameraSettings);
            SetSerializedReference(infraInstaller, "_inputSettings", inputSettings);

            MovementInstaller movementInstaller = contextGo.AddComponent<MovementInstaller>();
            SetSerializedReference(movementInstaller, "_movementConfig", groupSettings);
            SetSerializedReference(movementInstaller, "_steeringSettings", steeringSettings);
            SetSerializedReference(movementInstaller, "_movingGroupManager", groupManager);

            UnitsInstaller unitsInstaller = contextGo.AddComponent<UnitsInstaller>();
            SetSerializedReference(unitsInstaller, "_wolfUnitConfig", wolfSettings);
            SetSerializedReference(unitsInstaller, "_packSpawnSettings", packSpawnSettings);
            SetSerializedReference(unitsInstaller, "_worldTargetsSettings", worldTargetsSettings);
            SetSerializedReference(unitsInstaller, "_wolfPrefab", wolfPrefab);
            SetSerializedReference(unitsInstaller, "_wolfPoolContainer", wolfPoolContainer.transform);
            SetSerializedReference(unitsInstaller, "_orderMarkerPrefab", orderMarkerPrefab);
            SetSerializedReference(unitsInstaller, "_markerPoolContainer", markerPoolContainer.transform);
            SetSerializedReference(unitsInstaller, "_attackTargetPrefab", attackTargetPrefab);
            SetSerializedReference(unitsInstaller, "_resourcePointPrefab", resourcePointPrefab);
            SetSerializedReference(unitsInstaller, "_targetsPoolContainer", targetsPoolContainer.transform);
            SetSerializedReference(unitsInstaller, "_spawnCenterTransform", spawnCenter.transform);

            HudInstaller hudInstaller = contextGo.AddComponent<HudInstaller>();
            SetSerializedReference(hudInstaller, "_controlHudView", hudView);
            SetSerializedReference(hudInstaller, "_selectionBoxView", selectionBoxView);
            SetSerializedReference(hudInstaller, "_contextTooltipView", tooltipView);
            SetSerializedReference(hudInstaller, "_formationPreviewView", formationPreviewView);
            SetSerializedReference(hudInstaller, "_orderQueueLineView", orderQueueLineView);

            sceneContext.Installers = new MonoInstaller[]
            {
                infraInstaller,
                movementInstaller,
                unitsInstaller,
                hudInstaller
            };

            EditorSceneManager.SaveScene(scene, TestScenePath);
        }

        private static TMP_FontAsset CreateOrLoadCyrillicFontAsset()
        {
            TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(CyrillicFontAssetPath);
            if (existing != null)
            {
                return existing;
            }

            Font sourceFont = AssetDatabase.LoadAssetAtPath<Font>(SourceTtfFontPath);
            if (sourceFont == null)
            {
                Debug.LogWarning($"[WolfProjectSetupTool] Source TTF not found at '{SourceTtfFontPath}'. Falling back to default TMP font.");
                return TMP_Settings.defaultFontAsset;
            }

            TMP_FontAsset dynamicFont = TMP_FontAsset.CreateFontAsset(
                sourceFont,
                48,
                5,
                GlyphRenderMode.SDFAA,
                1024,
                1024,
                AtlasPopulationMode.Dynamic);

            dynamicFont.name = "WolfPack_Cyrillic_SDF";
            AssetDatabase.CreateAsset(dynamicFont, CyrillicFontAssetPath);

            if (dynamicFont.atlasTexture != null)
            {
                dynamicFont.atlasTexture.name = "WolfPack_Cyrillic_SDF Atlas";
                AssetDatabase.AddObjectToAsset(dynamicFont.atlasTexture, dynamicFont);
            }

            if (dynamicFont.material != null)
            {
                dynamicFont.material.name = "WolfPack_Cyrillic_SDF Material";
                AssetDatabase.AddObjectToAsset(dynamicFont.material, dynamicFont);
            }

            EditorUtility.SetDirty(dynamicFont);
            return dynamicFont;
        }

        private static (ControlHudView, SelectionBoxView, ContextTooltipView) CreateHudCanvas(TMP_FontAsset uiFont)
        {
            GameObject canvasGo = new GameObject("HUD_Canvas");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // 1. Crisp Selection Box with bright 2px border
            SelectionBoxView selectionBoxView = CreateSelectionBox(canvasGo, canvas);

            // 2. Context Hover Tooltip
            ContextTooltipView tooltipView = CreateContextTooltip(canvasGo, uiFont);

            // 3. Clean Auto-Sized Control Panel (ContentSizeFitter prevents any overflow)
            GameObject panelGo = new GameObject("ControlPanel");
            panelGo.transform.SetParent(canvasGo.transform, false);
            RectTransform panelRect = panelGo.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0f, 1f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);
            panelRect.anchoredPosition = new Vector2(18f, -18f);
            panelRect.sizeDelta = new Vector2(390f, 100f);

            Image panelImg = panelGo.AddComponent<Image>();
            panelImg.color = new Color(0.08f, 0.1f, 0.14f, 0.88f);

            VerticalLayoutGroup layout = panelGo.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(16, 16, 14, 16);
            layout.spacing = 8f;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;

            ContentSizeFitter fitter = panelGo.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            TMP_Text poolStatsText = CreateLabel(panelGo.transform, "Волки (Пул): Активно 0 | В пуле 0", 18f, FontStyles.Bold, Color.white, uiFont);
            TMP_Text targetsStatsText = CreateLabel(panelGo.transform, "Объекты: Целей 0 | Еды 0", 16f, FontStyles.Normal, new Color(0.95f, 0.86f, 0.55f, 1f), uiFont);
            TMP_Text selectedText = CreateLabel(panelGo.transform, "Выделено: 0", 16f, FontStyles.Normal, new Color(0.55f, 0.96f, 0.65f, 1f), uiFont);
            TMP_Text modeText = CreateLabel(panelGo.transform, "Формация: Рой (Swarm)", 16f, FontStyles.Bold, new Color(0.55f, 0.88f, 1f, 1f), uiFont);
            CreateLabel(panelGo.transform, "ПКМ: Шаг / 2x Бег | Shift+ПКМ: Очередь | F: Attack-Move | Ctrl+1..3: Отряды", 12.5f, FontStyles.Normal, new Color(0.75f, 0.8f, 0.86f, 1f), uiFont);

            CreateSectionHeader(panelGo.transform, "ПУЛ ВОЛКОВ", uiFont);
            Transform wolfRow1 = CreateButtonRow(panelGo.transform);
            Button spawnOneBtn = CreateButton(wolfRow1, "+1 Волк", new Color(0.18f, 0.45f, 0.34f, 1f), uiFont);
            Button spawnFiveBtn = CreateButton(wolfRow1, "+5 Волков", new Color(0.18f, 0.45f, 0.34f, 1f), uiFont);

            Transform wolfRow2 = CreateButtonRow(panelGo.transform);
            Button despawnBtn = CreateButton(wolfRow2, "Убрать в пул", new Color(0.52f, 0.24f, 0.24f, 1f), uiFont);
            Button resetBtn = CreateButton(wolfRow2, "Сброс стаи", new Color(0.32f, 0.36f, 0.44f, 1f), uiFont);

            Button toggleCorpsesBtn = CreateButton(panelGo.transform, "Трупы: В пул (ВЫКЛ)", new Color(0.38f, 0.28f, 0.46f, 1f), uiFont);
            TMP_Text toggleCorpsesBtnText = toggleCorpsesBtn.GetComponentInChildren<TMP_Text>();

            CreateSectionHeader(panelGo.transform, "ОБЪЕКТЫ СЦЕНЫ (RANDOM SPAWN)", uiFont);
            Transform targetsRow = CreateButtonRow(panelGo.transform);
            Button spawnAttackBtn = CreateButton(targetsRow, "+ Цель атаки", new Color(0.62f, 0.2f, 0.2f, 1f), uiFont);
            Button spawnResourceBtn = CreateButton(targetsRow, "+ Еда / Ресурс", new Color(0.62f, 0.48f, 0.14f, 1f), uiFont);

            CreateSectionHeader(panelGo.transform, "RTS-КОМАНДЫ И ФОРМАЦИИ", uiFont);
            Button toggleModeBtn = CreateButton(panelGo.transform, "Сменить формацию (Рой/Взвод/Клин/Шеренга/Круг)", new Color(0.2f, 0.36f, 0.56f, 1f), uiFont);
            Button attackMoveBtn = CreateButton(panelGo.transform, "Attack-Move (F)", new Color(0.66f, 0.34f, 0.14f, 1f), uiFont);
            TMP_Text attackMoveBtnText = attackMoveBtn.GetComponentInChildren<TMP_Text>();
            Button selectAllBtn = CreateButton(panelGo.transform, "Выделить всех (Space)", new Color(0.24f, 0.34f, 0.46f, 1f), uiFont);

            Transform cmdRow = CreateButtonRow(panelGo.transform);
            Button patrolBtn = CreateButton(cmdRow, "Патруль (P)", new Color(0.24f, 0.34f, 0.46f, 1f), uiFont);
            Button stopBtn = CreateButton(cmdRow, "Стоп / Idle", new Color(0.24f, 0.34f, 0.46f, 1f), uiFont);

            ControlHudView hudView = canvasGo.AddComponent<ControlHudView>();
            SetSerializedReference(hudView, "_poolStatsText", poolStatsText);
            SetSerializedReference(hudView, "_targetsStatsText", targetsStatsText);
            SetSerializedReference(hudView, "_selectedCountText", selectedText);
            SetSerializedReference(hudView, "_movementModeText", modeText);
            SetSerializedReference(hudView, "_spawnOneButton", spawnOneBtn);
            SetSerializedReference(hudView, "_spawnFiveButton", spawnFiveBtn);
            SetSerializedReference(hudView, "_despawnSelectedButton", despawnBtn);
            SetSerializedReference(hudView, "_resetPackButton", resetBtn);
            SetSerializedReference(hudView, "_toggleCorpsesButton", toggleCorpsesBtn);
            SetSerializedReference(hudView, "_toggleCorpsesButtonText", toggleCorpsesBtnText);
            SetSerializedReference(hudView, "_spawnAttackTargetButton", spawnAttackBtn);
            SetSerializedReference(hudView, "_spawnResourcePointButton", spawnResourceBtn);
            SetSerializedReference(hudView, "_toggleModeButton", toggleModeBtn);
            SetSerializedReference(hudView, "_attackMoveButton", attackMoveBtn);
            SetSerializedReference(hudView, "_attackMoveButtonText", attackMoveBtnText);
            SetSerializedReference(hudView, "_selectAllButton", selectAllBtn);
            SetSerializedReference(hudView, "_patrolButton", patrolBtn);
            SetSerializedReference(hudView, "_stopButton", stopBtn);

            return (hudView, selectionBoxView, tooltipView);
        }

        private static SelectionBoxView CreateSelectionBox(GameObject canvasGo, Canvas canvas)
        {
            GameObject boxGo = new GameObject("SelectionBox");
            boxGo.transform.SetParent(canvasGo.transform, false);
            RectTransform boxRect = boxGo.AddComponent<RectTransform>();
            boxRect.anchorMin = Vector2.zero;
            boxRect.anchorMax = Vector2.zero;
            boxRect.pivot = Vector2.zero;

            Image fillImg = boxGo.AddComponent<Image>();
            fillImg.color = new Color(0.2f, 0.95f, 0.4f, 0.16f);
            fillImg.raycastTarget = false;

            Color borderColor = new Color(0.25f, 1f, 0.45f, 0.95f);
            CreateBorderEdge(boxGo.transform, "BorderTop", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -2.5f), Vector2.zero, borderColor);
            CreateBorderEdge(boxGo.transform, "BorderBottom", Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 2.5f), borderColor);
            CreateBorderEdge(boxGo.transform, "BorderLeft", Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(2.5f, 0f), borderColor);
            CreateBorderEdge(boxGo.transform, "BorderRight", new Vector2(1f, 0f), Vector2.one, new Vector2(-2.5f, 0f), Vector2.zero, borderColor);

            SelectionBoxView selectionBoxView = canvasGo.AddComponent<SelectionBoxView>();
            SetSerializedReference(selectionBoxView, "_boxRectTransform", boxRect);
            SetSerializedReference(selectionBoxView, "_rootCanvas", canvas);
            return selectionBoxView;
        }

        private static void CreateBorderEdge(
            Transform parent,
            string edgeName,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax,
            Color color)
        {
            GameObject edge = new GameObject(edgeName);
            edge.transform.SetParent(parent, false);
            RectTransform rt = edge.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;

            Image img = edge.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        private static ContextTooltipView CreateContextTooltip(GameObject canvasGo, TMP_FontAsset uiFont)
        {
            GameObject tipGo = new GameObject("ContextTooltip");
            tipGo.transform.SetParent(canvasGo.transform, false);
            RectTransform tipRect = tipGo.AddComponent<RectTransform>();
            tipRect.anchorMin = Vector2.zero;
            tipRect.anchorMax = Vector2.zero;
            tipRect.pivot = new Vector2(0f, 1f);

            Image bg = tipGo.AddComponent<Image>();
            bg.color = new Color(0.06f, 0.08f, 0.11f, 0.9f);
            bg.raycastTarget = false;

            HorizontalLayoutGroup hlg = tipGo.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(10, 10, 5, 5);
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            ContentSizeFitter fitter = tipGo.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            GameObject txtGo = new GameObject("Label");
            txtGo.transform.SetParent(tipGo.transform, false);
            TextMeshProUGUI tmp = txtGo.AddComponent<TextMeshProUGUI>();
            if (uiFont != null) tmp.font = uiFont;
            tmp.fontSize = 15f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.raycastTarget = false;

            ContextTooltipView view = canvasGo.AddComponent<ContextTooltipView>();
            SetSerializedReference(view, "_tooltipRoot", tipRect);
            SetSerializedReference(view, "_labelText", tmp);
            return view;
        }

        private static void CreateSectionHeader(Transform parent, string title, TMP_FontAsset uiFont)
        {
            CreateLabel(parent, title, 12f, FontStyles.Bold, new Color(0.62f, 0.72f, 0.82f, 1f), uiFont);
        }

        private static Transform CreateButtonRow(Transform parent)
        {
            GameObject row = new GameObject("ButtonRow");
            row.transform.SetParent(parent, false);
            HorizontalLayoutGroup hlg = row.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = false;

            LayoutElement le = row.AddComponent<LayoutElement>();
            le.preferredHeight = 34f;
            return row.transform;
        }

        private static TMP_Text CreateLabel(Transform parent, string text, float fontSize, FontStyles style, Color color, TMP_FontAsset uiFont)
        {
            GameObject go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            if (uiFont != null) tmp.font = uiFont;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.enableWordWrapping = true;

            LayoutElement le = go.AddComponent<LayoutElement>();
            le.minHeight = fontSize + 6f;
            return tmp;
        }

        private static Button CreateButton(Transform parent, string caption, Color backgroundColor, TMP_FontAsset uiFont)
        {
            GameObject go = new GameObject($"Btn_{caption}");
            go.transform.SetParent(parent, false);
            Image img = go.AddComponent<Image>();
            img.color = backgroundColor;
            Button btn = go.AddComponent<Button>();

            LayoutElement le = go.AddComponent<LayoutElement>();
            le.minHeight = 34f;
            le.preferredHeight = 34f;

            GameObject txtGo = new GameObject("Text");
            txtGo.transform.SetParent(go.transform, false);
            RectTransform rect = txtGo.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(6f, 2f);
            rect.offsetMax = new Vector2(-6f, -2f);

            TextMeshProUGUI tmp = txtGo.AddComponent<TextMeshProUGUI>();
            if (uiFont != null) tmp.font = uiFont;
            tmp.text = caption;
            tmp.fontSize = 15f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;

            return btn;
        }

        private static void CreateSlopeHill(Transform parent, string objName, Vector3 pos, Vector3 scale, Vector3 euler, Material mat)
        {
            GameObject hill = GameObject.CreatePrimitive(PrimitiveType.Cube);
            hill.name = objName;
            hill.transform.SetParent(parent, false);
            hill.transform.position = pos;
            hill.transform.localScale = scale;
            hill.transform.rotation = Quaternion.Euler(euler);
            hill.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static void CreateStaticObstacle(Transform parent, string objName, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject obs = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obs.name = objName;
            obs.transform.SetParent(parent, false);
            obs.transform.position = pos;
            obs.transform.localScale = scale;
            obs.GetComponent<Renderer>().sharedMaterial = mat;

            NavMeshModifier modifier = obs.AddComponent<NavMeshModifier>();
            modifier.overrideArea = true;
            modifier.area = 1;
        }

        private static void CreateMovingObstacle(
            Transform parent,
            string objName,
            Vector3 pos,
            Vector3 scale,
            Vector3 axis,
            float amplitude,
            float speed,
            Material mat)
        {
            GameObject obs = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obs.name = objName;
            obs.transform.SetParent(parent, false);
            obs.transform.position = pos;
            obs.transform.localScale = scale;
            obs.GetComponent<Renderer>().sharedMaterial = mat;

            NavMeshObstacle navObs = obs.AddComponent<NavMeshObstacle>();
            navObs.carving = true;
            navObs.carveOnlyStationary = false;

            MovingObstacle mover = obs.AddComponent<MovingObstacle>();
            SerializedObject so = new SerializedObject(mover);
            so.FindProperty("_moveAxis").vector3Value = axis;
            so.FindProperty("_amplitude").floatValue = amplitude;
            so.FindProperty("_speed").floatValue = speed;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static T CreateOrLoadAsset<T>(string assetPath) where T : ScriptableObject
        {
            T existing = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (existing != null)
            {
                return existing;
            }

            T created = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(created, assetPath);
            EditorUtility.SetDirty(created);
            return created;
        }

        private static Material CreateOrLoadColorMaterial(string path, Color color)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find("Standard");
            Material mat = new Material(shader) { color = color };
            AssetDatabase.CreateAsset(mat, path);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void AddBlendChild(
            BlendTree tree,
            Dictionary<string, AnimationClip> clips,
            string clipName,
            Vector2 position)
        {
            if (clips.TryGetValue(clipName, out AnimationClip clip))
            {
                tree.AddChild(clip, position);
            }
            else
            {
                Debug.LogWarning($"[WolfProjectSetupTool] BlendTree clip '{clipName}' not found in '{WolfFbxPath}'.");
            }
        }

        private static string ExtractShortClipName(string rawName)
        {
            int pipeIndex = rawName.LastIndexOf('|');
            return pipeIndex >= 0 ? rawName.Substring(pipeIndex + 1) : rawName;
        }

        private static void SetSerializedReference(UnityEngine.Object target, string propertyName, UnityEngine.Object value)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null)
            {
                throw new InvalidOperationException($"SerializedProperty '{propertyName}' not found on '{target.GetType().Name}'.");
            }

            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void EnsureWolfConfigDefaults(WolfUnitConfig config)
        {
            SerializedObject so = new SerializedObject(config);
            SerializedProperty balance = so.FindProperty("_balance");
            if (balance == null)
            {
                return;
            }

            SetFloatIfZero(balance, "AngularTurnSpeed", 195f);
            SetFloatIfZero(balance, "MoveAcceleration", 10.5f);
            SetFloatIfZero(balance, "PostCommandIdleMinDuration", 3.5f);
            SetFloatIfZero(balance, "PostCommandIdleMaxDuration", 8.5f);
            SetFloatIfZero(balance, "AttackDamagePerHit", 12f);
            SetFloatIfZero(balance, "EatAmountPerSecond", 10f);
            SetFloatIfZero(balance, "RingSlotSpacing", 1.85f);
            SetFloatIfZero(balance, "AlphaChance", 0.16f);
            SetFloatIfZero(balance, "AlphaRankThreshold", 80f);
            SetFloatIfZero(balance, "AlphaVisualScaleBonus", 0.14f);
            SetFloatIfZero(balance, "MaxReactionDelay", 0.22f);
            SetFloatIfZero(balance, "IndividualSpeedSpread", 0.10f);
            SetFloatIfZero(balance, "DominancePerAttackHit", 3.5f);
            SetFloatIfZero(balance, "DominancePerKillBonus", 12.0f);
            SetFloatIfZero(balance, "DominancePerEatSecond", 2.4f);
            SetFloatIfZero(balance, "DominancePerLastBiteBonus", 6.0f);
            SetFloatIfZero(balance, "DominancePerDuelWin", 14.0f);
            SetFloatIfZero(balance, "DominancePerDuelKillBonus", 28.0f);
            SetFloatIfZero(balance, "DominancePerDuelLoss", 9.0f);
            SetFloatIfZero(balance, "DominanceDecayPerSecond", 0.55f);
            SetFloatIfZero(balance, "HungryDecaySatietyThreshold", 35f);
            SetFloatIfZero(balance, "HungryDominanceDecayMultiplier", 2.6f);
            SetFloatIfZero(balance, "RankSpeedBonusMax", 0.22f);
            SetFloatIfZero(balance, "RankDamageBonusMax", 0.55f);
            SetFloatIfZero(balance, "SatietyDamageBonusMax", 0.35f);
            SetFloatIfZero(balance, "DuelPowerInfluence", 0.65f);
            SetFloatIfZero(balance, "MaxHealth", 100f);
            SetFloatIfZero(balance, "DuelLoserDamage", 28f);
            SetFloatIfZero(balance, "DuelWinnerDamage", 10f);
            SetFloatIfZero(balance, "HealthRegenWhenSatiatedPerSec", 3.5f);
            SetFloatIfZero(balance, "DeathAnimationDuration", 2.0f);
            SetFloatIfZero(balance, "HungerAggressionMultiplier", 2.8f);
            SetFloatIfZero(balance, "SatiatedIdleRestChance", 0.35f);
            SetFloatIfZero(balance, "SatietyPerEatSecond", 11.5f);
            SetFloatIfZero(balance, "SatietyPerAttackHit", 5.5f);
            SetFloatIfZero(balance, "HungerDecayPerSecond", 1.2f);
            SetFloatIfZero(balance, "SatietyFullThreshold", 95f);
            SetFloatIfZero(balance, "DesperateHungerThreshold", 20f);
            SetFloatIfZero(balance, "RestDurationMin", 5.5f);
            SetFloatIfZero(balance, "RestDurationMax", 9.0f);
            SetFloatIfZero(balance, "RestRetreatDistance", 5.0f);
            SetFloatIfZero(balance, "RivalryMaxRankDiff", 16f);
            SetFloatIfZero(balance, "DuelTriggerDistance", 1.9f);
            SetFloatIfZero(balance, "DuelChancePerCheck", 0.26f);
            SetFloatIfZero(balance, "DuelCheckInterval", 1.0f);
            SetFloatIfZero(balance, "DuelDuration", 1.35f);
            SetFloatIfZero(balance, "DuelCooldown", 5.5f);
            SetFloatIfZero(balance, "SnarlTriggerDistance", 2.3f);
            SetFloatIfZero(balance, "SnarlChancePerCheck", 0.28f);
            SetFloatIfZero(balance, "SnarlCheckInterval", 1.2f);
            SetFloatIfZero(balance, "SnarlDuration", 0.95f);
            SetFloatIfZero(balance, "SnarlCooldown", 4.0f);
            SetFloatIfZero(balance, "AttackMoveAggroRadius", 9.0f);
            SetFloatIfZero(balance, "MaxAttackLungeDistance", 0.45f);
            SetFloatIfZero(balance, "AppearDuration", 0.7f);
            SetFloatIfZero(balance, "VictoryHowlChance", 0.45f);
            SetFloatIfZero(balance, "VictoryHowlDuration", 1.85f);
            SetFloatIfZero(balance, "TrotGaitSpeedThreshold", 3.5f);
            SetFloatIfZero(balance, "RunGaitSpeedThreshold", 5.4f);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(config);
        }

        private static FormationPreviewView CreateFormationPreview(Transform parent, GameObject slotMarkerPrefab)
        {
            GameObject go = new GameObject("FormationPreview");
            go.transform.SetParent(parent, false);

            LineRenderer arrow = go.AddComponent<LineRenderer>();
            arrow.startWidth = 0.18f;
            arrow.endWidth = 0.05f;
            arrow.useWorldSpace = true;
            arrow.sharedMaterial = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_FormationArrow.mat", new Color(0.25f, 0.95f, 1f, 1f));
            arrow.enabled = false;

            FormationPreviewView view = go.AddComponent<FormationPreviewView>();
            SetSerializedReference(view, "_slotMarkerPrefab", slotMarkerPrefab);
            SetSerializedReference(view, "_facingArrowLine", arrow);
            return view;
        }

        private static OrderQueueLineView CreateOrderQueueLine(Transform parent)
        {
            GameObject go = new GameObject("OrderQueueLine");
            go.transform.SetParent(parent, false);

            LineRenderer line = go.AddComponent<LineRenderer>();
            line.startWidth = 0.14f;
            line.endWidth = 0.14f;
            line.useWorldSpace = true;
            line.sharedMaterial = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_QueueLine.mat", new Color(1f, 0.85f, 0.25f, 1f));
            line.enabled = false;

            OrderQueueLineView view = go.AddComponent<OrderQueueLineView>();
            SetSerializedReference(view, "_lineRenderer", line);
            return view;
        }

        private static void EnsureGroupConfigDefaults(GroupMovementConfig config)
        {
            SerializedObject so = new SerializedObject(config);
            SerializedProperty balance = so.FindProperty("_balance");
            if (balance == null)
            {
                return;
            }

            SetFloatIfZero(balance, "MinWolfSeparationDistance", 1.55f);
            SetFloatIfZero(balance, "CrowdSeparationStrength", 5.5f);
            SetFloatIfZero(balance, "FormationUnitSpacing", 2.0f);
            SetFloatIfZero(balance, "CircleFormationBaseRadius", 2.6f);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(config);
        }

        private static void EnsureSteeringSettingsDefaults(CrowdSteeringSettings settings)
        {
            SerializedObject so = new SerializedObject(settings);
            SerializedProperty balance = so.FindProperty("_balance");
            if (balance == null)
            {
                return;
            }

            SetFloatIfZero(balance, "BodyLengthFront", 1.0f);
            SetFloatIfZero(balance, "BodyLengthBack", 0.85f);
            SetFloatIfZero(balance, "BodyCapsuleRadius", 0.44f);
            SetFloatIfZero(balance, "HardOverlapResolution", 0.72f);
            SetFloatIfZero(balance, "HighRankAvoidanceGap", 24f);
            SetFloatIfZero(balance, "HighRankAvoidanceRadius", 3.6f);
            SetFloatIfZero(balance, "HighRankAvoidanceWeight", 2.8f);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
        }

        private static void SetFloatIfZero(SerializedProperty parent, string relativeName, float defaultValue)
        {
            SerializedProperty prop = parent.FindPropertyRelative(relativeName);
            if (prop != null && prop.floatValue <= 0.001f)
            {
                prop.floatValue = defaultValue;
            }
        }

        private static void SetSerializedFloat(UnityEngine.Object target, string propertyName, float value)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null)
            {
                throw new InvalidOperationException($"SerializedProperty '{propertyName}' not found on '{target.GetType().Name}'.");
            }

            prop.floatValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }
    }
}
