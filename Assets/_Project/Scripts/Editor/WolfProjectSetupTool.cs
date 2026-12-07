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
using WolfPack.Units.Vfx;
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
        private const string EnvironmentSettingsPath = "Assets/_Project/Settings/Movement/EnvironmentSettings.asset";
        private const string WolfSettingsPath = "Assets/_Project/Settings/Units/WolfUnitSettings.asset";
        private const string WorldTargetsSettingsPath = "Assets/_Project/Settings/World/WorldTargetsSettings.asset";
        private const string PackSpawnSettingsPath = "Assets/_Project/Settings/Spawning/PackSpawnSettings.asset";
        private const string PackVfxSettingsPath = "Assets/_Project/Settings/Vfx/PackVfxSettings.asset";
        private const string CameraSettingsPath = "Assets/_Project/Settings/Camera/RtsCameraSettings.asset";
        private const string InputSettingsPath = "Assets/_Project/Settings/Input/InputSettings.asset";
        private const string WolfPrefabPath = "Assets/_Project/Prefabs/Units/WolfUnit.prefab";
        private const string OrderMarkerPrefabPath = "Assets/_Project/Prefabs/WorldTargets/OrderMarker.prefab";
        private const string FormationSlotPrefabPath = "Assets/_Project/Prefabs/WorldTargets/FormationSlotMarker.prefab";
        private const string AttackTargetPrefabPath = "Assets/_Project/Prefabs/WorldTargets/AttackTarget.prefab";
        private const string ResourcePointPrefabPath = "Assets/_Project/Prefabs/WorldTargets/ResourcePoint.prefab";
        private const string ChunkBurstVfxPrefabPath = "Assets/_Project/Prefabs/Vfx/ChunkBurstVfx.prefab";
        private const string GroundDecalPrefabPath = "Assets/_Project/Prefabs/Vfx/GroundDecal.prefab";
        private const string TestScenePath = "Assets/_Project/Scenes/WolfPackTestScene.unity";
        private const string SourceTtfFontPath = "Assets/TextMesh Pro/Fonts/LiberationSans.ttf";
        private const string CyrillicFontAssetPath = "Assets/_Project/Fonts/WolfPack_Cyrillic_SDF.asset";

        private static readonly string[] LoopingClipShortNames =
        {
            "A Wait",
            "Wait_Random_E_Loop",
            "Move_Walk",
            "Move_Walk_Curve_L",
            "Move_Walk_Curve_R",
            "Move_Trot",
            "Move_Trot_Curve_L",
            "Move_Trot_Curve_R",
            "Move_Run",
            "Move_Run_Curve_L",
            "Move_Run_Curve_R",
            "Attack_Walk_Curve_L",
            "Attack_Walk_Curve_R",
            "Eat"
        };

        private static readonly string[] RequiredStateNames =
        {
            "A Wait",
            "Wait_Random_A",
            "Wait_Random_B",
            "Wait_Random_C",
            "Wait_Random_D",
            "Wait_Random_E_St",
            "Wait_Random_E_Loop",
            "Wait_Random_E_Ed",
            "Howling",
            "Move_Walk",
            "Move_Trot",
            "Move_Run",
            "Attack_Attack_St",
            "Attack_Attack_Short",
            "Attack_Attack_Long",
            "Attack_Attack_WolfLink",
            "Attack_Attack_Ed",
            "Attack_Walk_Curve_L",
            "Attack_Walk_Curve_R",
            "Move_Attack_Gear_3",
            "Eat_St",
            "Eat",
            "Eat_Ed",
            "Ex_Roar",
            "Notice",
            "Notice_Hearing",
            "Notice_Look",
            "BackStep",
            "Hit_BackStep",
            "Damage",
            "Standup",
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
            EnvironmentSettings environmentSettings = CreateOrLoadAsset<EnvironmentSettings>(EnvironmentSettingsPath);
            WolfUnitConfig wolfSettings = CreateOrLoadAsset<WolfUnitConfig>(WolfSettingsPath);
            WorldTargetsSettings worldTargetsSettings = CreateOrLoadAsset<WorldTargetsSettings>(WorldTargetsSettingsPath);
            PackSpawnSettings packSpawnSettings = CreateOrLoadAsset<PackSpawnSettings>(PackSpawnSettingsPath);
            PackVfxSettings packVfxSettings = CreateOrLoadAsset<PackVfxSettings>(PackVfxSettingsPath);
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
            ChunkBurstVfxView chunkBurstVfxPrefab = CreateOrUpdateChunkBurstVfxPrefab();
            GroundDecalView groundDecalPrefab = CreateOrUpdateGroundDecalPrefab();

            BuildTestScene(
                groupSettings,
                steeringSettings,
                environmentSettings,
                wolfSettings,
                worldTargetsSettings,
                packSpawnSettings,
                packVfxSettings,
                cameraSettings,
                inputSettings,
                wolfPrefab,
                orderMarkerPrefab,
                formationSlotPrefab,
                attackTargetPrefab,
                resourcePointPrefab,
                chunkBurstVfxPrefab,
                groundDecalPrefab);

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
                "Assets/_Project/Settings/Vfx",
                "Assets/_Project/Settings/Camera",
                "Assets/_Project/Settings/Input",
                "Assets/_Project/Prefabs",
                "Assets/_Project/Prefabs/Units",
                "Assets/_Project/Prefabs/WorldTargets",
                "Assets/_Project/Prefabs/Vfx",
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

            AddBlendChild(locomotionTree, clipsByShortName, "Move_Walk_Curve_L", new Vector2(-1f, -0.33f), -1f);
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Walk", new Vector2(0f, -0.33f), -1f);
            AddBlendChild(locomotionTree, clipsByShortName, "Move_Walk_Curve_R", new Vector2(1f, -0.33f), -1f);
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

            Material selectionMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_SelectionRing.mat", new Color(0.08f, 0.72f, 0.34f, 1f), 0.2f);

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
                agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;

                CapsuleCollider collider = root.AddComponent<CapsuleCollider>();
                collider.center = new Vector3(0f, 0.65f, 0f);
                collider.radius = 0.55f;
                collider.height = 1.3f;

                NavMeshObstacle corpseObstacle = root.AddComponent<NavMeshObstacle>();
                corpseObstacle.shape = NavMeshObstacleShape.Capsule;
                corpseObstacle.center = new Vector3(0f, 0.55f, 0f);
                corpseObstacle.radius = 0.82f;
                corpseObstacle.height = 1.1f;
                corpseObstacle.carving = true;
                corpseObstacle.carveOnlyStationary = true;
                corpseObstacle.carvingTimeToStationary = 0.25f;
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
                Renderer rankRenderer = rankCube.GetComponent<Renderer>();
                rankRenderer.sharedMaterial = rankMat;
                rankRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rankRenderer.receiveShadows = false;
                WolfRankIndicatorView rankIndicatorView = rankCube.AddComponent<WolfRankIndicatorView>();
                SetSerializedReference(rankIndicatorView, "_cubeRenderer", rankRenderer);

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
            Material markerMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_OrderMarker.mat", new Color(0.10f, 0.56f, 0.92f, 1f), 0.3f);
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
            Material slotMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_FormationSlot.mat", new Color(0.12f, 0.58f, 0.90f, 1f), 0.3f);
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
            Material resourceMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_ResourcePoint.mat", new Color(0.90f, 0.62f, 0.14f, 1f), 0.25f);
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
            Renderer bgRenderer = bg.GetComponent<Renderer>();
            bgRenderer.sharedMaterial = bgMat;
            bgRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bgRenderer.receiveShadows = false;

            GameObject fill = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fill.name = "Fill";
            fill.transform.SetParent(barRoot.transform, false);
            fill.transform.localPosition = new Vector3(0f, 0f, -0.02f);
            fill.transform.localScale = new Vector3(1.6f, 0.16f, 0.06f);
            UnityEngine.Object.DestroyImmediate(fill.GetComponent<Collider>());
            Renderer fillRenderer = fill.GetComponent<Renderer>();
            fillRenderer.sharedMaterial = fillMat;
            fillRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fillRenderer.receiveShadows = false;

            WorldHealthBarView barView = barRoot.AddComponent<WorldHealthBarView>();
            SetSerializedReference(barView, "_fillBarTransform", fill.transform);
            return barView;
        }

        private static void BuildTestScene(
            GroupMovementConfig groupSettings,
            CrowdSteeringSettings steeringSettings,
            EnvironmentSettings environmentSettings,
            WolfUnitConfig wolfSettings,
            WorldTargetsSettings worldTargetsSettings,
            PackSpawnSettings packSpawnSettings,
            PackVfxSettings packVfxSettings,
            RtsCameraSettings cameraSettings,
            InputSettings inputSettings,
            WolfUnitFacade wolfPrefab,
            OrderMarkerView orderMarkerPrefab,
            GameObject formationSlotPrefab,
            AttackTargetView attackTargetPrefab,
            ResourcePointView resourcePointPrefab,
            ChunkBurstVfxView chunkBurstVfxPrefab,
            GroundDecalView groundDecalPrefab)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // Stylized December Winter / Snow & Ice Palette (world-space procedural Voronoi + fBM snow shader)
            Material groundMat = CreateOrUpdateSnowMaterial(
                "Assets/_Project/Materials/Mat_Ground.mat",
                snowColor: new Color(0.87f, 0.91f, 0.96f, 1f),
                driftTint: new Color(0.95f, 0.98f, 1.0f, 1f),
                shadowTint: new Color(0.75f, 0.83f, 0.92f, 1f),
                iceColor: new Color(0.64f, 0.80f, 0.92f, 1f),
                iceCoverage: 0.22f,
                bumpStrength: 0.26f);
            Material hillMat = CreateOrUpdateSnowMaterial(
                "Assets/_Project/Materials/Mat_Hill.mat",
                snowColor: new Color(0.90f, 0.94f, 0.98f, 1f),
                driftTint: new Color(0.97f, 0.99f, 1.0f, 1f),
                shadowTint: new Color(0.79f, 0.86f, 0.94f, 1f),
                iceColor: new Color(0.68f, 0.83f, 0.94f, 1f),
                iceCoverage: 0.12f,
                bumpStrength: 0.22f);
            Material obstacleMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_StaticObstacle.mat", new Color(0.46f, 0.53f, 0.62f, 1f), 0.24f, 0.05f);
            Material dynamicObsMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_DynamicObstacle.mat", new Color(0.76f, 0.33f, 0.21f, 1f), 0.28f, 0.08f);
            Material turnstileHubMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_TurnstileHub.mat", new Color(0.20f, 0.25f, 0.33f, 1f), 0.48f, 0.55f);
            Material turnstileBladeMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_TurnstileBlade.mat", new Color(0.24f, 0.68f, 0.88f, 1f), 0.68f, 0.10f);

            ConfigureWinterLightingAndAtmosphere();

            // 1. Environment + Snow Relief + NavMeshSurface (2x expanded 140x140m arena for large packs)
            GameObject envRoot = new GameObject("Environment");
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(envRoot.transform, false);
            ground.transform.localScale = new Vector3(14f, 1f, 14f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMat;

            CreateSlopeHill(envRoot.transform, "Hill_NorthWest", new Vector3(-42f, 0.35f, 42f), new Vector3(16f, 0.9f, 13f), new Vector3(5f, 15f, 0f), hillMat);
            CreateSlopeHill(envRoot.transform, "Hill_NorthCenter", new Vector3(-2f, 0.35f, 48f), new Vector3(14f, 0.85f, 11f), new Vector3(4f, -12f, 3f), hillMat);
            CreateSlopeHill(envRoot.transform, "Hill_SouthCenter", new Vector3(6f, 0.35f, -48f), new Vector3(15f, 0.9f, 12f), new Vector3(-5f, -18f, 4f), hillMat);
            CreateSlopeHill(envRoot.transform, "Hill_FarEast", new Vector3(56f, 0.35f, -10f), new Vector3(12f, 0.85f, 14f), new Vector3(-4f, 22f, -3f), hillMat);

            CreateStaticObstacle(envRoot.transform, "Wall_Corner_A", new Vector3(0f, 1.5f, 12f), new Vector3(12f, 3f, 1.6f), obstacleMat);
            CreateStaticObstacle(envRoot.transform, "Wall_Corner_B", new Vector3(6f, 1.5f, 5f), new Vector3(1.6f, 3f, 12f), obstacleMat);
            CreateStaticObstacle(envRoot.transform, "Pillar_West", new Vector3(-14f, 1.5f, -6f), new Vector3(3.6f, 3f, 3.6f), obstacleMat);
            CreateStaticObstacle(envRoot.transform, "Wall_NorthWest", new Vector3(-18f, 1.5f, 36f), new Vector3(10f, 3f, 1.6f), obstacleMat);
            CreateStaticObstacle(envRoot.transform, "Pillar_North", new Vector3(14f, 1.5f, 36f), new Vector3(3.8f, 3f, 3.8f), obstacleMat);
            CreateStaticObstacle(envRoot.transform, "Wall_SouthMid", new Vector3(-10f, 1.5f, -30f), new Vector3(1.6f, 3f, 11f), obstacleMat);
            CreateStaticObstacle(envRoot.transform, "Pillar_SouthEast", new Vector3(18f, 1.5f, -32f), new Vector3(3.6f, 3f, 3.6f), obstacleMat);
            CreateStaticObstacle(envRoot.transform, "Wall_FarWest", new Vector3(-52f, 1.5f, 6f), new Vector3(1.6f, 3f, 12f), obstacleMat);

            CreateMovingObstacle(envRoot.transform, "DynamicObstacle_1", new Vector3(-2f, 1f, -15f), new Vector3(4.2f, 2f, 1.4f), Vector3.right, 9f, 1.0f, dynamicObsMat);
            CreateMovingObstacle(envRoot.transform, "DynamicObstacle_2", new Vector3(16f, 1f, 6f), new Vector3(1.4f, 2f, 4.2f), Vector3.forward, 8f, 0.95f, dynamicObsMat);
            CreateMovingObstacle(envRoot.transform, "DynamicObstacle_3", new Vector3(-14f, 1f, 24f), new Vector3(4.0f, 2f, 1.4f), Vector3.right, 8f, 1.15f, dynamicObsMat);
            CreateMovingObstacle(envRoot.transform, "DynamicObstacle_4", new Vector3(8f, 1f, -24f), new Vector3(4.2f, 2f, 1.4f), Vector3.right, 9f, 1.05f, dynamicObsMat);
            CreateMovingObstacle(envRoot.transform, "DynamicObstacle_5", new Vector3(-42f, 1f, -10f), new Vector3(1.4f, 2f, 4.0f), Vector3.forward, 7.5f, 1.1f, dynamicObsMat);
            CreateMovingObstacle(envRoot.transform, "DynamicObstacle_6", new Vector3(44f, 1f, 8f), new Vector3(4.2f, 2f, 1.4f), Vector3.right, 9f, 1.2f, dynamicObsMat);

            CreateTurnstileCorridor(
                envRoot.transform,
                "TurnstileArena",
                new Vector3(38f, 0f, 26f),
                turnstileSlotIndex: 0,
                fallbackSpeedDegPerSec: 18f,
                obstacleMat,
                turnstileHubMat,
                turnstileBladeMat);

            CreateStandaloneOpenTurnstile(
                envRoot.transform,
                "OpenTurnstile_West",
                new Vector3(-28f, 0f, 14f),
                bladeLength: 12.6f,
                turnstileSlotIndex: 1,
                fallbackSpeedDegPerSec: -32f,
                turnstileHubMat,
                turnstileBladeMat);

            CreateStandaloneOpenTurnstile(
                envRoot.transform,
                "OpenTurnstile_East",
                new Vector3(28f, 0f, -10f),
                bladeLength: 12.6f,
                turnstileSlotIndex: 2,
                fallbackSpeedDegPerSec: 48f,
                turnstileHubMat,
                turnstileBladeMat);

            CreateStandaloneOpenTurnstile(
                envRoot.transform,
                "OpenTurnstile_SouthEast",
                new Vector3(42f, 0f, -42f),
                bladeLength: 14.0f,
                turnstileSlotIndex: 3,
                fallbackSpeedDegPerSec: -75f,
                turnstileHubMat,
                turnstileBladeMat);

            CreateSouthWestMaze(
                envRoot.transform,
                "Maze_SouthWest",
                new Vector3(-42f, 0f, -40f));

            CreateWinterPineRim(envRoot.transform);
            CreateWinterSnowfall(envRoot.transform);

            NavMeshSurface navSurface = envRoot.AddComponent<NavMeshSurface>();
            navSurface.collectObjects = CollectObjects.Children;
            // Small ~7.5m tiles isolate local carving (corpses/turnstile) so it NEVER invalidates paths across the whole arena!
            navSurface.overrideTileSize = true;
            navSurface.tileSize = 32;
            navSurface.BuildNavMesh();

            // 2. Camera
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
            GameObject groupManagerGo = new GameObject("MovingGroupManager");
            groupManagerGo.transform.SetParent(systemsRoot.transform, false);
            MovingGroupManager groupManager = groupManagerGo.AddComponent<MovingGroupManager>();

            GameObject wolfPoolContainer = new GameObject("WolfPoolContainer");
            wolfPoolContainer.transform.SetParent(systemsRoot.transform, false);

            GameObject markerPoolContainer = new GameObject("OrderMarkerPoolContainer");
            markerPoolContainer.transform.SetParent(systemsRoot.transform, false);

            GameObject targetsPoolContainer = new GameObject("WorldTargetsPoolContainer");
            targetsPoolContainer.transform.SetParent(systemsRoot.transform, false);

            GameObject vfxPoolContainer = new GameObject("VfxPoolContainer");
            vfxPoolContainer.transform.SetParent(systemsRoot.transform, false);

            GameObject spawnCenter = new GameObject("PackSpawnCenter");
            spawnCenter.transform.SetParent(systemsRoot.transform, false);
            spawnCenter.transform.position = new Vector3(-4f, 0f, -4f);

            // 4. EventSystem (New Input System)
            GameObject eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            eventSystemGo.AddComponent<InputSystemUIInputModule>();

            // 5. Strict MVP HUD Canvas & Tactical Visuals
            TMP_FontAsset cyrillicFont = CreateOrLoadCyrillicFontAsset();
            (ControlHudView hudView, SelectionBoxView selectionBoxView, ContextTooltipView tooltipView, RuntimeBalanceWindowView balanceWindowView, PerformanceOverlayView performanceOverlayView) = CreateHudCanvas(cyrillicFont);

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
            SetSerializedReference(movementInstaller, "_environmentSettings", environmentSettings);
            SetSerializedReference(movementInstaller, "_movingGroupManager", groupManager);

            UnitsInstaller unitsInstaller = contextGo.AddComponent<UnitsInstaller>();
            SetSerializedReference(unitsInstaller, "_wolfUnitConfig", wolfSettings);
            SetSerializedReference(unitsInstaller, "_packSpawnSettings", packSpawnSettings);
            SetSerializedReference(unitsInstaller, "_worldTargetsSettings", worldTargetsSettings);
            SetSerializedReference(unitsInstaller, "_packVfxSettings", packVfxSettings);
            SetSerializedReference(unitsInstaller, "_wolfPrefab", wolfPrefab);
            SetSerializedReference(unitsInstaller, "_wolfPoolContainer", wolfPoolContainer.transform);
            SetSerializedReference(unitsInstaller, "_orderMarkerPrefab", orderMarkerPrefab);
            SetSerializedReference(unitsInstaller, "_markerPoolContainer", markerPoolContainer.transform);
            SetSerializedReference(unitsInstaller, "_attackTargetPrefab", attackTargetPrefab);
            SetSerializedReference(unitsInstaller, "_resourcePointPrefab", resourcePointPrefab);
            SetSerializedReference(unitsInstaller, "_targetsPoolContainer", targetsPoolContainer.transform);
            SetSerializedReference(unitsInstaller, "_chunkBurstVfxPrefab", chunkBurstVfxPrefab);
            SetSerializedReference(unitsInstaller, "_groundDecalPrefab", groundDecalPrefab);
            SetSerializedReference(unitsInstaller, "_vfxPoolContainer", vfxPoolContainer.transform);
            SetSerializedReference(unitsInstaller, "_spawnCenterTransform", spawnCenter.transform);

            HudInstaller hudInstaller = contextGo.AddComponent<HudInstaller>();
            SetSerializedReference(hudInstaller, "_controlHudView", hudView);
            SetSerializedReference(hudInstaller, "_selectionBoxView", selectionBoxView);
            SetSerializedReference(hudInstaller, "_contextTooltipView", tooltipView);
            SetSerializedReference(hudInstaller, "_formationPreviewView", formationPreviewView);
            SetSerializedReference(hudInstaller, "_orderQueueLineView", orderQueueLineView);
            SetSerializedReference(hudInstaller, "_runtimeBalanceWindowView", balanceWindowView);
            SetSerializedReference(hudInstaller, "_performanceOverlayView", performanceOverlayView);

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

        private static (ControlHudView, SelectionBoxView, ContextTooltipView, RuntimeBalanceWindowView, PerformanceOverlayView) CreateHudCanvas(TMP_FontAsset uiFont)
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

            Button balanceWindowBtn = CreateButton(panelGo.transform, "Настройки баланса (F1)", new Color(0.16f, 0.48f, 0.62f, 1f), uiFont);

            PerformanceOverlayView performanceOverlayView = CreatePerformanceOverlay(canvasGo, uiFont);
            RuntimeBalanceWindowView balanceWindowView = CreateRuntimeBalanceWindow(canvasGo, uiFont);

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
            SetSerializedReference(hudView, "_balanceWindowButton", balanceWindowBtn);

            return (hudView, selectionBoxView, tooltipView, balanceWindowView, performanceOverlayView);
        }

        private static PerformanceOverlayView CreatePerformanceOverlay(GameObject canvasGo, TMP_FontAsset uiFont)
        {
            GameObject panelGo = new GameObject("PerformanceOverlay");
            panelGo.transform.SetParent(canvasGo.transform, false);
            RectTransform rect = panelGo.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-16f, -16f);
            rect.sizeDelta = new Vector2(400f, 196f);

            Image bg = panelGo.AddComponent<Image>();
            bg.color = new Color(0.06f, 0.08f, 0.12f, 0.84f);

            VerticalLayoutGroup layout = panelGo.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(12, 12, 10, 10);
            layout.spacing = 4f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            ContentSizeFitter fitter = panelGo.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            TMP_Text headline = CreateLabel(panelGo.transform, "FPS: 0 | 0.0 мс", 15.5f, FontStyles.Bold, new Color(0.42f, 0.96f, 0.56f, 1f), uiFont);
            TMP_Text timings = CreateLabel(panelGo.transform, "CPU слои: ...", 12.5f, FontStyles.Normal, new Color(0.86f, 0.92f, 0.98f, 1f), uiFont);
            TMP_Text engineStats = CreateLabel(panelGo.transform, "GC/кадр: 0 KB | DC: 0", 12.5f, FontStyles.Normal, new Color(0.76f, 0.84f, 0.92f, 1f), uiFont);

            Button benchmarkBtn = CreateButton(panelGo.transform, "Запустить 30с бенчмарк", new Color(0.18f, 0.44f, 0.62f, 1f), uiFont);
            TMP_Text benchmarkBtnText = benchmarkBtn.GetComponentInChildren<TMP_Text>();
            if (benchmarkBtnText != null) benchmarkBtnText.fontSize = 13f;

            TMP_Text benchmarkStatus = CreateLabel(panelGo.transform, "Бенчмарк не запускался", 12f, FontStyles.Italic, new Color(0.95f, 0.86f, 0.55f, 1f), uiFont);

            PerformanceOverlayView view = canvasGo.AddComponent<PerformanceOverlayView>();
            SetSerializedReference(view, "_panelRoot", panelGo);
            SetSerializedReference(view, "_headlineFpsText", headline);
            SetSerializedReference(view, "_timingsText", timings);
            SetSerializedReference(view, "_engineStatsText", engineStats);
            SetSerializedReference(view, "_benchmarkButton", benchmarkBtn);
            SetSerializedReference(view, "_benchmarkButtonText", benchmarkBtnText);
            SetSerializedReference(view, "_benchmarkStatusText", benchmarkStatus);
            return view;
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

            NavMeshModifier ignoreStaticBake = obs.AddComponent<NavMeshModifier>();
            ignoreStaticBake.ignoreFromBuild = true;

            NavMeshObstacle navObs = obs.AddComponent<NavMeshObstacle>();
            // Continuously sliding blocks use non-carving RVO avoidance + MovingObstacle physical push
            // so they never trigger global NavMesh tile rebuilds every frame!
            navObs.carving = false;

            MovingObstacle mover = obs.AddComponent<MovingObstacle>();
            SerializedObject so = new SerializedObject(mover);
            so.FindProperty("_moveAxis").vector3Value = axis;
            so.FindProperty("_amplitude").floatValue = amplitude;
            so.FindProperty("_speed").floatValue = speed;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void CreateTurnstileCorridor(
            Transform parent,
            string objName,
            Vector3 gateCenter,
            int turnstileSlotIndex,
            float fallbackSpeedDegPerSec,
            Material wallMat,
            Material hubMat,
            Material bladeMat)
        {
            GameObject arenaRoot = new GameObject(objName);
            arenaRoot.transform.SetParent(parent, false);
            arenaRoot.transform.position = gateCenter;

            // Larger 34x30m enclosed U-shaped courtyard behind a wide 16.4m turnstile gate:
            // Gate opening on South side (Z = gateCenter.z, X in [gateCenter.x - 8.2, gateCenter.x + 8.2]).
            // Blade length = 14.6m (half = 7.3m): sealed shut when horizontal (0.9m gap),
            // wide 3.3m+ openings on BOTH sides at 45 deg so large packs flow cleanly through the rotating quadrants.
            CreateStaticObstacle(arenaRoot.transform, "Courtyard_FrontWall_Left", gateCenter + new Vector3(-12.6f, 1.5f, 0f), new Vector3(8.8f, 3f, 1.6f), wallMat);
            CreateStaticObstacle(arenaRoot.transform, "Courtyard_FrontWall_Right", gateCenter + new Vector3(12.6f, 1.5f, 0f), new Vector3(8.8f, 3f, 1.6f), wallMat);
            CreateStaticObstacle(arenaRoot.transform, "Courtyard_Wall_West", gateCenter + new Vector3(-17.0f, 1.5f, 15.0f), new Vector3(1.6f, 3f, 31.6f), wallMat);
            CreateStaticObstacle(arenaRoot.transform, "Courtyard_Wall_East", gateCenter + new Vector3(17.0f, 1.5f, 15.0f), new Vector3(1.6f, 3f, 31.6f), wallMat);
            CreateStaticObstacle(arenaRoot.transform, "Courtyard_Wall_North", gateCenter + new Vector3(0f, 1.5f, 30.0f), new Vector3(35.6f, 3f, 1.6f), wallMat);

            // Frozen ice-rink floor + target pad inside the enclosed courtyard (flush below ground decals!)
            Material courtyardFloorMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_TurnstileCourtyard.mat", new Color(0.64f, 0.82f, 0.93f, 1f), 0.74f, 0.08f);
            GameObject floorAccent = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floorAccent.name = "Courtyard_FloorAccent";
            floorAccent.transform.SetParent(arenaRoot.transform, false);
            floorAccent.transform.localPosition = new Vector3(0f, 0.006f, 15.2f);
            floorAccent.transform.localScale = new Vector3(32.2f, 0.012f, 28.4f);
            UnityEngine.Object.DestroyImmediate(floorAccent.GetComponent<Collider>());
            floorAccent.GetComponent<Renderer>().sharedMaterial = courtyardFloorMat;
            NavMeshModifier floorIgnore = floorAccent.AddComponent<NavMeshModifier>();
            floorIgnore.ignoreFromBuild = true;

            GameObject targetPad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            targetPad.name = "Courtyard_GoalPad";
            targetPad.transform.SetParent(arenaRoot.transform, false);
            targetPad.transform.localPosition = new Vector3(0f, 0.012f, 16.5f);
            targetPad.transform.localScale = new Vector3(4.8f, 0.008f, 4.8f);
            UnityEngine.Object.DestroyImmediate(targetPad.GetComponent<Collider>());
            targetPad.GetComponent<Renderer>().sharedMaterial = bladeMat;
            NavMeshModifier padIgnore = targetPad.AddComponent<NavMeshModifier>();
            padIgnore.ignoreFromBuild = true;

            BuildTurnstileRotor(
                arenaRoot.transform,
                localPosition: new Vector3(0f, 1.0f, 0f),
                bladeLength: 14.6f,
                turnstileSlotIndex,
                fallbackSpeedDegPerSec,
                hubMat,
                bladeMat);
        }

        private static void CreateStandaloneOpenTurnstile(
            Transform parent,
            string objName,
            Vector3 hubWorldCenter,
            float bladeLength,
            int turnstileSlotIndex,
            float fallbackSpeedDegPerSec,
            Material hubMat,
            Material bladeMat)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(parent, false);
            root.transform.position = hubWorldCenter;

            // Subtle icy circular sweep zone on the snow (kept flush at y <= 0.014m so blood decals & smears render cleanly ON TOP!)
            Material sweepMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_TurnstileCourtyard.mat", new Color(0.64f, 0.82f, 0.93f, 1f), 0.74f, 0.08f);
            GameObject sweepPad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            sweepPad.name = "SweepPad";
            sweepPad.transform.SetParent(root.transform, false);
            sweepPad.transform.localPosition = new Vector3(0f, 0.007f, 0f);
            sweepPad.transform.localScale = new Vector3(bladeLength + 0.6f, 0.007f, bladeLength + 0.6f);
            UnityEngine.Object.DestroyImmediate(sweepPad.GetComponent<Collider>());
            sweepPad.GetComponent<Renderer>().sharedMaterial = sweepMat;
            NavMeshModifier padIgnore = sweepPad.AddComponent<NavMeshModifier>();
            padIgnore.ignoreFromBuild = true;

            BuildTurnstileRotor(
                root.transform,
                localPosition: new Vector3(0f, 1.0f, 0f),
                bladeLength,
                turnstileSlotIndex,
                fallbackSpeedDegPerSec,
                hubMat,
                bladeMat);
        }

        private static void BuildTurnstileRotor(
            Transform parent,
            Vector3 localPosition,
            float bladeLength,
            int turnstileSlotIndex,
            float fallbackSpeedDegPerSec,
            Material hubMat,
            Material bladeMat)
        {
            GameObject rotorGo = new GameObject("TurnstileRotor");
            rotorGo.transform.SetParent(parent, false);
            rotorGo.transform.localPosition = localPosition;

            GameObject hub = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            hub.name = "Hub";
            hub.transform.SetParent(rotorGo.transform, false);
            hub.transform.localPosition = Vector3.zero;
            hub.transform.localScale = new Vector3(1.35f, 1.15f, 1.35f);
            hub.GetComponent<Renderer>().sharedMaterial = hubMat;

            NavMeshModifier hubIgnoreBake = hub.AddComponent<NavMeshModifier>();
            hubIgnoreBake.ignoreFromBuild = true;

            NavMeshObstacle hubObs = hub.AddComponent<NavMeshObstacle>();
            hubObs.shape = NavMeshObstacleShape.Capsule;
            hubObs.carving = true;
            hubObs.carveOnlyStationary = true;

            Transform bladeA = CreateTurnstileBlade(rotorGo.transform, "Blade_A", new Vector3(bladeLength, 1.8f, 0.50f), bladeMat);
            Transform bladeB = CreateTurnstileBlade(rotorGo.transform, "Blade_B", new Vector3(0.50f, 1.8f, bladeLength), bladeMat);

            RotatingTurnstile turnstile = rotorGo.AddComponent<RotatingTurnstile>();
            SerializedObject so = new SerializedObject(turnstile);
            so.FindProperty("_rotorTransform").objectReferenceValue = rotorGo.transform;
            so.FindProperty("_turnstileSlotIndex").intValue = turnstileSlotIndex;
            so.FindProperty("_fallbackRotationSpeedDegPerSec").floatValue = fallbackSpeedDegPerSec;

            SerializedProperty bladesProp = so.FindProperty("_bladeTransforms");
            bladesProp.arraySize = 2;
            bladesProp.GetArrayElementAtIndex(0).objectReferenceValue = bladeA;
            bladesProp.GetArrayElementAtIndex(1).objectReferenceValue = bladeB;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void CreateSouthWestMaze(Transform parent, string objName, Vector3 mazeCenter)
        {
            Material mazeWallMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_MazeWall.mat", new Color(0.55f, 0.62f, 0.71f, 1f), 0.22f, 0.04f);
            Material mazeFloorMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_MazeFloor.mat", new Color(0.73f, 0.81f, 0.89f, 1f), 0.48f, 0.04f);
            Material mazeGoalMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_MazeGoalPad.mat", new Color(0.54f, 0.40f, 0.86f, 1f), 0.55f, 0.12f);

            GameObject mazeRoot = new GameObject(objName);
            mazeRoot.transform.SetParent(parent, false);
            mazeRoot.transform.position = mazeCenter;

            // Expanded 36x36m single-entrance multi-route maze matching user sketch:
            // Strictly ONE outer entrance (East-North: local x=+18, z in [+11.0, +17.4], 6.4m wide).
            // Top-right wall seals East entry directly into North corridor -> down West corridor -> East under MidWest ->
            // TWO upward passages into the upper-central hall -> around East side ->
            // TWO downward passages (inner shortcut through EastDivider + LowerDivider OR outer East-South flank)
            // converging on the SW goal chamber (-11.5, -11.5)!
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Maze_Floor";
            floor.transform.SetParent(mazeRoot.transform, false);
            floor.transform.localPosition = new Vector3(0f, 0.006f, 0f);
            floor.transform.localScale = new Vector3(36f, 0.012f, 36f);
            UnityEngine.Object.DestroyImmediate(floor.GetComponent<Collider>());
            floor.GetComponent<Renderer>().sharedMaterial = mazeFloorMat;
            NavMeshModifier floorIgnore = floor.AddComponent<NavMeshModifier>();
            floorIgnore.ignoreFromBuild = true;

            // Glowing goal pad inside the South-West inner chamber
            GameObject goalPad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            goalPad.name = "Maze_GoalPad";
            goalPad.transform.SetParent(mazeRoot.transform, false);
            goalPad.transform.localPosition = new Vector3(-11.5f, 0.012f, -11.5f);
            goalPad.transform.localScale = new Vector3(4.8f, 0.008f, 4.8f);
            UnityEngine.Object.DestroyImmediate(goalPad.GetComponent<Collider>());
            goalPad.GetComponent<Renderer>().sharedMaterial = mazeGoalMat;
            NavMeshModifier padIgnore = goalPad.AddComponent<NavMeshModifier>();
            padIgnore.ignoreFromBuild = true;

            // Solid outer perimeter with STRICTLY ONE outer entrance at East-North (x=+18, z in [+11.0, +17.4])
            CreateStaticObstacle(mazeRoot.transform, "Maze_Outer_North", mazeCenter + new Vector3(0f, 1.4f, 18.0f), new Vector3(37.2f, 2.8f, 1.2f), mazeWallMat);
            CreateStaticObstacle(mazeRoot.transform, "Maze_Outer_South", mazeCenter + new Vector3(0f, 1.4f, -18.0f), new Vector3(37.2f, 2.8f, 1.2f), mazeWallMat);
            CreateStaticObstacle(mazeRoot.transform, "Maze_Outer_West", mazeCenter + new Vector3(-18.0f, 1.4f, 0f), new Vector3(1.2f, 2.8f, 37.2f), mazeWallMat);
            CreateStaticObstacle(mazeRoot.transform, "Maze_Outer_East", mazeCenter + new Vector3(18.0f, 1.4f, -3.8f), new Vector3(1.2f, 2.8f, 29.6f), mazeWallMat);

            // Inner walls matching sketch:
            // 1) Top corridor divider extends all the way East (x in [-11.0, +18.0], z=+10.6) -> forces pack West then South
            CreateStaticObstacle(mazeRoot.transform, "Maze_Inner_TopWall", mazeCenter + new Vector3(3.5f, 1.4f, 10.6f), new Vector3(29.0f, 2.8f, 1.2f), mazeWallMat);
            // 2) West vertical divider (x=-10.4, z in [-2.4, +10.2]) -> leaves 4.8m passage underneath into central-left hall
            CreateStaticObstacle(mazeRoot.transform, "Maze_Inner_MidWest", mazeCenter + new Vector3(-10.4f, 1.4f, 3.9f), new Vector3(1.2f, 2.8f, 12.6f), mazeWallMat);
            // 3) Split horizontal baffle with TWO upward passages (left 4.8m doorway [-9.8..-5.0] + right 4.2m doorway [-1.8..+2.4])
            CreateStaticObstacle(mazeRoot.transform, "Maze_Inner_ChokePillar", mazeCenter + new Vector3(-3.4f, 1.4f, 1.8f), new Vector3(3.2f, 2.8f, 1.2f), mazeWallMat);
            // 4) Central vertical solid wall sealing ChokeRight down to LowerDivider (x=+2.4, z in [-7.8, +1.8])
            CreateStaticObstacle(mazeRoot.transform, "Maze_Inner_CenterVert", mazeCenter + new Vector3(2.4f, 1.4f, -3.0f), new Vector3(1.2f, 2.8f, 10.8f), mazeWallMat);
            // 5) Right horizontal baffle (x in [+2.4, +10.8], z=+1.8) -> leaves 6.6m East corridor
            CreateStaticObstacle(mazeRoot.transform, "Maze_Inner_ChokeRight", mazeCenter + new Vector3(6.6f, 1.4f, 1.8f), new Vector3(8.4f, 2.8f, 1.2f), mazeWallMat);
            // 6) Split East divider with 4.6m leftward shortcut doorway (x=+10.2, open z in [-5.2, -0.6])
            CreateStaticObstacle(mazeRoot.transform, "Maze_Inner_EastDividerTop", mazeCenter + new Vector3(10.2f, 1.4f, 0.6f), new Vector3(1.2f, 2.8f, 2.4f), mazeWallMat);
            CreateStaticObstacle(mazeRoot.transform, "Maze_Inner_EastDividerBottom", mazeCenter + new Vector3(10.2f, 1.4f, -6.5f), new Vector3(1.2f, 2.8f, 2.6f), mazeWallMat);
            // 7) Lower horizontal divider extended all the way West (sealing SW chamber from above) + 5.4m downward shortcut doorway (x in [+3.0, +8.4])
            CreateStaticObstacle(mazeRoot.transform, "Maze_Inner_LowerDividerLeft", mazeCenter + new Vector3(-7.5f, 1.4f, -7.8f), new Vector3(21.0f, 2.8f, 1.2f), mazeWallMat);
            CreateStaticObstacle(mazeRoot.transform, "Maze_Inner_LowerDividerCorner", mazeCenter + new Vector3(9.6f, 1.4f, -7.8f), new Vector3(2.4f, 2.8f, 1.2f), mazeWallMat);
        }

        private static ChunkBurstVfxView CreateOrUpdateChunkBurstVfxPrefab()
        {
            Material vfxMat = CreateOrLoadParticleMaterial("Assets/_Project/Materials/Mat_ChunkVfx.mat");
            Mesh cubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");

            GameObject root = new GameObject("ChunkBurstVfx");
            try
            {
                ParticleSystem chunksPs = CreateChunkParticleLayer(
                    root.transform,
                    "FlakeChunks",
                    vfxMat,
                    cubeMesh,
                    minLifetime: 5.5f,
                    maxLifetime: 9.0f,
                    minSpeed: 2.2f,
                    maxSpeed: 5.6f,
                    gravity: 1.85f,
                    coneAngle: 52f,
                    minSizeX: 0.11f,
                    maxSizeX: 0.24f,
                    minSizeY: 0.03f,
                    maxSizeY: 0.08f,
                    minSizeZ: 0.10f,
                    maxSizeZ: 0.22f);

                ParticleSystem dropletsPs = CreateChunkParticleLayer(
                    root.transform,
                    "Droplets",
                    vfxMat,
                    cubeMesh,
                    minLifetime: 3.5f,
                    maxLifetime: 6.2f,
                    minSpeed: 3.0f,
                    maxSpeed: 6.8f,
                    gravity: 2.2f,
                    coneAngle: 62f,
                    minSizeX: 0.05f,
                    maxSizeX: 0.11f,
                    minSizeY: 0.05f,
                    maxSizeY: 0.11f,
                    minSizeZ: 0.05f,
                    maxSizeZ: 0.11f);

                ChunkBurstVfxView view = root.AddComponent<ChunkBurstVfxView>();
                SetSerializedReference(view, "_chunksSystem", chunksPs);
                SetSerializedReference(view, "_dropletsSystem", dropletsPs);

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, ChunkBurstVfxPrefabPath);
                return savedPrefab.GetComponent<ChunkBurstVfxView>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static ParticleSystem CreateChunkParticleLayer(
            Transform parent,
            string layerName,
            Material mat,
            Mesh mesh,
            float minLifetime,
            float maxLifetime,
            float minSpeed,
            float maxSpeed,
            float gravity,
            float coneAngle,
            float minSizeX,
            float maxSizeX,
            float minSizeY,
            float maxSizeY,
            float minSizeZ,
            float maxSizeZ)
        {
            GameObject go = new GameObject(layerName);
            go.transform.SetParent(parent, false);

            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 1.0f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(minLifetime, maxLifetime);
            main.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
            main.gravityModifier = gravity;
            main.startSize3D = true;
            main.startSizeX = new ParticleSystem.MinMaxCurve(minSizeX, maxSizeX);
            main.startSizeY = new ParticleSystem.MinMaxCurve(minSizeY, maxSizeY);
            main.startSizeZ = new ParticleSystem.MinMaxCurve(minSizeZ, maxSizeZ);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.maxParticles = 64;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = false;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneAngle;
            shape.radius = 0.22f;

            ParticleSystem.RotationOverLifetimeModule rotOverLife = ps.rotationOverLifetime;
            rotOverLife.enabled = true;
            rotOverLife.separateAxes = true;
            rotOverLife.x = new ParticleSystem.MinMaxCurve(-7.5f, 7.5f);
            rotOverLife.y = new ParticleSystem.MinMaxCurve(-7.5f, 7.5f);
            rotOverLife.z = new ParticleSystem.MinMaxCurve(-7.5f, 7.5f);

            ParticleSystem.CollisionModule collision = ps.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.World;
            collision.mode = ParticleSystemCollisionMode.Collision3D;
            collision.dampen = 0.88f;
            collision.bounce = 0.08f;
            collision.radiusScale = 0.5f;
            collision.collidesWith = 1; // Default layer (Ground, Hills, Walls)

            ParticleSystem.SizeOverLifetimeModule sizeOverLife = ps.sizeOverLifetime;
            sizeOverLife.enabled = true;
            AnimationCurve taperCurve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.82f, 0.95f),
                new Keyframe(1f, 0f));
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, taperCurve);

            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = mesh;
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        private static Material CreateOrLoadParticleMaterial(string path)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find("Particles/Standard Surface")
                            ?? Shader.Find("Particles/Standard Unlit")
                            ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended");
            Material mat = new Material(shader) { color = Color.white };
            AssetDatabase.CreateAsset(mat, path);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GroundDecalView CreateOrUpdateGroundDecalPrefab()
        {
            Texture2D splatterTex = CreateOrLoadSplatterTexture("Assets/_Project/Materials/Tex_GroundSplatter.png");
            Material decalMat = CreateOrLoadGroundDecalMaterial("Assets/_Project/Materials/Mat_GroundSplatter.mat", splatterTex);

            GameObject root = GameObject.CreatePrimitive(PrimitiveType.Quad);
            root.name = "GroundDecal";
            try
            {
                UnityEngine.Object.DestroyImmediate(root.GetComponent<Collider>());
                MeshRenderer mr = root.GetComponent<MeshRenderer>();
                mr.sharedMaterial = decalMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = true;

                GroundDecalView view = root.AddComponent<GroundDecalView>();
                SetSerializedReference(view, "_meshRenderer", mr);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, GroundDecalPrefabPath);
                return saved.GetComponent<GroundDecalView>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private readonly struct SplatterSquare
        {
            public readonly float Cx;
            public readonly float Cy;
            public readonly float HalfW;
            public readonly float HalfH;
            public readonly float CosA;
            public readonly float SinA;
            public readonly float Shade;

            public SplatterSquare(float cx, float cy, float halfW, float halfH, float angleDeg, float shade)
            {
                Cx = cx;
                Cy = cy;
                HalfW = halfW;
                HalfH = halfH;
                float rad = angleDeg * Mathf.Deg2Rad;
                CosA = Mathf.Cos(rad);
                SinA = Mathf.Sin(rad);
                Shade = shade;
            }
        }

        private static Texture2D CreateOrLoadSplatterTexture(string assetPath)
        {
            // Stylized geometric splatter: overlapping multi-size squares forming a blocky puddle + square droplets
            const int size = 256;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[size * size];

            SplatterSquare[] squares =
            {
                // Core overlapping squares forming an angular stylized puddle
                new SplatterSquare( 0.00f,  0.00f, 0.28f, 0.26f,   8f, 0.88f),
                new SplatterSquare( 0.17f,  0.11f, 0.22f, 0.21f,  34f, 0.96f),
                new SplatterSquare(-0.18f,  0.13f, 0.20f, 0.19f, -19f, 0.84f),
                new SplatterSquare(-0.14f, -0.17f, 0.23f, 0.21f,  22f, 0.93f),
                new SplatterSquare( 0.16f, -0.15f, 0.18f, 0.18f, -38f, 0.82f),
                new SplatterSquare( 0.04f,  0.25f, 0.15f, 0.14f,  52f, 0.99f),
                new SplatterSquare(-0.29f, -0.02f, 0.14f, 0.13f,  12f, 0.90f),
                new SplatterSquare( 0.30f, -0.03f, 0.13f, 0.14f, -14f, 0.94f),
                new SplatterSquare(-0.02f, -0.30f, 0.14f, 0.13f,  41f, 0.86f),

                // Satellite geometric square droplets around the puddle
                new SplatterSquare( 0.48f,  0.28f, 0.085f, 0.080f,  27f, 0.97f),
                new SplatterSquare(-0.46f,  0.30f, 0.078f, 0.078f, -32f, 0.91f),
                new SplatterSquare( 0.42f, -0.36f, 0.090f, 0.082f,  14f, 0.95f),
                new SplatterSquare(-0.44f, -0.34f, 0.082f, 0.082f,  48f, 0.89f),
                new SplatterSquare( 0.58f, -0.06f, 0.058f, 0.055f, -20f, 1.00f),
                new SplatterSquare(-0.56f,  0.04f, 0.055f, 0.055f,  36f, 0.93f),
                new SplatterSquare( 0.16f,  0.52f, 0.065f, 0.062f, -11f, 0.96f),
                new SplatterSquare(-0.18f, -0.50f, 0.068f, 0.065f,  29f, 0.92f),
                new SplatterSquare( 0.56f,  0.46f, 0.045f, 0.045f,  44f, 0.98f),
                new SplatterSquare(-0.54f, -0.50f, 0.048f, 0.045f, -16f, 0.94f),
                new SplatterSquare(-0.12f,  0.56f, 0.044f, 0.044f,  19f, 1.00f)
            };

            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;

                    float alpha = 0f;
                    float shade = 0.92f;

                    for (int s = 0; s < squares.Length; s++)
                    {
                        SplatterSquare sq = squares[s];
                        float dx = nx - sq.Cx;
                        float dy = ny - sq.Cy;
                        float lx = Mathf.Abs(dx * sq.CosA + dy * sq.SinA);
                        float ly = Mathf.Abs(-dx * sq.SinA + dy * sq.CosA);
                        float edgeDist = Mathf.Max(lx - sq.HalfW, ly - sq.HalfH);
                        float sqAlpha = 1f - SmoothEdge(-0.008f, 0.008f, edgeDist);
                        if (sqAlpha > 0.001f)
                        {
                            shade = alpha > 0.01f ? Mathf.Lerp(shade, sq.Shade, sqAlpha) : sq.Shade;
                            if (sqAlpha > alpha)
                            {
                                alpha = sqAlpha;
                            }
                        }
                    }

                    // Strictly zero alpha at quad border so no outer frame edge can ever appear
                    float borderFade = 1f - SmoothEdge(0.90f, 0.98f, Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny)));
                    alpha *= borderFade;

                    byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * shade), 0, 255);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(v, v, v, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();

            byte[] pngBytes = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);
            File.WriteAllBytes(assetPath, pngBytes);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static float SmoothEdge(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static Material CreateOrLoadGroundDecalMaterial(string path, Texture2D splatterTex)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                if (existing.mainTexture == null && splatterTex != null)
                {
                    existing.mainTexture = splatterTex;
                    EditorUtility.SetDirty(existing);
                }

                return existing;
            }

            Shader shader = Shader.Find("Legacy Shaders/Transparent/Diffuse")
                            ?? Shader.Find("Particles/Standard Unlit")
                            ?? Shader.Find("Sprites/Default");
            Material mat = new Material(shader)
            {
                color = Color.white,
                mainTexture = splatterTex,
                enableInstancing = true
            };
            AssetDatabase.CreateAsset(mat, path);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Transform CreateTurnstileBlade(Transform parent, string bladeName, Vector3 scale, Material mat)
        {
            GameObject blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
            blade.name = bladeName;
            blade.transform.SetParent(parent, false);
            blade.transform.localPosition = Vector3.zero;
            blade.transform.localScale = scale;
            blade.GetComponent<Renderer>().sharedMaterial = mat;

            NavMeshModifier bladeIgnoreBake = blade.AddComponent<NavMeshModifier>();
            bladeIgnoreBake.ignoreFromBuild = true;

            NavMeshObstacle obs = blade.AddComponent<NavMeshObstacle>();
            obs.carving = false;
            obs.carveOnlyStationary = false;
            obs.carvingMoveThreshold = 0.50f;
            obs.carvingTimeToStationary = 0.15f;
            return blade.transform;
        }

        private static RuntimeBalanceWindowView CreateRuntimeBalanceWindow(GameObject canvasGo, TMP_FontAsset uiFont)
        {
            GameObject windowGo = new GameObject("RuntimeBalanceWindow");
            windowGo.transform.SetParent(canvasGo.transform, false);
            RectTransform windowRect = windowGo.AddComponent<RectTransform>();
            windowRect.anchorMin = new Vector2(1f, 0.5f);
            windowRect.anchorMax = new Vector2(1f, 0.5f);
            windowRect.pivot = new Vector2(1f, 0.5f);
            windowRect.anchoredPosition = new Vector2(-20f, 0f);
            windowRect.sizeDelta = new Vector2(680f, 760f);

            Image bg = windowGo.AddComponent<Image>();
            bg.color = new Color(0.07f, 0.09f, 0.13f, 0.94f);

            VerticalLayoutGroup rootLayout = windowGo.AddComponent<VerticalLayoutGroup>();
            rootLayout.padding = new RectOffset(14, 14, 12, 12);
            rootLayout.spacing = 8f;
            rootLayout.childControlWidth = true;
            rootLayout.childControlHeight = true;
            rootLayout.childForceExpandWidth = true;
            rootLayout.childForceExpandHeight = false;

            // Header bar
            GameObject headerGo = new GameObject("Header");
            headerGo.transform.SetParent(windowGo.transform, false);
            HorizontalLayoutGroup headerHlg = headerGo.AddComponent<HorizontalLayoutGroup>();
            headerHlg.spacing = 8f;
            headerHlg.childControlWidth = true;
            headerHlg.childControlHeight = true;
            headerHlg.childForceExpandWidth = false;
            headerHlg.childForceExpandHeight = true;
            LayoutElement headerLe = headerGo.AddComponent<LayoutElement>();
            headerLe.preferredHeight = 36f;

            TMP_Text titleText = CreateLabel(headerGo.transform, "Настройка баланса стаи в Play Mode (F1)", 18f, FontStyles.Bold, Color.white, uiFont);
            LayoutElement titleLe = titleText.GetComponent<LayoutElement>();
            titleLe.flexibleWidth = 1f;

            Button headerCloseBtn = CreateButton(headerGo.transform, "X", new Color(0.62f, 0.22f, 0.22f, 1f), uiFont);
            LayoutElement closeLe = headerCloseBtn.GetComponent<LayoutElement>();
            closeLe.preferredWidth = 36f;
            closeLe.minWidth = 36f;

            // Tabs row
            string[] tabTitles = { "Движение", "Ранг", "Бой и Голод", "Стая", "Окружение", "Кровь/VFX" };
            Transform tabRow = CreateButtonRow(windowGo.transform);
            Button[] tabButtons = new Button[tabTitles.Length];
            Image[] tabImages = new Image[tabTitles.Length];
            for (int i = 0; i < tabTitles.Length; i++)
            {
                Button btn = CreateButton(tabRow, tabTitles[i], new Color(0.18f, 0.21f, 0.26f, 1f), uiFont);
                TMP_Text tabTxt = btn.GetComponentInChildren<TMP_Text>();
                if (tabTxt != null) tabTxt.fontSize = 13f;
                tabButtons[i] = btn;
                tabImages[i] = btn.GetComponent<Image>();
            }

            // Tab pages container
            GameObject bodyGo = new GameObject("TabPagesBody");
            bodyGo.transform.SetParent(windowGo.transform, false);
            LayoutElement bodyLe = bodyGo.AddComponent<LayoutElement>();
            bodyLe.flexibleHeight = 1f;
            bodyLe.minHeight = 420f;

            GameObject[] tabPages = new GameObject[tabTitles.Length];
            Transform[] tabContentRoots = new Transform[tabTitles.Length];
            for (int i = 0; i < tabTitles.Length; i++)
            {
                (GameObject pageGo, Transform contentRoot) = CreateScrollableTabPage(bodyGo.transform, $"TabPage_{i}");
                tabPages[i] = pageGo;
                tabContentRoots[i] = contentRoot;
            }

            // Inactive slider row template
            RuntimeBalanceSliderRowView rowTemplate = CreateSliderRowTemplate(windowGo.transform, uiFont);
            rowTemplate.gameObject.SetActive(false);

            // Status bar
            TMP_Text statusText = CreateLabel(windowGo.transform, "Изменения применяются в реальном времени", 13f, FontStyles.Italic, new Color(0.75f, 0.85f, 0.95f, 1f), uiFont);
            statusText.alignment = TextAlignmentOptions.Center;

            // Footer buttons
            Transform footerRow = CreateButtonRow(windowGo.transform);
            Button saveToSoBtn = CreateButton(footerRow, "Переписать SO конфиги", new Color(0.16f, 0.54f, 0.30f, 1f), uiFont);
            TMP_Text saveToSoBtnText = saveToSoBtn.GetComponentInChildren<TMP_Text>();
            Button resetToSoBtn = CreateButton(footerRow, "Сбросить к SO", new Color(0.28f, 0.36f, 0.50f, 1f), uiFont);

            RuntimeBalanceWindowView view = canvasGo.AddComponent<RuntimeBalanceWindowView>();
            SerializedObject so = new SerializedObject(view);
            so.FindProperty("_windowRoot").objectReferenceValue = windowGo;
            so.FindProperty("_rowTemplate").objectReferenceValue = rowTemplate;
            so.FindProperty("_saveToSoButton").objectReferenceValue = saveToSoBtn;
            so.FindProperty("_saveToSoButtonText").objectReferenceValue = saveToSoBtnText;
            so.FindProperty("_resetToSoButton").objectReferenceValue = resetToSoBtn;
            so.FindProperty("_closeButton").objectReferenceValue = headerCloseBtn;
            so.FindProperty("_statusText").objectReferenceValue = statusText;
            SetObjectArrayProperty(so, "_tabButtons", tabButtons);
            SetObjectArrayProperty(so, "_tabButtonImages", tabImages);
            SetObjectArrayProperty(so, "_tabPages", tabPages);
            SetObjectArrayProperty(so, "_tabContentRoots", tabContentRoots);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(view);

            windowGo.SetActive(false);
            return view;
        }

        private static (GameObject, Transform) CreateScrollableTabPage(Transform parent, string pageName)
        {
            GameObject pageGo = new GameObject(pageName);
            pageGo.transform.SetParent(parent, false);
            RectTransform pageRect = pageGo.AddComponent<RectTransform>();
            pageRect.anchorMin = Vector2.zero;
            pageRect.anchorMax = Vector2.one;
            pageRect.offsetMin = Vector2.zero;
            pageRect.offsetMax = Vector2.zero;

            Image pageBg = pageGo.AddComponent<Image>();
            pageBg.color = new Color(0.05f, 0.06f, 0.09f, 0.72f);

            ScrollRect scrollRect = pageGo.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 32f;

            // Viewport
            GameObject viewportGo = new GameObject("Viewport");
            viewportGo.transform.SetParent(pageGo.transform, false);
            RectTransform viewportRect = viewportGo.AddComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = new Vector2(4f, 4f);
            viewportRect.offsetMax = new Vector2(-18f, -4f);
            viewportGo.AddComponent<RectMask2D>();
            Image viewportImg = viewportGo.AddComponent<Image>();
            viewportImg.color = new Color(0f, 0f, 0f, 0f);

            // Content
            GameObject contentGo = new GameObject("Content");
            contentGo.transform.SetParent(viewportGo.transform, false);
            RectTransform contentRect = contentGo.AddComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = Vector2.zero;

            VerticalLayoutGroup contentVlg = contentGo.AddComponent<VerticalLayoutGroup>();
            contentVlg.padding = new RectOffset(6, 6, 6, 6);
            contentVlg.spacing = 6f;
            contentVlg.childControlWidth = true;
            contentVlg.childControlHeight = true;
            contentVlg.childForceExpandWidth = true;
            contentVlg.childForceExpandHeight = false;

            ContentSizeFitter contentFitter = contentGo.AddComponent<ContentSizeFitter>();
            contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Vertical Scrollbar
            GameObject scrollbarGo = new GameObject("Scrollbar");
            scrollbarGo.transform.SetParent(pageGo.transform, false);
            RectTransform sbRect = scrollbarGo.AddComponent<RectTransform>();
            sbRect.anchorMin = new Vector2(1f, 0f);
            sbRect.anchorMax = Vector2.one;
            sbRect.pivot = new Vector2(1f, 0.5f);
            sbRect.offsetMin = new Vector2(-14f, 4f);
            sbRect.offsetMax = new Vector2(-2f, -4f);

            Image sbBg = scrollbarGo.AddComponent<Image>();
            sbBg.color = new Color(0.12f, 0.14f, 0.18f, 0.9f);
            Scrollbar scrollbar = scrollbarGo.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;

            GameObject slideArea = new GameObject("SlidingArea");
            slideArea.transform.SetParent(scrollbarGo.transform, false);
            RectTransform slideRect = slideArea.AddComponent<RectTransform>();
            slideRect.anchorMin = Vector2.zero;
            slideRect.anchorMax = Vector2.one;
            slideRect.offsetMin = Vector2.zero;
            slideRect.offsetMax = Vector2.zero;

            GameObject handleGo = new GameObject("Handle");
            handleGo.transform.SetParent(slideArea.transform, false);
            RectTransform handleRect = handleGo.AddComponent<RectTransform>();
            handleRect.anchorMin = Vector2.zero;
            handleRect.anchorMax = Vector2.one;
            handleRect.offsetMin = Vector2.zero;
            handleRect.offsetMax = Vector2.zero;
            Image handleImg = handleGo.AddComponent<Image>();
            handleImg.color = new Color(0.38f, 0.52f, 0.68f, 1f);

            scrollbar.handleRect = handleRect;
            scrollbar.targetGraphic = handleImg;

            scrollRect.viewport = viewportRect;
            scrollRect.content = contentRect;
            scrollRect.verticalScrollbar = scrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;

            return (pageGo, contentGo.transform);
        }

        private static RuntimeBalanceSliderRowView CreateSliderRowTemplate(Transform parent, TMP_FontAsset uiFont)
        {
            GameObject rowGo = new GameObject("SliderRowTemplate");
            rowGo.transform.SetParent(parent, false);
            Image rowBg = rowGo.AddComponent<Image>();
            rowBg.color = new Color(0.11f, 0.14f, 0.19f, 0.85f);

            LayoutElement rowLe = rowGo.AddComponent<LayoutElement>();
            rowLe.minHeight = 38f;
            rowLe.preferredHeight = 38f;

            HorizontalLayoutGroup hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(10, 10, 4, 4);
            hlg.spacing = 10f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            // Label
            GameObject labelGo = new GameObject("Label");
            labelGo.transform.SetParent(rowGo.transform, false);
            TextMeshProUGUI labelTmp = labelGo.AddComponent<TextMeshProUGUI>();
            if (uiFont != null) labelTmp.font = uiFont;
            labelTmp.text = "Параметр";
            labelTmp.fontSize = 13.5f;
            labelTmp.color = new Color(0.92f, 0.94f, 0.98f, 1f);
            labelTmp.alignment = TextAlignmentOptions.MidlineLeft;
            labelTmp.enableWordWrapping = false;
            LayoutElement labelLe = labelGo.AddComponent<LayoutElement>();
            labelLe.minWidth = 235f;
            labelLe.preferredWidth = 235f;
            labelLe.preferredHeight = 28f;

            // Slider
            GameObject sliderGo = new GameObject("Slider");
            sliderGo.transform.SetParent(rowGo.transform, false);
            sliderGo.AddComponent<RectTransform>();
            Slider slider = sliderGo.AddComponent<Slider>();
            LayoutElement sliderLe = sliderGo.AddComponent<LayoutElement>();
            sliderLe.flexibleWidth = 1f;
            sliderLe.minWidth = 165f;
            sliderLe.preferredHeight = 22f;

            GameObject bgGo = new GameObject("Background");
            bgGo.transform.SetParent(sliderGo.transform, false);
            RectTransform bgRect = bgGo.AddComponent<RectTransform>();
            bgRect.anchorMin = new Vector2(0f, 0.3f);
            bgRect.anchorMax = new Vector2(1f, 0.7f);
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;
            Image bgImg = bgGo.AddComponent<Image>();
            bgImg.color = new Color(0.22f, 0.26f, 0.34f, 1f);

            GameObject fillAreaGo = new GameObject("FillArea");
            fillAreaGo.transform.SetParent(sliderGo.transform, false);
            RectTransform fillAreaRect = fillAreaGo.AddComponent<RectTransform>();
            fillAreaRect.anchorMin = new Vector2(0f, 0.3f);
            fillAreaRect.anchorMax = new Vector2(1f, 0.7f);
            fillAreaRect.offsetMin = new Vector2(4f, 0f);
            fillAreaRect.offsetMax = new Vector2(-4f, 0f);

            GameObject fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(fillAreaGo.transform, false);
            RectTransform fillRect = fillGo.AddComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            Image fillImg = fillGo.AddComponent<Image>();
            fillImg.color = new Color(0.24f, 0.68f, 0.92f, 1f);

            GameObject handleAreaGo = new GameObject("HandleSlideArea");
            handleAreaGo.transform.SetParent(sliderGo.transform, false);
            RectTransform handleAreaRect = handleAreaGo.AddComponent<RectTransform>();
            handleAreaRect.anchorMin = Vector2.zero;
            handleAreaRect.anchorMax = Vector2.one;
            handleAreaRect.offsetMin = new Vector2(8f, 0f);
            handleAreaRect.offsetMax = new Vector2(-8f, 0f);

            GameObject handleGo = new GameObject("Handle");
            handleGo.transform.SetParent(handleAreaGo.transform, false);
            RectTransform handleRect = handleGo.AddComponent<RectTransform>();
            handleRect.sizeDelta = new Vector2(16f, 20f);
            Image handleImg = handleGo.AddComponent<Image>();
            handleImg.color = Color.white;

            slider.fillRect = fillRect;
            slider.handleRect = handleRect;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;

            // Value label
            GameObject valueGo = new GameObject("Value");
            valueGo.transform.SetParent(rowGo.transform, false);
            TextMeshProUGUI valueTmp = valueGo.AddComponent<TextMeshProUGUI>();
            if (uiFont != null) valueTmp.font = uiFont;
            valueTmp.text = "0.00";
            valueTmp.fontSize = 13.5f;
            valueTmp.fontStyle = FontStyles.Bold;
            valueTmp.color = new Color(0.55f, 0.92f, 1f, 1f);
            valueTmp.alignment = TextAlignmentOptions.MidlineRight;
            valueTmp.enableWordWrapping = false;
            LayoutElement valueLe = valueGo.AddComponent<LayoutElement>();
            valueLe.minWidth = 76f;
            valueLe.preferredWidth = 76f;
            valueLe.preferredHeight = 28f;

            RuntimeBalanceSliderRowView rowView = rowGo.AddComponent<RuntimeBalanceSliderRowView>();
            SetSerializedReference(rowView, "_labelText", labelTmp);
            SetSerializedReference(rowView, "_slider", slider);
            SetSerializedReference(rowView, "_valueText", valueTmp);
            return rowView;
        }

        private static void SetObjectArrayProperty<T>(SerializedObject so, string propertyName, T[] values) where T : UnityEngine.Object
        {
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null)
            {
                throw new InvalidOperationException($"SerializedProperty '{propertyName}' not found.");
            }

            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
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

        private static Material CreateOrLoadColorMaterial(
            string path,
            Color color,
            float smoothness = 0.25f,
            float metallic = 0f,
            Texture2D mainTexture = null,
            Vector2? textureScale = null)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool isNew = mat == null;
            if (isNew)
            {
                Shader shader = Shader.Find("Standard");
                mat = new Material(shader);
            }

            mat.color = color;
            mat.mainTexture = mainTexture;
            if (textureScale.HasValue)
            {
                mat.mainTextureScale = textureScale.Value;
            }
            else
            {
                mat.mainTextureScale = Vector2.one;
            }

            if (mat.HasProperty("_Glossiness"))
            {
                mat.SetFloat("_Glossiness", Mathf.Clamp01(smoothness));
            }

            if (mat.HasProperty("_Metallic"))
            {
                mat.SetFloat("_Metallic", Mathf.Clamp01(metallic));
            }

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, path);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateSnowMaterial(
            string path,
            Color snowColor,
            Color driftTint,
            Color shadowTint,
            Color iceColor,
            float iceCoverage,
            float bumpStrength)
        {
            Shader shader = Shader.Find("WolfPack/StylizedWinterSnow") ?? Shader.Find("Standard");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool isNew = mat == null;
            if (isNew)
            {
                mat = new Material(shader);
            }
            else
            {
                mat.shader = shader;
            }

            mat.mainTexture = null;
            if (mat.HasProperty("_SnowColor")) mat.SetColor("_SnowColor", snowColor);
            if (mat.HasProperty("_SnowDriftTint")) mat.SetColor("_SnowDriftTint", driftTint);
            if (mat.HasProperty("_SnowShadowTint")) mat.SetColor("_SnowShadowTint", shadowTint);
            if (mat.HasProperty("_IceColor")) mat.SetColor("_IceColor", iceColor);
            if (mat.HasProperty("_IceCrackColor")) mat.SetColor("_IceCrackColor", new Color(0.82f, 0.92f, 0.99f, 1f));
            if (mat.HasProperty("_DriftScale")) mat.SetFloat("_DriftScale", 0.068f);
            if (mat.HasProperty("_IceScale")) mat.SetFloat("_IceScale", 0.085f);
            if (mat.HasProperty("_IceCoverage")) mat.SetFloat("_IceCoverage", iceCoverage);
            if (mat.HasProperty("_BumpStrength")) mat.SetFloat("_BumpStrength", bumpStrength);
            if (mat.HasProperty("_SnowSmoothness")) mat.SetFloat("_SnowSmoothness", 0.15f);
            if (mat.HasProperty("_IceSmoothness")) mat.SetFloat("_IceSmoothness", 0.84f);
            if (mat.HasProperty("_SparkleStrength")) mat.SetFloat("_SparkleStrength", 0.18f);

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, path);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ConfigureWinterLightingAndAtmosphere()
        {
            Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>();
            Light dirLight = null;
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional)
                {
                    dirLight = lights[i];
                    break;
                }
            }

            if (dirLight != null)
            {
                dirLight.transform.rotation = Quaternion.Euler(42f, -35f, 0f);
                dirLight.color = new Color(1.0f, 0.96f, 0.91f, 1f);
                dirLight.intensity = 1.02f;
                dirLight.shadows = LightShadows.Soft;
                dirLight.shadowStrength = 0.62f;
            }

            // Crisp icy-blue December shadows on snow via Trilight ambient
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.70f, 0.88f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.70f, 0.78f, 0.86f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.38f, 0.46f, 0.58f, 1f);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.74f, 0.82f, 0.91f, 1f);
            RenderSettings.fogStartDistance = 115f;
            RenderSettings.fogEndDistance = 250f;
        }

        private static void CreateWinterPineRim(Transform envParent)
        {
            Material trunkMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_WinterTrunk.mat", new Color(0.34f, 0.25f, 0.19f, 1f), 0.12f);
            Material foliageMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_WinterPine.mat", new Color(0.16f, 0.34f, 0.28f, 1f), 0.15f);
            Material snowCapMat = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_WinterSnowCap.mat", new Color(0.92f, 0.96f, 0.99f, 1f), 0.14f);

            GameObject forestRoot = new GameObject("WinterPines_Rim");
            forestRoot.transform.SetParent(envParent, false);

            // Stylized low-poly snowy spruces framing the expanded 140x140m outer rim
            Vector4[] treeSpecs =
            {
                new Vector4(-64.0f,  63.0f, 1.45f,  12f),
                new Vector4(-58.0f,  65.0f, 1.15f,  45f),
                new Vector4(-65.0f,  48.0f, 1.30f, -22f),
                new Vector4(-64.5f,  26.0f, 1.35f,  30f),
                new Vector4(-63.5f,  19.0f, 1.00f,  70f),
                new Vector4(-64.5f,  -4.0f, 1.30f, -15f),
                new Vector4(-64.0f, -24.0f, 1.25f,  42f),
                new Vector4(-64.5f, -58.0f, 1.40f, -30f),
                new Vector4(-42.0f,  64.5f, 1.35f,  18f),
                new Vector4(-24.0f,  65.0f, 1.15f, -35f),
                new Vector4(-18.0f,  63.5f, 1.40f,  52f),
                new Vector4(  4.0f,  64.5f, 1.25f,  10f),
                new Vector4( 20.0f,  64.0f, 1.35f, -28f),
                new Vector4( 48.0f,  64.5f, 1.40f,  25f),
                new Vector4( 64.0f,  63.0f, 1.50f,  35f),
                new Vector4( 64.5f,  42.0f, 1.25f,  55f),
                new Vector4( 64.0f,  22.0f, 1.35f, -18f),
                new Vector4( 65.0f,   2.0f, 1.20f,  64f),
                new Vector4( 64.5f, -24.0f, 1.35f, -15f),
                new Vector4( 64.0f, -46.0f, 1.25f,  40f),
                new Vector4( 63.5f, -62.5f, 1.50f,  20f),
                new Vector4( 57.0f, -64.5f, 1.10f, -28f),
                new Vector4( 36.0f, -64.0f, 1.30f,  12f),
                new Vector4( 18.0f, -64.5f, 1.20f, -42f),
                new Vector4( -4.0f, -64.0f, 1.35f,  28f),
                new Vector4(-22.0f, -64.5f, 1.20f,  15f)
            };

            for (int i = 0; i < treeSpecs.Length; i++)
            {
                Vector4 spec = treeSpecs[i];
                GameObject tree = new GameObject($"SnowPine_{i + 1}");
                tree.transform.SetParent(forestRoot.transform, false);
                tree.transform.position = new Vector3(spec.x, 0f, spec.y);
                tree.transform.rotation = Quaternion.Euler(0f, spec.w, 0f);
                tree.transform.localScale = Vector3.one * spec.z;

                GameObject trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                trunk.name = "Trunk";
                trunk.transform.SetParent(tree.transform, false);
                trunk.transform.localPosition = new Vector3(0f, 0.65f, 0f);
                trunk.transform.localScale = new Vector3(0.42f, 0.65f, 0.42f);
                trunk.GetComponent<Renderer>().sharedMaterial = trunkMat;
                NavMeshModifier trunkMod = trunk.AddComponent<NavMeshModifier>();
                trunkMod.overrideArea = true;
                trunkMod.area = 1;

                // Three stacked stylized low-poly boxy foliage tiers + snow cap
                CreatePineTier(tree.transform, "Tier_Bottom", 1.55f, 2.25f, 1.15f, 0f, foliageMat);
                CreatePineTier(tree.transform, "Tier_Mid",    2.55f, 1.70f, 1.05f, 24f, foliageMat);
                CreatePineTier(tree.transform, "Tier_Top",    3.42f, 1.10f, 0.90f, 48f, foliageMat);
                CreatePineTier(tree.transform, "Snow_Cap",    3.92f, 0.72f, 0.36f, 48f, snowCapMat);
            }
        }

        private static void CreatePineTier(Transform parent, string tierName, float y, float width, float height, float yawDeg, Material mat)
        {
            GameObject tier = GameObject.CreatePrimitive(PrimitiveType.Cube);
            tier.name = tierName;
            tier.transform.SetParent(parent, false);
            tier.transform.localPosition = new Vector3(0f, y, 0f);
            tier.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            tier.transform.localScale = new Vector3(width, height, width);
            UnityEngine.Object.DestroyImmediate(tier.GetComponent<Collider>());
            tier.GetComponent<Renderer>().sharedMaterial = mat;
            NavMeshModifier mod = tier.AddComponent<NavMeshModifier>();
            mod.ignoreFromBuild = true;
        }

        private static void CreateWinterSnowfall(Transform envParent)
        {
            Material snowParticleMat = CreateOrLoadParticleMaterial("Assets/_Project/Materials/Mat_SnowflakeParticle.mat");
            Mesh cubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");

            GameObject go = new GameObject("WinterSnowfall");
            go.transform.SetParent(envParent, false);
            go.transform.position = new Vector3(0f, 18f, 0f);

            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = true;
            main.loop = true;
            main.prewarm = true;
            main.duration = 10f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(7.5f, 10.5f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.11f, 0.22f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.95f, 0.98f, 1.0f, 0.92f),
                new Color(0.82f, 0.90f, 0.98f, 0.85f));
            main.maxParticles = 760;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 90f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(144f, 1f, 144f);

            ParticleSystem.VelocityOverLifetimeModule vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-1.1f, -0.35f);
            vel.y = new ParticleSystem.MinMaxCurve(-2.2f, -1.5f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.55f, 0.35f);

            ParticleSystem.RotationOverLifetimeModule rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);
            rot.y = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);
            rot.z = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);

            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = cubeMesh;
            renderer.sharedMaterial = snowParticleMat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private static void AddBlendChild(
            BlendTree tree,
            Dictionary<string, AnimationClip> clips,
            string clipName,
            Vector2 position,
            float timeScale = 1f)
        {
            if (clips.TryGetValue(clipName, out AnimationClip clip))
            {
                tree.AddChild(clip, position);
                if (Mathf.Abs(timeScale - 1f) > 0.001f)
                {
                    ChildMotion[] children = tree.children;
                    children[children.Length - 1].timeScale = timeScale;
                    tree.children = children;
                }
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

            SetFloatIfZero(balance, "AngularTurnSpeed", 110f);
            SetFloatIfZero(balance, "RunTurnRateMultiplier", 0.65f);
            SetFloatIfZero(balance, "TurnSlowdownMax", 0.44f);
            SetFloatIfZero(balance, "TurnInertiaResponsiveness", 4.6f);
            SetFloatIfZero(balance, "TurnCadenceBoostMax", 0.42f);
            SetFloatIfZero(balance, "PivotStopAngleDegrees", 78f);
            SetFloatIfZero(balance, "PivotInPlaceTurnSpeed", 185f);
            SetFloatIfZero(balance, "PivotExitAngleDegrees", 32f);
            SetFloatIfZero(balance, "WalkAnimSpeedScale", 1.0f);
            SetFloatIfZero(balance, "RunAnimSpeedScale", 1.0f);
            SetFloatIfZero(balance, "PivotAnimSpeedScale", 1.55f);
            SetFloatIfZero(balance, "TurnAnimSensitivity", 1.0f);
            SetFloatIfZero(balance, "LocomotionTurnDampTime", 0.20f);
            SetFloatIfZero(balance, "TurnBankMaxDegrees", 6.0f);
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
            SetFloatIfZero(balance, "RankSpeedBonusMax", 0.42f);
            SetFloatIfZero(balance, "RankDamageBonusMax", 1.10f);
            SetFloatIfZero(balance, "SatietyDamageBonusMax", 0.35f);
            SetFloatIfZero(balance, "DuelPowerInfluence", 0.65f);
            SetFloatIfZero(balance, "MaxHealth", 100f);
            SetFloatIfZero(balance, "DuelLoserDamage", 28f);
            SetFloatIfZero(balance, "DuelWinnerDamage", 10f);
            SetFloatIfZero(balance, "HealthRegenWhenSatiatedPerSec", 3.5f);
            SetFloatIfZero(balance, "DeathAnimationDuration", 2.0f);
            SetFloatIfZero(balance, "HungerAggressionMultiplier", 2.8f);
            SetFloatIfZero(balance, "SatiatedIdleRestChance", 0.45f);
            SetFloatIfZero(balance, "SatiatedRestLieDownChance", 0.80f);
            SetFloatIfZero(balance, "SatietyPerEatSecond", 22.0f);
            SetFloatIfZero(balance, "SatietyPerAttackHit", 6.0f);
            SetFloatIfZero(balance, "HungerDecayPerSecond", 1.35f);
            SetFloatIfZero(balance, "SatietyFullThreshold", 92f);
            SetFloatIfZero(balance, "DesperateHungerThreshold", 20f);
            SetFloatIfZero(balance, "RestDurationMin", 6.0f);
            SetFloatIfZero(balance, "RestDurationMax", 12.0f);
            SetFloatIfZero(balance, "RestRetreatDistance", 7.5f);
            SetFloatIfZero(balance, "RivalryMaxRankDiff", 16f);
            SetFloatIfZero(balance, "DuelTriggerDistance", 1.9f);
            SetFloatIfZero(balance, "DuelSnoutDistance", 0.75f);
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
            arrow.sharedMaterial = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_FormationArrow.mat", new Color(0.10f, 0.56f, 0.92f, 1f), 0.3f);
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
            line.sharedMaterial = CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_QueueLine.mat", new Color(0.95f, 0.54f, 0.08f, 1f), 0.3f);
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

            SetFloatIfZero(balance, "BodyLengthFront", 1.14f);
            SetFloatIfZero(balance, "BodyLengthBack", 1.02f);
            SetFloatIfZero(balance, "BodyCapsuleRadius", 0.48f);
            SetFloatIfZero(balance, "HardOverlapResolution", 0.70f);
            SetFloatIfZero(balance, "WallClearanceMargin", 0.24f);
            SetFloatIfZero(balance, "HighRankAvoidanceGap", 24f);
            SetFloatIfZero(balance, "HighRankAvoidanceRadius", 3.6f);
            SetFloatIfZero(balance, "HighRankAvoidanceWeight", 2.8f);
            SetFloatIfZero(balance, "CrowdDensityRadius", 3.8f);
            SetFloatIfZero(balance, "CrowdSlowdownMax", 0.38f);
            SetFloatIfZero(balance, "OpenSpaceSpeedBoost", 0.15f);
            SetFloatIfZero(balance, "OvertakeLookaheadDistance", 4.2f);
            SetFloatIfZero(balance, "OvertakeLateralWeight", 3.8f);
            SetFloatIfZero(balance, "FlankArcOffset", 3.2f);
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
