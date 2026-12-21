using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using WolfPack.LookDev;
using WolfPack.Units.Vfx;

namespace WolfPack.Editor
{
    public static class WolfLookDevSceneSetupTool
    {
        private const string WolfFbxPath = "Assets/_Project/Models/toon-wolf-animated/source/Wolf.fbx";
        private const string WolfAlbedoTexPath = "Assets/_Project/Models/toon-wolf-animated/textures/Wolf_Alb.0.png";
        private const string WolfEyeTexPath = "Assets/_Project/Models/toon-wolf-animated/textures/Wolf_Eye_Alb.png";
        private const string WolfAnimatorControllerPath = "Assets/_Project/Animations/WolfAnimatorController.controller";
        private const string BakedFurMeshPath = "Assets/_Project/Models/WolfBody_FurData.asset";
        private const string FurStrandTexPath = "Assets/_Project/Materials/Tex_WolfFurStrands.png";
        private const string FurNormalTexPath = "Assets/_Project/Materials/Tex_WolfFurNormal.png";

        private const string StylizedArtMatPath = "Assets/_Project/Materials/Mat_WolfStylizedArt.mat";
        private const string AnisoCoatMatPath = "Assets/_Project/Materials/Mat_WolfAnisoCoat.mat";
        private const string RealisticFurMatPath = "Assets/_Project/Materials/Mat_WolfRealisticFur.mat";
        private const string TexturedFurMatPath = "Assets/_Project/Materials/Mat_WolfTexturedFur.mat";
        private const string ParallaxFurMatPath = "Assets/_Project/Materials/Mat_WolfFur_Parallax.mat";
        private const string ProceduralShellsMatPath = "Assets/_Project/Materials/Mat_WolfFur_High.mat";
        private const string WolfEyeMatPath = "Assets/_Project/Materials/Mat_WolfEye.mat";
        private const string SnowGroundMatPath = "Assets/_Project/Materials/Mat_Ground.mat";

        private const string ChunkBurstPrefabPath = "Assets/_Project/Prefabs/Vfx/ChunkBurstVfx.prefab";
        private const string GroundDecalPrefabPath = "Assets/_Project/Prefabs/Vfx/GroundDecal.prefab";
        private const string LookDevScenePath = "Assets/_Project/Scenes/WolfLookDevScene.unity";

        private const float SideWolfOffsetX = 2.45f;
        private const int FurTextureSize = 512;

        [MenuItem("Tools/Wolf Pack/Setup Wolf Look-Dev Scene")]
        public static void SetupLookDevScene()
        {
            GameObject wolfFbx = LoadRequiredAsset<GameObject>(WolfFbxPath);
            Texture2D bodyTex = LoadRequiredAsset<Texture2D>(WolfAlbedoTexPath);
            Texture2D eyeTex = LoadRequiredAsset<Texture2D>(WolfEyeTexPath);
            AnimatorController wolfController = LoadRequiredAsset<AnimatorController>(WolfAnimatorControllerPath);

            // 1. Bake 3D Rest-Pose UV2/UV3 + anatomical eye-safe fur mask (never modifies Wolf.fbx!)
            Mesh furReadyBodyMesh = BakeOrUpdateWolfFurMesh(wolfFbx);

            // 2. Generate seamless 512x512 hardware-mipmapped Fur Strand & Directional Fur Normal textures
            Texture2D furStrandTex = GenerateOrUpdateFurStrandTexture();
            Texture2D furNormalTex = GenerateOrUpdateFurNormalTexture();

            // 3. Create/update modular shader materials
            Material stylizedArtMat = CreateOrUpdateMaterial(StylizedArtMatPath, "WolfPack/WolfStylizedArt", bodyTex, furStrandTex, null);
            Material anisoCoatMat = CreateOrUpdateMaterial(AnisoCoatMatPath, "WolfPack/WolfAnisoCoat", bodyTex, null, furNormalTex);
            Material realisticFurMat = CreateOrUpdateMaterial(RealisticFurMatPath, "WolfPack/WolfRealisticFur", bodyTex, furStrandTex, null);
            Material texturedFurMat = CreateOrUpdateMaterial(TexturedFurMatPath, "WolfPack/WolfTexturedFur", bodyTex, furStrandTex, null);
            Material parallaxFurMat = CreateOrUpdateMaterial(ParallaxFurMatPath, "WolfPack/WolfFurParallax", bodyTex, null, null);
            Material procShellsMat = CreateOrUpdateMaterial(ProceduralShellsMatPath, "WolfPack/WolfFurShells", bodyTex, null, null);
            Material wolfEyeMat = CreateOrUpdateMaterial(WolfEyeMatPath, "WolfPack/WolfEye", eyeTex, null, null);
            AssetDatabase.SaveAssets();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // 4. Lighting & Camera
            Light dirLight = ConfigureLighting();

            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                GameObject camGo = new GameObject("Main Camera");
                mainCam = camGo.AddComponent<Camera>();
                camGo.tag = "MainCamera";
            }

            mainCam.nearClipPlane = 0.05f;
            mainCam.farClipPlane = 260f;
            mainCam.fieldOfView = 42f;
            mainCam.clearFlags = CameraClearFlags.SolidColor;
            mainCam.backgroundColor = new Color(0.70f, 0.78f, 0.88f, 1f);

