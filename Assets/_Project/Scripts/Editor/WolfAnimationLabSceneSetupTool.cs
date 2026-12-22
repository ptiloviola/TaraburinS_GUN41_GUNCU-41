using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using WolfPack.Units;

namespace WolfPack.Editor
{
    /// <summary>
    /// Creates an isolated clean studio scene (WolfAnimationLabScene.unity) for close-up inspection
    /// of procedural Head/Neck Look-At, Body Pitch/Bank Lean, and all WolfPack_Animations_v1+ clips.
    /// Does not modify WolfPackEcsScene or WolfPackTestScene.
    /// </summary>
    public static class WolfAnimationLabSceneSetupTool
    {
        private const string LabScenePath = "Assets/_Project/Scenes/WolfAnimationLabScene.unity";
        private const string WolfEcsPrefabPath = "Assets/_Project/Prefabs/Units/WolfUnitEcs.prefab";
        private const string WhiteSheepPrefabPath = "Assets/_Project/Prefabs/WorldTargets/WhiteSheepEcs.prefab";
        private const string WolfSettingsPath = "Assets/_Project/Settings/Units/WolfUnitSettings.asset";
        private const string LabMaterialsDir = "Assets/_Project/Materials/AnimLab";

        [MenuItem("Tools/Wolf Pack/Setup Animation Lab Scene")]
        public static void SetupAnimationLabScene()
        {
            GameObject wolfPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WolfEcsPrefabPath);
            if (wolfPrefab == null)
            {
                Debug.LogError($"[WolfAnimationLab] Could not find '{WolfEcsPrefabPath}'. Run 'Setup ECS Wolf Prefab & Scene' first.");
                return;
            }

            WolfUnitConfig wolfConfig = AssetDatabase.LoadAssetAtPath<WolfUnitConfig>(WolfSettingsPath);
            GameObject sheepPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WhiteSheepPrefabPath);

