using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Rebuilds the demo scene once after a script reload when the marker file Library/HapticLens.rebuild-demo
    /// exists (written by tools that changed the demo objects while the editor was open: pistol, sanding block,
    /// sponge, drink / pour). Skipped, and the marker
    /// kept, while in play mode or when an open scene has unsaved changes.
    /// </summary>
    [InitializeOnLoad]
    static class HapticLensAutoRebuild
    {
        const string Marker = "Library/HapticLens.rebuild-demo";

        static HapticLensAutoRebuild()
        {
            if (File.Exists(Marker)) EditorApplication.delayCall += TryRebuild;
        }

        static void TryRebuild()
        {
            if (!File.Exists(Marker)) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryRebuild;
                return;
            }
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var sc = EditorSceneManager.GetSceneAt(i);
                if (sc.isDirty)
                {
                    Debug.LogWarning($"[HapticLens] Demo rebuild pending: save or discard the changes of '{sc.name}', " +
                                     "then run HapticLens/Build Demo Scene.");
                    return;
                }
            }
            File.Delete(Marker);
            HapticLensDemoBuilder.BuildDemoScene();
            EditorSceneManager.OpenScene(HapticLensDemoBuilder.ScenePath);
            Debug.Log("[HapticLens] Demo scene rebuilt with the new objects (Library/HapticLens.rebuild-demo).");
        }
    }
}