            LookDevOrbitCamera orbitCam = mainCam.GetComponent<LookDevOrbitCamera>();
            if (orbitCam == null)
            {
                orbitCam = mainCam.gameObject.AddComponent<LookDevOrbitCamera>();
            }

            mainCam.transform.position = new Vector3(0f, 2.0f, 5.4f);
            mainCam.transform.LookAt(new Vector3(0f, 0.72f, 0f));

            // 5. Winter Snowy Stage + Scenic Pines
            BuildWinterStage();

            // 6. Wolf Showcase Trio on Turntable
            // Camera faces wolves from +Z looking toward -Z -> +X is LEFT on screen, -X is RIGHT on screen!
            GameObject turntable = new GameObject("TurntableRoot");

            WolfInstanceRefs leftWolf = SpawnShowcaseWolf(
                wolfFbx,
                wolfController,
                furReadyBodyMesh,
                turntable.transform,
                "Wolf_Slot1_Left",
                new Vector3(SideWolfOffsetX, 0f, 0f));

            WolfInstanceRefs centerWolf = SpawnShowcaseWolf(
                wolfFbx,
                wolfController,
                furReadyBodyMesh,
                turntable.transform,
                "Wolf_Slot2_Center",
                Vector3.zero);

            WolfInstanceRefs rightWolf = SpawnShowcaseWolf(
                wolfFbx,
                wolfController,
                furReadyBodyMesh,
                turntable.transform,
                "Wolf_Slot3_Right",
                new Vector3(-SideWolfOffsetX, 0f, 0f));

            Material originalBodyMat = FindOriginalBodyMaterial(wolfFbx);
            Material originalEyeMat = FindOriginalEyeMaterial(wolfFbx);

            AssignWolfMaterials(leftWolf, stylizedArtMat, wolfEyeMat);
            AssignWolfMaterials(centerWolf, anisoCoatMat, wolfEyeMat);
            AssignWolfMaterials(rightWolf, realisticFurMat, wolfEyeMat);

            // 7. Wire Modular Look-Dev Controller
            GameObject studioGo = new GameObject("WolfLookDevStudio");
            WolfLookDevController controller = studioGo.AddComponent<WolfLookDevController>();

            ChunkBurstVfxView chunkBurstPrefab = AssetDatabase.LoadAssetAtPath<ChunkBurstVfxView>(ChunkBurstPrefabPath);
            GroundDecalView groundDecalPrefab = AssetDatabase.LoadAssetAtPath<GroundDecalView>(GroundDecalPrefabPath);

            WolfProjectSetupTool.SetSerializedReference(controller, "_orbitCamera", orbitCam);
            WolfProjectSetupTool.SetSerializedReference(controller, "_directionalLight", dirLight);
            WolfProjectSetupTool.SetSerializedReference(controller, "_turntableRoot", turntable.transform);

            WolfProjectSetupTool.SetSerializedReference(controller, "_leftWolfRoot", leftWolf.Root);
            WolfProjectSetupTool.SetSerializedReference(controller, "_centerWolfRoot", centerWolf.Root);
            WolfProjectSetupTool.SetSerializedReference(controller, "_rightWolfRoot", rightWolf.Root);

            WolfProjectSetupTool.SetSerializedReference(controller, "_leftAnimator", leftWolf.Animator);
            WolfProjectSetupTool.SetSerializedReference(controller, "_centerAnimator", centerWolf.Animator);
            WolfProjectSetupTool.SetSerializedReference(controller, "_rightAnimator", rightWolf.Animator);

            WolfProjectSetupTool.SetSerializedReference(controller, "_leftBodyRenderer", leftWolf.BodyRenderer);
            WolfProjectSetupTool.SetSerializedReference(controller, "_leftEyeRenderer", leftWolf.EyeRenderer);
            WolfProjectSetupTool.SetSerializedReference(controller, "_centerBodyRenderer", centerWolf.BodyRenderer);
            WolfProjectSetupTool.SetSerializedReference(controller, "_centerEyeRenderer", centerWolf.EyeRenderer);
            WolfProjectSetupTool.SetSerializedReference(controller, "_rightBodyRenderer", rightWolf.BodyRenderer);
            WolfProjectSetupTool.SetSerializedReference(controller, "_rightEyeRenderer", rightWolf.EyeRenderer);

            WolfProjectSetupTool.SetSerializedReference(controller, "_originalEyeMaterial", originalEyeMat);
            WolfProjectSetupTool.SetSerializedReference(controller, "_wolfEyeMaterialAsset", wolfEyeMat);
            WolfProjectSetupTool.SetSerializedReference(controller, "_chunkBurstPrefab", chunkBurstPrefab);
            WolfProjectSetupTool.SetSerializedReference(controller, "_groundDecalPrefab", groundDecalPrefab);