            EnsureDirectory(LabMaterialsDir);
            Material floorMat = GetOrCreateSimpleMaterial($"{LabMaterialsDir}/Mat_LabFloor.mat", new Color(0.84f, 0.89f, 0.94f, 1f), 0.15f);
            Material ringMat = GetOrCreateSimpleMaterial($"{LabMaterialsDir}/Mat_LabRing.mat", new Color(0.55f, 0.68f, 0.80f, 1f), 0.1f);
            Material targetMat = GetOrCreateSimpleMaterial($"{LabMaterialsDir}/Mat_LabTargetSphere.mat", new Color(1.0f, 0.28f, 0.22f, 1f), 0.45f);
            Material blockMat = GetOrCreateSimpleMaterial($"{LabMaterialsDir}/Mat_LabMovingBlock.mat", new Color(0.86f, 0.36f, 0.14f, 1f), 0.25f);
            Material rayMat = GetOrCreateUnlitMaterial($"{LabMaterialsDir}/Mat_LabLookRay.mat", new Color(1.0f, 0.92f, 0.15f, 1f));
            AssetDatabase.SaveAssets();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Soft studio sky & lighting
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.78f, 0.86f, 0.96f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.68f, 0.72f, 0.78f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.45f, 0.48f, 0.54f, 1f);

            GameObject sunGo = new GameObject("StudioSunLight");
            Light sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.97f, 0.92f, 1f);
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;
            sunGo.transform.rotation = Quaternion.Euler(46f, -38f, 0f);

            // Studio floor + orientation markers
            GameObject studioRoot = new GameObject("StudioEnvironment");
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "StudioFloor";
            floor.transform.SetParent(studioRoot.transform, false);
            floor.transform.position = Vector3.zero;
            floor.transform.localScale = new Vector3(3.0f, 1f, 3.0f);
            floor.GetComponent<MeshRenderer>().sharedMaterial = floorMat;

            CreateFloorGuideStrip(studioRoot.transform, "ForwardAxis_+Z", new Vector3(0f, 0.005f, 2.2f), new Vector3(0.08f, 0.005f, 4.4f), ringMat);
            CreateFloorGuideStrip(studioRoot.transform, "SideAxis_X", new Vector3(0f, 0.005f, 0f), new Vector3(6.0f, 0.005f, 0.06f), ringMat);

            // Hero Wolf (exact WolfUnitEcs prefab)
            GameObject wolfInstance = (GameObject)PrefabUtility.InstantiatePrefab(wolfPrefab);
            wolfInstance.name = "HeroWolf_Lab";
            wolfInstance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            WolfAnimatorView animatorView = wolfInstance.GetComponentInChildren<WolfAnimatorView>(true);

            // Look-At Target Sphere
            GameObject sphereGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphereGo.name = "LookAtTargetSphere";
            sphereGo.transform.position = new Vector3(1.5f, 0.85f, 2.2f);
            sphereGo.transform.localScale = Vector3.one * 0.28f;
            Object.DestroyImmediate(sphereGo.GetComponent<Collider>());
            MeshRenderer sphereRenderer = sphereGo.GetComponent<MeshRenderer>();
            sphereRenderer.sharedMaterial = targetMat;
            sphereRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Optional Moving Block stimulus
            GameObject blockGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            blockGo.name = "TestMovingBlock";
            blockGo.transform.position = new Vector3(2.6f, 0.75f, 0f);
            blockGo.transform.localScale = new Vector3(1.4f, 1.5f, 2.6f);
            Object.DestroyImmediate(blockGo.GetComponent<Collider>());
            blockGo.GetComponent<MeshRenderer>().sharedMaterial = blockMat;
            blockGo.SetActive(false);

            // Optional Test Sheep stimulus
            GameObject sheepGo;
            if (sheepPrefab != null)
            {
                sheepGo = (GameObject)PrefabUtility.InstantiatePrefab(sheepPrefab);
                sheepGo.name = "TestSheep_Lab";
            }
            else
            {
                sheepGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                sheepGo.name = "TestSheep_Lab";
                Object.DestroyImmediate(sheepGo.GetComponent<Collider>());
            }
            sheepGo.transform.SetPositionAndRotation(new Vector3(-1.8f, 0f, 2.8f), Quaternion.Euler(0f, 140f, 0f));
            sheepGo.SetActive(false);

            // Look-At Debug Ray
            GameObject rayGo = new GameObject("LookAtDebugRay");
            LineRenderer lookRay = rayGo.AddComponent<LineRenderer>();
            lookRay.useWorldSpace = true;
            lookRay.positionCount = 2;
            lookRay.startWidth = 0.03f;
            lookRay.endWidth = 0.015f;
            lookRay.sharedMaterial = rayMat;
            lookRay.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lookRay.receiveShadows = false;

            // Main Orbit Camera
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.76f, 0.84f, 0.93f, 1f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 120f;
            cam.fieldOfView = 42f;
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(-2.0f, 1.75f, 3.2f);
            camGo.transform.LookAt(new Vector3(0f, 0.72f, 0.2f));

            // Lab Controller
            GameObject labRoot = new GameObject("WolfAnimationLabController");
            WolfAnimationLabController controller = labRoot.AddComponent<WolfAnimationLabController>();
            SerializedObject so = new SerializedObject(controller);
            so.FindProperty("_animatorView").objectReferenceValue = animatorView;
            so.FindProperty("_wolfConfig").objectReferenceValue = wolfConfig;
            so.FindProperty("_orbitCamera").objectReferenceValue = cam;
            so.FindProperty("_targetSphere").objectReferenceValue = sphereGo.transform;
            so.FindProperty("_movingBlock").objectReferenceValue = blockGo.transform;
            so.FindProperty("_testSheep").objectReferenceValue = sheepGo.transform;
            so.FindProperty("_lookRayLine").objectReferenceValue = lookRay;
            so.ApplyModifiedPropertiesWithoutUndo();

            EnsureDirectory(Path.GetDirectoryName(LabScenePath));
            EditorSceneManager.SaveScene(scene, LabScenePath);
            AssetDatabase.Refresh();

            Debug.Log($"[WolfAnimationLab] Clean studio scene ready at '{LabScenePath}'. Press Play to test procedural Neck_1 + Head Look-At, Pitch Lean, and all clips!");
        }

        private static void CreateFloorGuideStrip(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static Material GetOrCreateSimpleMaterial(string assetPath, Color color, float smoothness)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat != null) return mat;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            mat = new Material(shader);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            AssetDatabase.CreateAsset(mat, assetPath);
            return mat;
        }

        private static Material GetOrCreateUnlitMaterial(string assetPath, Color color)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat != null) return mat;

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
            mat = new Material(shader);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            AssetDatabase.CreateAsset(mat, assetPath);
            return mat;
        }

        private static void EnsureDirectory(string path)
        {
            if (!string.IsNullOrEmpty(path) && !Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }
        }
    }
}
