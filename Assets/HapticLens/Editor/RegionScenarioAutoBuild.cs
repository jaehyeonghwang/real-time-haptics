using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Rebuilds the region scenario scenes when <see cref="RegionScenarioBuilder.BuildVersion"/> is newer than the
    /// scenes in the project (marker file in Library/), once the editor has finished loading the scripts. The scene
    /// that was open is reopened afterwards. Never in play mode or batch mode.
    /// </summary>
    [InitializeOnLoad]
    public static class RegionScenarioAutoBuild
    {
        const string Marker = "Library/HapticLensRegionScenes.version";

        static RegionScenarioAutoBuild()
        {
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += TryBuild;
        }

        static int BuiltVersion()
        {
            try { return File.Exists(Marker) && int.TryParse(File.ReadAllText(Marker).Trim(), out int v) ? v : 0; }
            catch { return 0; }
        }

        public static void MarkBuilt()
        {
            try { File.WriteAllText(Marker, RegionScenarioBuilder.BuildVersion.ToString()); }
            catch (IOException e) { Debug.LogWarning($"[HapticLens] Could not write {Marker}: {e.Message}"); }
        }

        static void TryBuild()
        {
            if (BuiltVersion() >= RegionScenarioBuilder.BuildVersion) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryBuild;
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.Log("[HapticLens] Region scenes are out of date: run HapticLens > Region Scenarios > Build All.");
                MarkBuilt(); // the user declined: do not ask again on every reload
                return;
            }
            string open = EditorSceneManager.GetActiveScene().path;
            Debug.Log($"[HapticLens] Rebuilding the region scenes (version {RegionScenarioBuilder.BuildVersion}).");
            RegionScenarioBuilder.BuildAll();
            if (!string.IsNullOrEmpty(open) && File.Exists(open))
                EditorSceneManager.OpenScene(open, OpenSceneMode.Single);
        }
    }
}