            // Populate modular shader library array cleanly via SerializedObject
            WolfShaderPresetEntry[] presets =
            {
                new WolfShaderPresetEntry
                {
                    DisplayName = "Оригинал FBX",
                    PassBadge = "Standard",
                    BodyMaterial = originalBodyMat,
                    UseCustomEyeMaterial = false,
                    SupportsDynamicParams = false
                },
                new WolfShaderPresetEntry
                {
                    DisplayName = "Рецепт 1: Матовая стилизация",
                    PassBadge = "1-2 pass",
                    BodyMaterial = stylizedArtMat,
                    UseCustomEyeMaterial = true,
                    SupportsDynamicParams = true
                },
                new WolfShaderPresetEntry
                {
                    DisplayName = "Рецепт 2: Шкура NormalMap+Kajiya",
                    PassBadge = "1 pass",
                    BodyMaterial = anisoCoatMat,
                    UseCustomEyeMaterial = true,
                    SupportsDynamicParams = true
                },
                new WolfShaderPresetEntry
                {
                    DisplayName = "Рецепт 3: Реальный Мех (32p+Fins)",
                    PassBadge = "34 pass",
                    BodyMaterial = realisticFurMat,
                    UseCustomEyeMaterial = true,
                    SupportsDynamicParams = true
                },
                new WolfShaderPresetEntry
                {
                    DisplayName = "Эксперимент: Текстурный (16p)",
                    PassBadge = "17 pass",
                    BodyMaterial = texturedFurMat,
                    UseCustomEyeMaterial = true,
                    SupportsDynamicParams = true
                },
                new WolfShaderPresetEntry
                {
                    DisplayName = "Эксперимент: Parallax-плюш",
                    PassBadge = "4 pass",
                    BodyMaterial = parallaxFurMat,
                    UseCustomEyeMaterial = true,
                    SupportsDynamicParams = true
                },
                new WolfShaderPresetEntry
                {
                    DisplayName = "Эксперимент: Проц. слои",
                    PassBadge = "17 pass",
                    BodyMaterial = procShellsMat,
                    UseCustomEyeMaterial = true,
                    SupportsDynamicParams = true
                }
            };

            SetSerializedPresets(controller, presets, defaultLeft: 1, defaultCenter: 2, defaultRight: 3, autoClose: 3, autoFar: 2);

            EditorSceneManager.SaveScene(scene, LookDevScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[WolfLookDevSceneSetupTool] Generated Tex_WolfFurStrands.png (512x512 mipmapped), modular WolfLookDevScene.unity with Recipe 1 (Stylized Art) & Recipe 2 (Textured Triplanar Fur)! Press Play to compare.");
        }

        private static Texture2D GenerateOrUpdateFurStrandTexture()
        {
            const int size = FurTextureSize;
            float[] hairHeight = new float[size * size];
            float[] hairTone = new float[size * size];
            float[] clumpMap = new float[size * size];

            // Base dense undercoat
            for (int i = 0; i < hairTone.Length; i++)
            {
                hairTone[i] = 0.48f;
            }

            // 1. Seamless macro clump field (smooth periodic waves -> zero seam at 0..512 wrap!)
            const float twoPi = Mathf.PI * 2f;
            for (int y = 0; y < size; y++)
            {
                float ny = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (float)x / size;
                    float c1 = Mathf.Sin(nx * twoPi * 4f + Mathf.Cos(ny * twoPi * 3f) * 1.1f);
                    float c2 = Mathf.Cos(ny * twoPi * 5f - Mathf.Sin(nx * twoPi * 4f) * 0.9f);
                    float c3 = Mathf.Sin((nx * 7f + ny * 3f) * twoPi) * 0.45f;
                    clumpMap[y * size + x] = Mathf.Clamp01(0.50f + 0.22f * c1 + 0.18f * c2 + 0.10f * c3);
                }
            }

            // 2. Scatter 14000 crisp, fine, tapered Acerola-style conical hair shafts seamlessly across 512x512
            System.Random rng = new System.Random(202612);
            const int strandCount = 14000;
            for (int s = 0; s < strandCount; s++)
            {
                float cx = (float)(rng.NextDouble() * size);
                float cy = (float)(rng.NextDouble() * size);
                // Fine sharp hair cones: crisp dark root gaps between strands -> deep volumetric AO!
                float rx = 1.15f + (float)rng.NextDouble() * 1.15f;
                float ry = 2.40f + (float)rng.NextDouble() * 2.60f;
                // Natural coat length distribution: dense shorter undercoat + sparser tall guard hairs
                float lenRand = (float)rng.NextDouble();
                float peakHeight = 0.20f + Mathf.Pow(lenRand, 0.85f) * 0.80f;
                float tone = 0.24f + (float)rng.NextDouble() * 0.76f;

                int minX = Mathf.FloorToInt(cx - rx - 1f);
                int maxX = Mathf.CeilToInt(cx + rx + 1f);
                int minY = Mathf.FloorToInt(cy - ry - 1f);
                int maxY = Mathf.CeilToInt(cy + ry + 1f);

                for (int py = minY; py <= maxY; py++)
                {
                    float dy = (py - cy) / ry;
                    float dySq = dy * dy;
                    if (dySq >= 1f) continue;

                    int wy = ((py % size) + size) % size;
                    int rowOffset = wy * size;

                    for (int px = minX; px <= maxX; px++)
                    {
                        float dx = (px - cx) / rx;
                        float rSq = dx * dx + dySq;
                        if (rSq >= 1f) continue;

                        // Conical sharp hair tip profile (high contrast core -> clean dark gap between hairs!)
                        float profile = 1f - Mathf.Sqrt(rSq);
                        float hVal = peakHeight * Mathf.Pow(profile, 0.78f);

                        int wx = ((px % size) + size) % size;
                        int idx = rowOffset + wx;
                        if (hVal > hairHeight[idx])
                        {
                            hairHeight[idx] = hVal;
                            hairTone[idx] = tone;
                        }
                    }
                }
            }

