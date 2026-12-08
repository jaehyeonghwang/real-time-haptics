using System.Linq;
using UnityEditor;
using UnityEngine;
#if HAPTICLENS_XRMGMT
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine.XR.Management;
#endif
#if HAPTICLENS_OPENXR
using UnityEngine.XR.OpenXR;
#endif

namespace HapticLens.EditorTools
{
    /// <summary>One-time project setup: XRI Starter Assets (XR rig) and OpenXR for PC VR / Meta Quest.</summary>
    public static class HapticLensProjectSetup
    {
        [MenuItem("HapticLens/Setup/Import XRI Starter Assets", priority = 100)]
        public static bool ImportXriStarterAssets()
        {
            var samples = UnityEditor.PackageManager.UI.Sample.FindByPackage("com.unity.xr.interaction.toolkit", null);
            foreach (var s in samples)
            {
                if (s.displayName != "Starter Assets") continue;
                if (s.isImported)
                {
                    Debug.Log("[HapticLens] XRI Starter Assets already imported.");
                    return true;
                }
                bool ok = s.Import(UnityEditor.PackageManager.UI.Sample.ImportOptions.HideImportWindow |
                                   UnityEditor.PackageManager.UI.Sample.ImportOptions.OverridePreviousImports);
                Debug.Log($"[HapticLens] Imported XRI Starter Assets: {ok} -> {s.importPath}");
                return ok;
            }
            Debug.LogWarning("[HapticLens] XRI Starter Assets sample not found (is com.unity.xr.interaction.toolkit installed?)");
            return false;
        }

        [MenuItem("HapticLens/Setup/Configure OpenXR (PC + Quest)", priority = 101)]
        public static void ConfigureOpenXR()
        {
#if HAPTICLENS_XRMGMT && HAPTICLENS_OPENXR
            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget);
            if (perTarget == null)
            {
                // Create the folder through the AssetDatabase: folders made with System.IO are not yet known to it,
                // and the XR packages would then create "XR 1", "XR 2" ... duplicates.
                if (!AssetDatabase.IsValidFolder("Assets/XR")) AssetDatabase.CreateFolder("Assets", "XR");
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }

            foreach (var group in new[] { BuildTargetGroup.Standalone, BuildTargetGroup.Android })
            {
                if (!perTarget.HasSettingsForBuildTarget(group)) perTarget.CreateDefaultSettingsForBuildTarget(group);
                if (!perTarget.HasManagerSettingsForBuildTarget(group)) perTarget.CreateDefaultManagerSettingsForBuildTarget(group);
                var settings = perTarget.SettingsForBuildTarget(group);
                settings.InitManagerOnStart = true;
                bool assigned = XRPackageMetadataStore.AssignLoader(settings.Manager, "UnityEngine.XR.OpenXR.OpenXRLoader", group);
                Debug.Log($"[HapticLens] OpenXR loader for {group}: {assigned}");
                EditorUtility.SetDirty(settings);
                EditorUtility.SetDirty(settings.Manager);
            }
            EditorUtility.SetDirty(perTarget);

            EnableFeatures(BuildTargetGroup.Standalone, "OculusTouchControllerProfile", "MetaQuestTouchPlusControllerProfile",
                "MetaQuestTouchProControllerProfile", "ValveIndexControllerProfile", "HTCViveControllerProfile");
            EnableFeatures(BuildTargetGroup.Android, "MetaQuestFeature", "OculusTouchControllerProfile",
                "MetaQuestTouchPlusControllerProfile", "MetaQuestTouchProControllerProfile");

            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            // D3D12 + Quest Link (Oculus OpenXR runtime) crashed the 6000.5.0f1 editor while creating the eye textures.
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { UnityEngine.Rendering.GraphicsDeviceType.Vulkan });
            AssetDatabase.SaveAssets();
#else
            Debug.LogWarning("[HapticLens] XR Plug-in Management / OpenXR packages are not installed.");
#endif
        }

#if HAPTICLENS_XRMGMT && HAPTICLENS_OPENXR
        static void EnableFeatures(BuildTargetGroup group, params string[] typeNames)
        {
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (settings == null)
            {
                Debug.LogWarning($"[HapticLens] No OpenXR settings for {group}");
                return;
            }
            foreach (var f in settings.GetFeatures())
            {
                if (!typeNames.Contains(f.GetType().Name)) continue;
                f.enabled = true;
                EditorUtility.SetDirty(f);
                Debug.Log($"[HapticLens] OpenXR {group}: enabled {f.GetType().Name}");
            }
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
        }
#endif
    }
}
