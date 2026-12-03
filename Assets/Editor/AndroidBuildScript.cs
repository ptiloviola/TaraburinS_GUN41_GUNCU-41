using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

public static class AndroidBuildScript
{
    private const string PackageId = "com.taraburin_s.prototype";
    private const string AppVersion = "0.1.6";
    private const string KeystoreFile = "homework.keystore";
    private const string KeyAlias = "homework";
    private const string KeyPass = "123456";
    private const string OutputApkPath = "Builds/taraburin_s_gun41.apk";
    private const string IconAssetPath = "Assets/Icons/app_icon.png";

    [MenuItem("Build/Build Android APK (Homework)")]
    public static void BuildAndroidApk()
    {
        try
        {
            ConfigurePlayerSettings();

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                Debug.Log("[AndroidBuildScript] Switching active build target to Android...");
                if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
                {
                    throw new Exception("Failed to switch active build target to Android.");
                }
            }

            EditorUserBuildSettings.buildAppBundle = false;

            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .ToArray();

            if (scenes.Length == 0)
            {
                throw new Exception("No enabled scenes found in EditorBuildSettings.");
            }

            string outputDir = Path.GetDirectoryName(OutputApkPath);
            if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }

            var buildOptions = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = OutputApkPath,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };

            Debug.Log($"[AndroidBuildScript] Starting build: {OutputApkPath} | Package: {PackageId} | Version: {AppVersion}");
            BuildReport report = BuildPipeline.BuildPlayer(buildOptions);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[AndroidBuildScript] Build SUCCEEDED: {OutputApkPath} ({summary.totalSize} bytes)");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(0);
                }
            }
            else
            {
                throw new Exception($"Build failed with result: {summary.result}, errors: {summary.totalErrors}");
            }
        }
        catch (Exception ex)
        {
            Debug.LogError($"[AndroidBuildScript] {ex}");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(1);
            }
        }
    }

    private static void ConfigurePlayerSettings()
    {
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, PackageId);
        PlayerSettings.bundleVersion = AppVersion;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;

        // LDPlayer / emulators frequently crash on Vulkan; force OpenGLES3
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });

        // Support both ARMv7 and ARM64 via IL2CPP
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64;

        PlayerSettings.Android.useCustomKeystore = true;
        PlayerSettings.Android.keystoreName = KeystoreFile;
        PlayerSettings.Android.keystorePass = KeyPass;
        PlayerSettings.Android.keyaliasName = KeyAlias;
        PlayerSettings.Android.keyaliasPass = KeyPass;

        AssetDatabase.Refresh();
        var iconTex = AssetDatabase.LoadAssetAtPath<Texture2D>(IconAssetPath);
        if (iconTex != null)
        {
            int[] sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Android, IconKind.Application);
            Texture2D[] icons = Enumerable.Repeat(iconTex, sizes.Length).ToArray();
            PlayerSettings.SetIcons(NamedBuildTarget.Android, icons, IconKind.Application);
            Debug.Log($"[AndroidBuildScript] Assigned app icon ({sizes.Length} slots) from {IconAssetPath}");
        }
        else
        {
            Debug.LogWarning($"[AndroidBuildScript] Icon not found at {IconAssetPath}");
        }

        AssetDatabase.SaveAssets();
    }
}
