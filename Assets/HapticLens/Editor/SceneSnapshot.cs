using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HapticLens.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Snapshots of a scene at given scene times, without Play and without touching the open scene: the scene is
    /// loaded into a preview scene, its TimedMotions are posed at each time, and a 3 x 2 sheet is saved (the user's
    /// view front / right / back / left, a view from above without the ceiling, a corner view).
    /// Trigger: write Temp/scene_snapshot.txt with lines "Assets/.../Scene.unity|t1,t2,..."; the sheets go to
    /// Temp/SceneSnapshots/&lt;scene&gt;_&lt;t&gt;.png and done.txt lists them.
    /// </summary>
    [InitializeOnLoad]
    public static class SceneSnapshot
    {
        const string Trigger = "Temp/scene_snapshot.txt";
        const string OutDir = "Temp/SceneSnapshots";
        const int Tile = 400;
        static double s_next;

        static SceneSnapshot() => EditorApplication.update += Poll;

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < s_next) return;
            s_next = EditorApplication.timeSinceStartup + 1.0;
            if (!File.Exists(Trigger) || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            string[] lines = File.ReadAllLines(Trigger);
            File.Delete(Trigger);
            Directory.CreateDirectory(OutDir);
            var done = new List<string>();
            foreach (var line in lines)
            {
                var parts = line.Trim().Split('|');
                if (parts.Length < 2 || !File.Exists(parts[0])) continue;
                var times = new List<float>();
                foreach (var s in parts[1].Split(','))
                    if (float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float t)) times.Add(t);
                try { done.AddRange(Shoot(parts[0], times)); }
                catch (System.Exception e) { done.Add("error " + parts[0] + ": " + e.Message); }
            }
            File.WriteAllLines(Path.Combine(OutDir, "done.txt"), done);
        }

        static IEnumerable<string> Shoot(string scenePath, List<float> times)
        {
            var scene = EditorSceneManager.OpenPreviewScene(scenePath);
            var made = new List<string>();
            var camGo = new GameObject("Snapshot Camera");
            try
            {
                SceneManager.MoveGameObjectToScene(camGo, scene);
                var cam = camGo.AddComponent<Camera>();
                cam.scene = scene;
                cam.enabled = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.15f, 0.15f, 0.18f);
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 200f;
                var motions = new List<TimedMotion>();
                var ceilings = new List<Renderer>();
                var awake = typeof(TimedMotion).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
                foreach (var root in scene.GetRootGameObjects())
                {
                    motions.AddRange(root.GetComponentsInChildren<TimedMotion>(true));
                    foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                        if (r.name.StartsWith("Ceiling")) ceilings.Add(r);
                }
                foreach (var m in motions) awake?.Invoke(m, null);

                var rt = new RenderTexture(Tile, Tile, 24);
                var sheet = new Texture2D(Tile * 3, Tile * 2, TextureFormat.RGB24, false);
                var eye = new Vector3(0f, 1.6f, 0f);
                string name = Path.GetFileNameWithoutExtension(scenePath);
                foreach (float t in times)
                {
                    foreach (var m in motions) m.Apply(t);
                    for (int k = 0; k < 6; k++)
                    {
                        foreach (var r in ceilings) r.enabled = k != 4;
                        if (k < 4) { cam.fieldOfView = 90f; camGo.transform.SetPositionAndRotation(eye, Quaternion.Euler(10f, k * 90f, 0f)); }
                        else if (k == 4) { cam.fieldOfView = 70f; camGo.transform.SetPositionAndRotation(new Vector3(0f, 7.5f, 0f), Quaternion.Euler(90f, 0f, 0f)); }
                        else { cam.fieldOfView = 70f; camGo.transform.SetPositionAndRotation(new Vector3(-3f, 2.4f, -3f), Quaternion.LookRotation(new Vector3(3f, -1.2f, 4f))); }
                        cam.targetTexture = rt;
                        cam.Render();
                        RenderTexture.active = rt;
                        sheet.ReadPixels(new Rect(0, 0, Tile, Tile), (k % 3) * Tile, (1 - k / 3) * Tile);
                        RenderTexture.active = null;
                    }
                    sheet.Apply();
                    string file = Path.Combine(OutDir, $"{name}_{t:0.0}.png");
                    File.WriteAllBytes(file, sheet.EncodeToPNG());
                    made.Add(file);
                }
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(sheet);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return made;
        }
    }
}
