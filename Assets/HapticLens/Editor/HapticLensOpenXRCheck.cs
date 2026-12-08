#if HAPTICLENS_XRMGMT && HAPTICLENS_OPENXR
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Without an enabled OpenXR interaction profile the runtime registers no action sets: the headset tracks, but the
    /// controllers send no input, so nothing can be grabbed. On editor load (outside play mode) this re-runs the
    /// OpenXR setup when no controller profile is enabled for PC or Android.
    /// </summary>
    [InitializeOnLoad]
    static class HapticLensOpenXRCheck
    {
        static HapticLensOpenXRCheck()
        {
            EditorApplication.delayCall += Check;
        }

        static bool HasProfile(BuildTargetGroup group)
        {
            var s = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            return s == null || s.GetFeatures<OpenXRInteractionFeature>().Any(f => f.enabled);
        }

        static void Check()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Application.isBatchMode) return;
            if (HasProfile(BuildTargetGroup.Standalone) && HasProfile(BuildTargetGroup.Android)) return;
            Debug.LogWarning("[HapticLens] No OpenXR controller profile enabled (controllers would give no input). Enabling them now.");
            HapticLensProjectSetup.ConfigureOpenXR();
        }
    }
}
#endif
