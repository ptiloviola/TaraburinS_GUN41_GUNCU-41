using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace WolfPack.Editor
{
    /// <summary>
    /// One-click importer and AnimatorController wiring tool for WolfPack_Animations_v1.
    /// Reads ANIMATION_MANIFEST.json as the single source of truth, configures ModelImporter
    /// settings on all 29 FBX files (Generic Rig, NoAvatar, loopTime, tight compression),
    /// updates WolfAnimatorController.controller IN-PLACE with isolated O(1) states, and wires
    /// T1_Walk_Reverse_Clean into LocomotionBlendTree's negative-Speed row.
    /// </summary>
    public static class WolfAnimationPackImporterTool
    {
        private const string PackRoot = "Assets/_Project/Models/WolfPack_Animations_v1";
        private const string ManifestAssetPath = PackRoot + "/ANIMATION_MANIFEST.json";
        private const string PatchV11ManifestAssetPath = "Assets/_Project/Models/WolfPack_Animations_Patch_v1.1/PATCH_MANIFEST.json";
        private const string AnimatorControllerPath = "Assets/_Project/Animations/WolfAnimatorController.controller";
        private const string WalkReverseClipId = "T1_Walk_Reverse_Clean";

        [Serializable]
        private sealed class ManifestRoot
        {
            public ManifestClipEntry[] clips;
        }

        [Serializable]
        private sealed class ManifestClipEntry
        {
            public string id;
            public string take;
            public string fbx;
            public string type;
        }

        [Serializable]
        private sealed class PatchManifestRoot
        {
            public string patch_id;
            public string base_version;
            public string target_version;
            public PatchOperationEntry[] operations;
        }

        [Serializable]
        private sealed class PatchOperationEntry
        {
            public string operation;
            public string id;
            public string path;
            public string take;
            public string previous_revision;
            public string new_revision;
        }

        [MenuItem("Tools/Wolf Pack/Wire Incremental Patch v1.1 (7 clips only)")]
        public static void WireIncrementalPatchV11()
        {
            if (!File.Exists(PatchV11ManifestAssetPath))
            {
                Debug.LogError($"[WolfAnimationPackImporterTool] Patch manifest not found at '{PatchV11ManifestAssetPath}'.");
                return;
            }

            if (!File.Exists(ManifestAssetPath))
            {
                Debug.LogError($"[WolfAnimationPackImporterTool] Library manifest not found at '{ManifestAssetPath}'.");
                return;
            }

            PatchManifestRoot patch = JsonUtility.FromJson<PatchManifestRoot>(File.ReadAllText(PatchV11ManifestAssetPath));
            ManifestRoot manifest = JsonUtility.FromJson<ManifestRoot>(File.ReadAllText(ManifestAssetPath));
            if (patch == null || patch.operations == null || patch.operations.Length == 0 || manifest == null || manifest.clips == null)
            {
                Debug.LogError("[WolfAnimationPackImporterTool] Failed to parse PATCH_MANIFEST.json or ANIMATION_MANIFEST.json.");
                return;
            }

            var clipTypesById = new Dictionary<string, string>(manifest.clips.Length, StringComparer.Ordinal);
            for (int i = 0; i < manifest.clips.Length; i++)
            {
                ManifestClipEntry e = manifest.clips[i];
                if (e != null && !string.IsNullOrEmpty(e.id))
                {
                    clipTypesById[e.id] = e.type;
                }
            }

            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(AnimatorControllerPath);
            if (controller == null)
            {
                Debug.LogError($"[WolfAnimationPackImporterTool] AnimatorController not found at '{AnimatorControllerPath}'.");
                return;
            }

            int addedConfigured = 0;
            int updatedVerified = 0;
            int bindingErrors = 0;

            try
            {
                AssetDatabase.StartAssetEditing();
                for (int i = 0; i < patch.operations.Length; i++)
                {
                    PatchOperationEntry op = patch.operations[i];
                    if (op == null || string.IsNullOrEmpty(op.id) || string.IsNullOrEmpty(op.path))
                    {
                        continue;
                    }

                    string fbxPath = $"{PackRoot}/{op.path.Replace('\\', '/')}";
                    var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                    if (importer == null)
                    {
                        Debug.LogError($"[WolfAnimationPackImporterTool] Missing FBX at '{fbxPath}' for {op.operation} '{op.id}'.");
                        bindingErrors++;
                        continue;
                    }

                    if (string.Equals(op.operation, "Add", StringComparison.OrdinalIgnoreCase))
                    {
                        clipTypesById.TryGetValue(op.id, out string clipType);
                        bool shouldLoop = string.Equals(clipType, "Loop", StringComparison.OrdinalIgnoreCase);
                        ConfigureModelImporter(importer, shouldLoop);
                        importer.SaveAndReimport();
                        addedConfigured++;
                    }
                    else if (string.Equals(op.operation, "Update", StringComparison.OrdinalIgnoreCase))
                    {
                        // Preserve existing .meta and import settings on Update operations!
                        // Only verify critical invariants without rewriting unrelated settings.
                        if (!importer.preserveHierarchy)
                        {
                            Debug.LogWarning($"[WolfAnimationPackImporterTool] Updated FBX '{fbxPath}' had preserveHierarchy=false; restoring true.");
                            importer.preserveHierarchy = true;
                            importer.SaveAndReimport();
                        }
                        else
                        {
                            AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
                        }

                        updatedVerified++;
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.Refresh();
            }

            AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
            var existingStates = new Dictionary<string, AnimatorState>(StringComparer.Ordinal);
            ChildAnimatorState[] currentStates = stateMachine.states;
            float maxY = 0f;
            for (int i = 0; i < currentStates.Length; i++)
            {
                if (currentStates[i].state != null)
                {
                    existingStates[currentStates[i].state.name] = currentStates[i].state;
                    if (currentStates[i].position.x >= 500f && currentStates[i].position.y > maxY)
                    {
                        maxY = currentStates[i].position.y;
                    }
                }
            }

            int statesAdded = 0;
            int statesChecked = 0;
            int verifiedBindings = 0;
            int nextRow = 1;

            for (int i = 0; i < patch.operations.Length; i++)
            {
                PatchOperationEntry op = patch.operations[i];
                if (op == null || string.IsNullOrEmpty(op.id) || string.IsNullOrEmpty(op.path))
                {
                    continue;
                }

                string fbxPath = $"{PackRoot}/{op.path.Replace('\\', '/')}";
                string guid = AssetDatabase.AssetPathToGUID(fbxPath);
                AnimationClip clip = LoadFirstAnimationClip(fbxPath, op.take);
                if (clip == null)
                {
                    Debug.LogError($"[WolfAnimationPackImporterTool] Clip '{op.id}' (take='{op.take}') could not be loaded from '{fbxPath}'.");
                    bindingErrors++;
                    continue;
                }

                if (VerifyClipBindings(op.id, clip))
                {
                    verifiedBindings++;
                }
                else
                {
                    bindingErrors++;
                }

                if (existingStates.TryGetValue(op.id, out AnimatorState existing))
                {
                    if (existing.motion != clip)
                    {
                        Debug.LogWarning($"[WolfAnimationPackImporterTool] State '{op.id}' motion reference differed; rebinding to '{clip.name}'.");
                        existing.motion = clip;
                        EditorUtility.SetDirty(existing);
                    }

                    statesChecked++;
                }
                else
                {
                    AnimatorState created = stateMachine.AddState(op.id, new Vector3(560f, maxY + nextRow * 48f, 0f));
                    created.motion = clip;
                    created.speed = 1f;
                    created.writeDefaultValues = true;
                    EditorUtility.SetDirty(created);
                    statesAdded++;
                    nextRow++;
                }

                Debug.Log(
                    $"[WolfAnimationPackImporterTool] [{op.operation}] {op.id} ({op.new_revision}) | " +
                    $"take='{clip.name}' | dur={clip.length:0.000}s | loop={clip.isLooping} | guid={guid}");
            }

            EditorUtility.SetDirty(stateMachine);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(
                $"[WolfAnimationPackImporterTool] Incremental Patch {patch.patch_id} complete! " +
                $"Add configured={addedConfigured}, Update preserved={updatedVerified} (27 other clips untouched); " +
                $"States added={statesAdded}, existing verified={statesChecked}; " +
                $"Verified curve bindings={verifiedBindings}/{patch.operations.Length} (errors={bindingErrors}).");
        }

        [MenuItem("Tools/Wolf Pack/Import & Wire WolfPack_Animations_v1")]
        public static void ImportAndWireAnimationPack()
        {
            if (!File.Exists(ManifestAssetPath))
            {
                Debug.LogError($"[WolfAnimationPackImporterTool] Manifest not found at '{ManifestAssetPath}'.");
                return;
            }

            string json = File.ReadAllText(ManifestAssetPath);
            ManifestRoot manifest = JsonUtility.FromJson<ManifestRoot>(json);
            if (manifest == null || manifest.clips == null || manifest.clips.Length == 0)
            {
                Debug.LogError("[WolfAnimationPackImporterTool] Failed to parse clips from ANIMATION_MANIFEST.json.");
                return;
            }

            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(AnimatorControllerPath);
            if (controller == null)
            {
                Debug.LogError($"[WolfAnimationPackImporterTool] AnimatorController not found at '{AnimatorControllerPath}'.");
                return;
            }

            int configuredCount = 0;
            int loopCount = 0;
            int missingFbxCount = 0;
            var loadedClips = new Dictionary<string, AnimationClip>(manifest.clips.Length, StringComparer.Ordinal);

            try
            {
                AssetDatabase.StartAssetEditing();
                for (int i = 0; i < manifest.clips.Length; i++)
                {
                    ManifestClipEntry entry = manifest.clips[i];
                    if (entry == null || string.IsNullOrEmpty(entry.id) || string.IsNullOrEmpty(entry.fbx))
                    {
                        continue;
                    }

                    string fbxPath = $"{PackRoot}/{entry.fbx.Replace('\\', '/')}";
                    var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                    if (importer == null)
                    {
                        Debug.LogWarning($"[WolfAnimationPackImporterTool] FBX importer not found for '{entry.id}' at '{fbxPath}'.");
                        missingFbxCount++;
                        continue;
                    }

                    bool shouldLoop = string.Equals(entry.type, "Loop", StringComparison.OrdinalIgnoreCase);
                    ConfigureModelImporter(importer, shouldLoop);
                    importer.SaveAndReimport();
                    configuredCount++;
                    if (shouldLoop)
                    {
                        loopCount++;
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.Refresh();
            }

            for (int i = 0; i < manifest.clips.Length; i++)
            {
                ManifestClipEntry entry = manifest.clips[i];
                if (entry == null || string.IsNullOrEmpty(entry.id) || string.IsNullOrEmpty(entry.fbx))
                {
                    continue;
                }

                string fbxPath = $"{PackRoot}/{entry.fbx.Replace('\\', '/')}";
                AnimationClip clip = LoadFirstAnimationClip(fbxPath, entry.take);
                if (clip == null)
                {
                    Debug.LogWarning($"[WolfAnimationPackImporterTool] No AnimationClip found inside '{fbxPath}' (id='{entry.id}').");
                    continue;
                }

                loadedClips[entry.id] = clip;
            }

            AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
            var existingStates = new Dictionary<string, AnimatorState>(StringComparer.Ordinal);
            ChildAnimatorState[] currentStates = stateMachine.states;
            for (int i = 0; i < currentStates.Length; i++)
            {
                if (currentStates[i].state != null)
                {
                    existingStates[currentStates[i].state.name] = currentStates[i].state;
                }
            }

            int addedStates = 0;
            int updatedStates = 0;
            int layoutRow = 0;
            for (int i = 0; i < manifest.clips.Length; i++)
            {
                ManifestClipEntry entry = manifest.clips[i];
                if (entry == null || string.IsNullOrEmpty(entry.id) || !loadedClips.TryGetValue(entry.id, out AnimationClip clip))
                {
                    continue;
                }

                if (existingStates.TryGetValue(entry.id, out AnimatorState existing))
                {
                    existing.motion = clip;
                    existing.speed = 1f;
                    existing.writeDefaultValues = true;
                    EditorUtility.SetDirty(existing);
                    updatedStates++;
                }
                else
                {
                    AnimatorState created = stateMachine.AddState(entry.id, new Vector3(560f, layoutRow * 48f, 0f));
                    created.motion = clip;
                    created.speed = 1f;
                    created.writeDefaultValues = true;
                    EditorUtility.SetDirty(created);
                    addedStates++;
                }

                layoutRow++;
            }

            int reverseChildrenUpdated = 0;
            if (loadedClips.TryGetValue(WalkReverseClipId, out AnimationClip reverseClip)
                && existingStates.TryGetValue("Locomotion", out AnimatorState locomotionState)
                && locomotionState.motion is BlendTree locomotionTree)
            {
                ChildMotion[] children = locomotionTree.children;
                for (int i = 0; i < children.Length; i++)
                {
                    if (children[i].position.y < -0.1f)
                    {
                        children[i].motion = reverseClip;
                        children[i].timeScale = 1f;
                        reverseChildrenUpdated++;
                    }
                }

                locomotionTree.children = children;
                EditorUtility.SetDirty(locomotionTree);
            }

            int verifiedClips = 0;
            int bindingErrors = 0;
            foreach (KeyValuePair<string, AnimationClip> pair in loadedClips)
            {
                if (VerifyClipBindings(pair.Key, pair.Value))
                {
                    verifiedClips++;
                }
                else
                {
                    bindingErrors++;
                }
            }

            EditorUtility.SetDirty(stateMachine);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(
                $"[WolfAnimationPackImporterTool] Done! Configured FBX: {configuredCount}/{manifest.clips.Length} " +
                $"(loops={loopCount}, missing={missingFbxCount}, preserveHierarchy=true); " +
                $"Verified curve bindings: {verifiedClips}/{loadedClips.Count} (errors={bindingErrors}); " +
                $"Animator states added={addedStates}, updated={updatedStates}; " +
                $"LocomotionBlendTree reverse slots wired={reverseChildrenUpdated}.");
        }

        private static void ConfigureModelImporter(ModelImporter importer, bool shouldLoop)
        {
            // CRITICAL: Animation-only FBX files contain a single root node ("Armature" at Lcl Scaling 100).
            // Without preserveHierarchy = true, Unity collapses "Armature" into the prefab root ("") which:
            //   1) applies Armature's 100x scale curve directly to WolfModel (100x giant wolves!), and
            //   2) strips the "Armature/" prefix from every bone curve path so bones stop binding!
            importer.preserveHierarchy = true;

            importer.animationType = ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importAnimation = true;
            importer.resampleCurves = true;

            // Tighter optimal compression preserves ground-contact precision on SideStep, Reverse & Pivot_180
            importer.animationCompression = ModelImporterAnimationCompression.Optimal;
            importer.animationRotationError = 0.15f;
            importer.animationPositionError = 0.15f;
            importer.animationScaleError = 0.5f;

            ModelImporterClipAnimation[] clips = importer.defaultClipAnimations;
            if (clips == null || clips.Length == 0)
            {
                clips = importer.clipAnimations;
            }

            if (clips != null && clips.Length > 0)
            {
                for (int i = 0; i < clips.Length; i++)
                {
                    clips[i].loopTime = shouldLoop;
                    clips[i].loopPose = false;
                    clips[i].keepOriginalOrientation = true;
                    clips[i].keepOriginalPositionY = true;
                    clips[i].keepOriginalPositionXZ = true;
                }

                importer.clipAnimations = clips;
            }
        }

        private static bool VerifyClipBindings(string clipId, AnimationClip clip)
        {
            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
            bool hasArmatureWaist = false;
            bool hasRootScale = false;

            for (int i = 0; i < bindings.Length; i++)
            {
                EditorCurveBinding b = bindings[i];
                if (string.IsNullOrEmpty(b.path) && b.propertyName.StartsWith("m_LocalScale", StringComparison.Ordinal))
                {
                    hasRootScale = true;
                }

                if (string.Equals(b.path, "Armature/Root/Skl_Root/Waist", StringComparison.Ordinal))
                {
                    hasArmatureWaist = true;
                }
            }

            if (hasRootScale || !hasArmatureWaist)
            {
                string samplePath = bindings.Length > 0 ? bindings[0].path : "<none>";
                Debug.LogError(
                    $"[WolfAnimationPackImporterTool] Binding mismatch on '{clipId}'! " +
                    $"hasRootScale={hasRootScale}, hasArmatureWaist={hasArmatureWaist}, samplePath='{samplePath}', totalBindings={bindings.Length}.");
                return false;
            }

            return true;
        }

        private static AnimationClip LoadFirstAnimationClip(string fbxAssetPath, string preferredTakeName)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(fbxAssetPath);
            AnimationClip fallback = null;
            for (int i = 0; i < assets.Length; i++)
            {
                if (!(assets[i] is AnimationClip clip) || clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(preferredTakeName)
                    && string.Equals(clip.name, preferredTakeName, StringComparison.OrdinalIgnoreCase))
                {
                    return clip;
                }

                if (fallback == null)
                {
                    fallback = clip;
                }
            }

            return fallback;
        }
    }
}
