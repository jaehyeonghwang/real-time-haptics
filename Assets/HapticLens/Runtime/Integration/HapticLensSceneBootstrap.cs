using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Adds components introduced after a scene was built (VR panel, hybrid synthesiser, controller-model hider,
    /// controller layout) to its HapticLens system. Scenes that already have them are left as they are.
    /// </summary>
    static class HapticLensSceneBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AddMissingComponents()
        {
            var controller = Object.FindAnyObjectByType<HapticLensController>();
            if (controller == null) return;
            var go = controller.gameObject;
            if (Object.FindAnyObjectByType<HapticLensVRPanel>(FindObjectsInactive.Include) == null)
                go.AddComponent<HapticLensVRPanel>().controller = controller;
            if (Object.FindAnyObjectByType<HapticHybridSynth>(FindObjectsInactive.Include) == null)
                go.AddComponent<HapticHybridSynth>().controller = controller;
            if (Object.FindAnyObjectByType<PipelinePresetSwitcher>(FindObjectsInactive.Include) == null)
                go.AddComponent<PipelinePresetSwitcher>().controller = controller;
#if HAPTICLENS_XRI3
            if (Object.FindAnyObjectByType<XRControllerVisualHider>(FindObjectsInactive.Include) == null)
                go.AddComponent<XRControllerVisualHider>();
            if (Object.FindAnyObjectByType<XRInputLayout>(FindObjectsInactive.Include) == null)
                go.AddComponent<XRInputLayout>();
#endif
        }
    }
}