            Color32[] pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(hairHeight[i] * 255f), 0, 255);
                byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(clumpMap[i] * 255f), 0, 255);
                byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(hairTone[i] * 255f), 0, 255);
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(hairHeight[i] * 1.4f + 0.15f) * 255f), 0, 255);
                pixels[i] = new Color32(r, g, b, a);
            }

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false, linear: true);
            tex.SetPixels32(pixels);
            tex.Apply();

            byte[] pngBytes = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);

            string fullPath = Path.GetFullPath(FurStrandTexPath);
            File.WriteAllBytes(fullPath, pngBytes);
            AssetDatabase.ImportAsset(FurStrandTexPath, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter importer = AssetImporter.GetAtPath(FurStrandTexPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.mipmapEnabled = true;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }

            return LoadRequiredAsset<Texture2D>(FurStrandTexPath);
        }

        private static Texture2D GenerateOrUpdateFurNormalTexture()
        {
            const int size = FurTextureSize;
            float[] height = new float[size * size];

            // Build seamless heightfield of 9500 long, overlapping, combed wolf fur locks (flowing along V/Y)
            System.Random rng = new System.Random(90125);
            const int lockCount = 9500;
            for (int i = 0; i < lockCount; i++)
            {
                float cx = (float)(rng.NextDouble() * size);
                float cy = (float)(rng.NextDouble() * size);
                float rx = 1.5f + (float)rng.NextDouble() * 1.7f;
                float ry = 14.0f + (float)rng.NextDouble() * 20.0f;
                float peak = 0.25f + (float)rng.NextDouble() * 0.75f;
                // Gentle natural wave tilt along each lock
                float leanX = ((float)rng.NextDouble() - 0.5f) * 3.5f;

                int minY = Mathf.FloorToInt(cy - ry - 1f);
                int maxY = Mathf.CeilToInt(cy + ry + 1f);

                for (int py = minY; py <= maxY; py++)
                {
                    float dy = (py - cy) / ry;
                    float dySq = dy * dy;
                    if (dySq >= 1f) continue;

                    // Taper width slightly toward tip (+dy) for natural pointed fur lock silhouette
                    float taper = Mathf.Lerp(1.10f, 0.35f, dy * 0.5f + 0.5f);
                    float localCx = cx + dy * leanX;
                    float localRx = Mathf.Max(0.8f, rx * taper);

                    int minX = Mathf.FloorToInt(localCx - localRx - 1f);
                    int maxX = Mathf.CeilToInt(localCx + localRx + 1f);
                    int wy = ((py % size) + size) % size;
                    int rowOff = wy * size;

                    float alongProfile = Mathf.Sqrt(1f - dySq);
                    for (int px = minX; px <= maxX; px++)
                    {
                        float dx = (px - localCx) / localRx;
                        float dxSq = dx * dx;
                        if (dxSq >= 1f) continue;

                        float acrossProfile = 1f - dxSq;
                        float hVal = peak * acrossProfile * alongProfile;

                        int wx = ((px % size) + size) % size;
                        int idx = rowOff + wx;
                        if (hVal > height[idx])
                        {
                            height[idx] = hVal;
                        }
                    }
                }
            }

            // Convert seamless heightfield into crisp packed tangent-space normal map (RGB) + lock AO/height (A)
            Color32[] pixels = new Color32[size * size];
            const float slopeScale = 3.2f;
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size;
                int yp = (y + 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size;
                    int xp = (x + 1) % size;

                    float hL = height[y * size + xm];
                    float hR = height[y * size + xp];
                    float hD = height[ym * size + x];
                    float hU = height[yp * size + x];
                    float hC = height[y * size + x];

                    float dX = (hR - hL) * slopeScale;
                    float dY = (hU - hD) * slopeScale;
                    Vector3 n = new Vector3(-dX, -dY, 1f).normalized;

                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(hC * 1.15f) * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(r, g, b, a);
                }
            }

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false, linear: true);
            tex.SetPixels32(pixels);
            tex.Apply();

            byte[] pngBytes = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);

            string fullPath = Path.GetFullPath(FurNormalTexPath);
            File.WriteAllBytes(fullPath, pngBytes);
            AssetDatabase.ImportAsset(FurNormalTexPath, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter importer = AssetImporter.GetAtPath(FurNormalTexPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.mipmapEnabled = true;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }

            return LoadRequiredAsset<Texture2D>(FurNormalTexPath);
        }

        private static void SetSerializedPresets(
            WolfLookDevController controller,
            WolfShaderPresetEntry[] presets,
            int defaultLeft,
            int defaultCenter,
            int defaultRight,
            int autoClose,
            int autoFar)
        {
            SerializedObject so = new SerializedObject(controller);
            SerializedProperty arrProp = so.FindProperty("_shaderPresets");
            arrProp.arraySize = presets.Length;

            for (int i = 0; i < presets.Length; i++)
            {
                SerializedProperty elem = arrProp.GetArrayElementAtIndex(i);
                elem.FindPropertyRelative("DisplayName").stringValue = presets[i].DisplayName;
                elem.FindPropertyRelative("PassBadge").stringValue = presets[i].PassBadge;
                elem.FindPropertyRelative("BodyMaterial").objectReferenceValue = presets[i].BodyMaterial;
                elem.FindPropertyRelative("UseCustomEyeMaterial").boolValue = presets[i].UseCustomEyeMaterial;
                elem.FindPropertyRelative("SupportsDynamicParams").boolValue = presets[i].SupportsDynamicParams;
            }

            so.FindProperty("_defaultLeftPresetIndex").intValue = defaultLeft;
            so.FindProperty("_defaultCenterPresetIndex").intValue = defaultCenter;
            so.FindProperty("_defaultRightPresetIndex").intValue = defaultRight;
            so.FindProperty("_autoLodClosePresetIndex").intValue = autoClose;
            so.FindProperty("_autoLodFarPresetIndex").intValue = autoFar;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Mesh BakeOrUpdateWolfFurMesh(GameObject wolfFbx)
        {
            GameObject tempInstance = (GameObject)PrefabUtility.InstantiatePrefab(wolfFbx);
            tempInstance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            tempInstance.transform.localScale = Vector3.one;

            try
            {
                SkinnedMeshRenderer bodySmr;
                SkinnedMeshRenderer eyeSmr;
                LocateWolfRenderers(tempInstance, out bodySmr, out eyeSmr);

                Mesh sourceMesh = bodySmr.sharedMesh;
                if (sourceMesh == null)
                {
                    throw new InvalidOperationException("Body SkinnedMeshRenderer has null sharedMesh.");
                }

                Mesh tempBaked = new Mesh();
                // BakeMesh(false) outputs vertices in bodySmr local space -> TransformPoint applies the exact FBX lossyScale (e.g. 100x) once!
                bodySmr.BakeMesh(tempBaked, useScale: false);
                Vector3[] bakedVerts = tempBaked.vertices;
                Vector3[] bakedNormals = tempBaked.normals;
                Transform smrTr = bodySmr.transform;

                Vector3? eyeL = FindBonePosition(tempInstance.transform, "Eyelid_L");
                Vector3? eyeR = FindBonePosition(tempInstance.transform, "Eyelid_R");
                Vector3? nosePos = FindBonePosition(tempInstance.transform, "Nose");
                Vector3? noseEndPos = FindBonePosition(tempInstance.transform, "Nose_end");
                Vector3? chinPos = FindBonePosition(tempInstance.transform, "Chin");
                Vector3? headPos = FindBonePosition(tempInstance.transform, "Head");
                Vector3? neckPos = FindBonePosition(tempInstance.transform, "Neck_1");
                Vector3? spine1Pos = FindBonePosition(tempInstance.transform, "Spine_1");
                Vector3? tail1Pos = FindBonePosition(tempInstance.transform, "Tail_1");
                Vector3? tail2Pos = FindBonePosition(tempInstance.transform, "Tail_2");
                Vector3? tailEndPos = FindBonePosition(tempInstance.transform, "Tail_2_end");

                Vector3? eyeBoundsCenter = null;
                if (eyeSmr != null)
                {
                    Mesh eyeBaked = new Mesh();
                    eyeSmr.BakeMesh(eyeBaked, useScale: false);
                    if (eyeBaked.vertexCount > 0)
                    {
                        eyeBoundsCenter = eyeSmr.transform.TransformPoint(eyeBaked.bounds.center);
                    }
                    UnityEngine.Object.DestroyImmediate(eyeBaked);
                }

                // Compute raw transformed positions first and verify metric scale against actual skeleton height
                int vertCount = sourceMesh.vertexCount;
                Vector3[] worldRestPositions = new Vector3[vertCount];
                Vector3[] worldRestNormals = new Vector3[vertCount];
                Bounds rawBounds = new Bounds(Vector3.zero, Vector3.zero);
                bool hasBounds = false;

                for (int i = 0; i < vertCount; i++)
                {
                    Vector3 rp = i < bakedVerts.Length ? smrTr.TransformPoint(bakedVerts[i]) : Vector3.zero;
                    Vector3 rn = i < bakedNormals.Length ? smrTr.TransformDirection(bakedNormals[i]).normalized : Vector3.up;
                    worldRestPositions[i] = rp;
                    worldRestNormals[i] = rn;

                    if (!hasBounds)
                    {
                        rawBounds = new Bounds(rp, Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        rawBounds.Encapsulate(rp);
                    }
                }

                // Normalize ALWAYS against true skeleton height (fixes BOTH 0.01x and 100x FBX scale bugs!)
                float expectedHeight = headPos.HasValue ? Mathf.Clamp(headPos.Value.y * 1.20f, 0.90f, 1.50f) : 1.25f;
                float scaleFix = 1f;
                if (rawBounds.size.y > 0.0001f && (rawBounds.size.y < 0.55f || rawBounds.size.y > 2.20f))
                {
                    scaleFix = expectedHeight / rawBounds.size.y;
                }
                if (eyeBoundsCenter.HasValue && (eyeBoundsCenter.Value.y < 0.25f || eyeBoundsCenter.Value.y > 2.20f))
                {
                    eyeBoundsCenter = eyeBoundsCenter.Value * scaleFix;
                }

                List<Vector4> uv2RestPosAndWeight = new List<Vector4>(vertCount);
                List<Vector4> uv3RestNormal = new List<Vector4>(vertCount);
                Bounds verifyBounds = new Bounds(Vector3.zero, Vector3.zero);
                float minWeight = float.MaxValue;
                float maxWeight = float.MinValue;

                for (int i = 0; i < vertCount; i++)
                {
                    Vector3 restPos = worldRestPositions[i] * scaleFix;
                    Vector3 restNorm = worldRestNormals[i];

                    if (i == 0) verifyBounds = new Bounds(restPos, Vector3.zero);
                    else verifyBounds.Encapsulate(restPos);

                    float weight = ComputeAnatomicalFurWeight(
                        restPos,
                        eyeL,
                        eyeR,
                        eyeBoundsCenter,
                        nosePos,
                        noseEndPos,
                        chinPos,
                        headPos,
                        neckPos,
                        spine1Pos,
                        tail1Pos,
                        tail2Pos,
                        tailEndPos);

                    if (weight < minWeight) minWeight = weight;
                    if (weight > maxWeight) maxWeight = weight;

                    uv2RestPosAndWeight.Add(new Vector4(restPos.x, restPos.y, restPos.z, weight));
                    uv3RestNormal.Add(new Vector4(restNorm.x, restNorm.y, restNorm.z, 0f));
                }

                Debug.Log($"[WolfLookDevSceneSetupTool] Baked WolfBody_FurData ({vertCount} verts, scaleFix={scaleFix:0.0000}): bounds min={verifyBounds.min:F2}, max={verifyBounds.max:F2}, size={verifyBounds.size:F2}, furWeight=[{minWeight:0.00}..{maxWeight:0.00}]");
                if (verifyBounds.size.y < 0.55f || verifyBounds.size.y > 2.40f || maxWeight < 0.85f)
                {
                    throw new InvalidOperationException(
                        $"WolfBody_FurData bake validation failed: boundsSize={verifyBounds.size}, furWeight=[{minWeight:0.00}..{maxWeight:0.00}].");
                }

                UnityEngine.Object.DestroyImmediate(tempBaked);

                Mesh existingAsset = AssetDatabase.LoadAssetAtPath<Mesh>(BakedFurMeshPath);
                if (existingAsset != null)
                {
                    Mesh freshClone = UnityEngine.Object.Instantiate(sourceMesh);
                    EditorUtility.CopySerialized(freshClone, existingAsset);
                    UnityEngine.Object.DestroyImmediate(freshClone);
                    existingAsset.name = "WolfBody_FurData";
                    existingAsset.SetUVs(1, uv2RestPosAndWeight);
                    existingAsset.SetUVs(2, uv3RestNormal);
                    EditorUtility.SetDirty(existingAsset);
                    return existingAsset;
                }

                Mesh newAsset = UnityEngine.Object.Instantiate(sourceMesh);
                newAsset.name = "WolfBody_FurData";
                newAsset.SetUVs(1, uv2RestPosAndWeight);
                newAsset.SetUVs(2, uv3RestNormal);
                AssetDatabase.CreateAsset(newAsset, BakedFurMeshPath);
                EditorUtility.SetDirty(newAsset);
                return newAsset;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempInstance);
            }
        }

        private static float ComputeAnatomicalFurWeight(
            Vector3 p,
            Vector3? eyeL,
            Vector3? eyeR,
            Vector3? eyeBoundsCenter,
            Vector3? nosePos,
            Vector3? noseEndPos,
            Vector3? chinPos,
            Vector3? headPos,
            Vector3? neckPos,
            Vector3? spine1Pos,
            Vector3? tail1Pos,
            Vector3? tail2Pos,
            Vector3? tailEndPos)
        {
            float w = 0.88f;

            if (neckPos.HasValue)
            {
                float dNeck = Vector3.Distance(p, neckPos.Value);
                w = Mathf.Max(w, Mathf.Lerp(1.26f, w, SmoothStep01(0.14f, 0.48f, dNeck)));
            }
            if (spine1Pos.HasValue)
            {
                float dSpine = Vector3.Distance(p, spine1Pos.Value);
                w = Mathf.Max(w, Mathf.Lerp(1.16f, w, SmoothStep01(0.16f, 0.50f, dSpine)));
            }

            float tailDist = 99f;
            if (tail1Pos.HasValue) tailDist = Mathf.Min(tailDist, Vector3.Distance(p, tail1Pos.Value));
            if (tail2Pos.HasValue) tailDist = Mathf.Min(tailDist, Vector3.Distance(p, tail2Pos.Value));
            if (tailEndPos.HasValue) tailDist = Mathf.Min(tailDist, Vector3.Distance(p, tailEndPos.Value));
            if (tailDist < 0.45f)
            {
                w = Mathf.Max(w, Mathf.Lerp(1.30f, w, SmoothStep01(0.12f, 0.44f, tailDist)));
            }

            float pawFactor = Mathf.Lerp(0.24f, 1.0f, SmoothStep01(0.08f, 0.30f, p.y));
            w *= pawFactor;

            if (headPos.HasValue)
            {
                float dHead = Vector3.Distance(p, headPos.Value);
                float headCap = Mathf.Lerp(0.46f, 1.0f, SmoothStep01(0.12f, 0.34f, dHead));
                w *= headCap;
            }

            float snoutDist = 99f;
            if (nosePos.HasValue) snoutDist = Mathf.Min(snoutDist, Vector3.Distance(p, nosePos.Value));
            if (noseEndPos.HasValue) snoutDist = Mathf.Min(snoutDist, Vector3.Distance(p, noseEndPos.Value));
            if (chinPos.HasValue) snoutDist = Mathf.Min(snoutDist, Vector3.Distance(p, chinPos.Value));
            if (snoutDist < 0.30f)
            {
                w *= Mathf.Lerp(0.06f, 1.0f, SmoothStep01(0.09f, 0.27f, snoutDist));
            }

            float eyeDist = 99f;
            if (eyeL.HasValue) eyeDist = Mathf.Min(eyeDist, Vector3.Distance(p, eyeL.Value));
            if (eyeR.HasValue) eyeDist = Mathf.Min(eyeDist, Vector3.Distance(p, eyeR.Value));
            if (eyeBoundsCenter.HasValue)
            {
                Vector3 ec = eyeBoundsCenter.Value;
                float dEyeSym = Vector3.Distance(new Vector3(Mathf.Abs(p.x), p.y, p.z), new Vector3(Mathf.Abs(ec.x) + 0.08f, ec.y, ec.z));
                eyeDist = Mathf.Min(eyeDist, dEyeSym);
            }

            if (eyeDist < 0.24f)
            {
                w *= SmoothStep01(0.095f, 0.22f, eyeDist);
            }

            return Mathf.Clamp(w, 0f, 1.35f);
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static Vector3? FindBonePosition(Transform root, string boneName)
        {
            Transform found = FindChildRecursive(root, boneName);
            return found != null ? found.position : (Vector3?)null;
        }

        private static Transform FindChildRecursive(Transform parent, string targetName)
        {
            if (parent.name == targetName) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform res = FindChildRecursive(parent.GetChild(i), targetName);
                if (res != null) return res;
            }
            return null;
        }

        private static void AssignWolfMaterials(WolfInstanceRefs wolf, Material bodyMat, Material eyeMat)
        {
            wolf.BodyRenderer.sharedMaterial = bodyMat;
            if (wolf.EyeRenderer != null)
            {
                wolf.EyeRenderer.sharedMaterial = eyeMat;
                wolf.EyeRenderer.shadowCastingMode = ShadowCastingMode.Off;
                wolf.EyeRenderer.receiveShadows = false;
            }
        }

        private static Material FindOriginalBodyMaterial(GameObject wolfFbx)
        {
            SkinnedMeshRenderer[] renderers = wolfFbx.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i].name.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return renderers[i].sharedMaterial;
                }
            }
            return null;
        }

        private static Material FindOriginalEyeMaterial(GameObject wolfFbx)
        {
            SkinnedMeshRenderer[] renderers = wolfFbx.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i].name.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return renderers[i].sharedMaterial;
                }
            }
            return null;
        }

        private static Material CreateOrUpdateMaterial(
            string path,
            string shaderName,
            Texture2D mainTex,
            Texture2D furPatternTex,
            Texture2D furNormalTex)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                throw new InvalidOperationException($"Shader '{shaderName}' not found. Check shader compilation errors in Console.");
            }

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

            if (mainTex != null && mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", mainTex);
            }
            if (furPatternTex != null && mat.HasProperty("_FurPatternTex"))
            {
                mat.SetTexture("_FurPatternTex", furPatternTex);
            }
            if (furNormalTex != null && mat.HasProperty("_FurNormalTex"))
            {
                mat.SetTexture("_FurNormalTex", furNormalTex);
            }
            mat.enableInstancing = true;

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, path);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Light ConfigureLighting()
        {
            Light dirLight = null;
            Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional)
                {
                    dirLight = lights[i];
                    break;
                }
            }

            if (dirLight == null)
            {
                GameObject lightGo = new GameObject("Directional Light");
                dirLight = lightGo.AddComponent<Light>();
                dirLight.type = LightType.Directional;
            }

            dirLight.transform.rotation = Quaternion.Euler(42f, -35f, 0f);
            dirLight.color = new Color(1.0f, 0.96f, 0.91f, 1f);
            dirLight.intensity = 1.02f;
            dirLight.shadows = LightShadows.Soft;
            dirLight.shadowStrength = 0.62f;
            dirLight.shadowBias = 0.02f;
            dirLight.shadowNormalBias = 0.25f;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.70f, 0.88f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.70f, 0.78f, 0.86f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.38f, 0.46f, 0.58f, 1f);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.74f, 0.82f, 0.91f, 1f);
            RenderSettings.fogStartDistance = 40f;
            RenderSettings.fogEndDistance = 120f;

            return dirLight;
        }

        private static void BuildWinterStage()
        {
            GameObject stageRoot = new GameObject("WinterLookDevStage");

            Material snowMat = AssetDatabase.LoadAssetAtPath<Material>(SnowGroundMatPath);
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "SnowGround";
            ground.transform.SetParent(stageRoot.transform, false);
            ground.transform.localScale = new Vector3(10f, 1f, 10f);
            if (snowMat != null)
            {
                ground.GetComponent<Renderer>().sharedMaterial = snowMat;
            }

            Material trunkMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_WinterTrunk.mat", new Color(0.34f, 0.25f, 0.19f, 1f), 0.12f);
            Material foliageMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_WinterPine.mat", new Color(0.16f, 0.34f, 0.28f, 1f), 0.15f);
            Material snowCapMat = WolfProjectSetupTool.CreateOrLoadColorMaterial("Assets/_Project/Materials/Mat_WinterSnowCap.mat", new Color(0.92f, 0.96f, 0.99f, 1f), 0.14f);

            GameObject pinesRoot = new GameObject("BackdropPines");
            pinesRoot.transform.SetParent(stageRoot.transform, false);

            Vector3[] treeSpecs =
            {
                new Vector3(-11f, 1.35f, -13f),
                new Vector3(-6.5f, 1.15f, -15.5f),
                new Vector3(0.5f, 1.45f, -16f),
                new Vector3(7.5f, 1.25f, -14.5f),
                new Vector3(13f, 1.40f, -10.5f),
                new Vector3(-14.5f, 1.20f, -6f),
                new Vector3(15f, 1.10f, -3.5f),
                new Vector3(-12f, 1.30f, 12f),
                new Vector3(11f, 1.25f, 13.5f)
            };

            for (int i = 0; i < treeSpecs.Length; i++)
            {
                CreateStylizedPine(pinesRoot.transform, $"Pine_{i + 1}", new Vector3(treeSpecs[i].x, 0f, treeSpecs[i].z), treeSpecs[i].y, trunkMat, foliageMat, snowCapMat);
            }
        }

        private static void CreateStylizedPine(
            Transform parent,
            string treeName,
            Vector3 position,
            float scale,
            Material trunkMat,
            Material foliageMat,
            Material snowCapMat)
        {
            GameObject tree = new GameObject(treeName);
            tree.transform.SetParent(parent, false);
            tree.transform.position = position;
            tree.transform.localScale = Vector3.one * scale;

            CreateStagePrimitive(tree.transform, "Trunk", PrimitiveType.Cylinder, new Vector3(0f, 0.9f, 0f), new Vector3(0.36f, 0.9f, 0.36f), trunkMat);
            CreateStagePrimitive(tree.transform, "CrownBottom", PrimitiveType.Cube, new Vector3(0f, 2.2f, 0f), new Vector3(2.2f, 1.2f, 2.2f), foliageMat, 20f);
            CreateStagePrimitive(tree.transform, "CrownMid", PrimitiveType.Cube, new Vector3(0f, 3.3f, 0f), new Vector3(1.65f, 1.1f, 1.65f), foliageMat, 45f);
            CreateStagePrimitive(tree.transform, "CrownTop", PrimitiveType.Cube, new Vector3(0f, 4.3f, 0f), new Vector3(1.05f, 0.95f, 1.05f), foliageMat, 12f);
            CreateStagePrimitive(tree.transform, "SnowCap", PrimitiveType.Cube, new Vector3(0f, 4.85f, 0f), new Vector3(0.82f, 0.28f, 0.82f), snowCapMat, 12f);
        }

        private static void CreateStagePrimitive(
            Transform parent,
            string partName,
            PrimitiveType primitive,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            float yawDeg = 0f)
        {
            GameObject go = GameObject.CreatePrimitive(primitive);
            go.name = partName;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            go.transform.localScale = localScale;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            if (mat != null)
            {
                go.GetComponent<Renderer>().sharedMaterial = mat;
            }
        }

        private static WolfInstanceRefs SpawnShowcaseWolf(
            GameObject wolfFbx,
            AnimatorController controller,
            Mesh furReadyBodyMesh,
            Transform parent,
            string name,
            Vector3 localPos)
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(wolfFbx);
            instance.name = name;
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = localPos;
            instance.transform.localRotation = Quaternion.identity;

            Animator animator = instance.GetComponent<Animator>();
            if (animator == null)
            {
                animator = instance.AddComponent<Animator>();
            }

            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            SkinnedMeshRenderer bodyRenderer;
            SkinnedMeshRenderer eyeRenderer;
            LocateWolfRenderers(instance, out bodyRenderer, out eyeRenderer);
            bodyRenderer.sharedMesh = furReadyBodyMesh;

            return new WolfInstanceRefs(instance, animator, bodyRenderer, eyeRenderer);
        }

        private static void LocateWolfRenderers(
            GameObject wolfRoot,
            out SkinnedMeshRenderer bodyRenderer,
            out SkinnedMeshRenderer eyeRenderer)
        {
            SkinnedMeshRenderer[] renderers = wolfRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            bodyRenderer = null;
            eyeRenderer = null;

            for (int i = 0; i < renderers.Length; i++)
            {
                SkinnedMeshRenderer smr = renderers[i];
                string rName = smr.name;
                string mName = smr.sharedMesh != null ? smr.sharedMesh.name : string.Empty;
                if (rName.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0
                    || mName.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    eyeRenderer = smr;
                }
                else if (bodyRenderer == null)
                {
                    bodyRenderer = smr;
                }
            }

            if (bodyRenderer == null)
            {
                throw new InvalidOperationException($"Could not locate Body SkinnedMeshRenderer inside '{WolfFbxPath}'.");
            }
        }

        private static T LoadRequiredAsset<T>(string path) where T : UnityEngine.Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                throw new InvalidOperationException($"Required asset not found at '{path}'.");
            }

            return asset;
        }

        private readonly struct WolfInstanceRefs
        {
            public readonly GameObject Root;
            public readonly Animator Animator;
            public readonly SkinnedMeshRenderer BodyRenderer;
            public readonly SkinnedMeshRenderer EyeRenderer;

            public WolfInstanceRefs(
                GameObject root,
                Animator animator,
                SkinnedMeshRenderer bodyRenderer,
                SkinnedMeshRenderer eyeRenderer)
            {
                Root = root;
                Animator = animator;
                BodyRenderer = bodyRenderer;
                EyeRenderer = eyeRenderer;
            }
        }
    }
}
