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

        /// <summary>Wide shots: lines "Assets/.../Scene.unity|t1,t2|width|height|verticalFov|pitch|yaw" in
        /// Temp/scene_wide.txt; one image per time from the user's eye (antialiased), saved as Temp/SceneSnapshots/&lt;scene&gt;_wide_&lt;t&gt;.png.</summary>
        const string WideTrigger = "Temp/scene_wide.txt";

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < s_next) return;
            s_next = EditorApplication.timeSinceStartup + 1.0;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            if (File.Exists(WideTrigger)) PollWide();
            if (!File.Exists(Trigger)) return;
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

        static void PollWide()
        {
            string[] lines = File.ReadAllLines(WideTrigger);
            File.Delete(WideTrigger);
            Directory.CreateDirectory(OutDir);
            var done = new List<string>();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var line in lines)
            {
                var p = line.Trim().Split('|');
                if (p.Length < 2 || !File.Exists(p[0])) continue;
                var times = new List<float>();
                foreach (var s in p[1].Split(','))
                    if (float.TryParse(s, System.Globalization.NumberStyles.Float, inv, out float t)) times.Add(t);
                int w = p.Length > 2 ? int.Parse(p[2], inv) : 1920;
                int h = p.Length > 3 ? int.Parse(p[3], inv) : 1080;
                float fov = p.Length > 4 ? float.Parse(p[4], inv) : 60f;
                float pitch = p.Length > 5 ? float.Parse(p[5], inv) : 5f;
                float yaw = p.Length > 6 ? float.Parse(p[6], inv) : 0f;
                var pos = p.Length > 9
                    ? new Vector3(float.Parse(p[7], inv), float.Parse(p[8], inv), float.Parse(p[9], inv))
                    : new Vector3(0f, 1.6f, 0f);
                try { done.AddRange(ShootWide(p[0], times, w, h, fov, pitch, yaw, pos)); }
                catch (System.Exception e) { done.Add("error " + p[0] + ": " + e.Message); }
            }
            File.WriteAllLines(Path.Combine(OutDir, "done_wide.txt"), done);
        }

        static IEnumerable<string> ShootWide(string scenePath, List<float> times, int w, int h, float fov, float pitch, float yaw, Vector3 pos)
        {
            var scene = EditorSceneManager.OpenPreviewScene(scenePath);
            var made = new List<string>();
            var camGo = new GameObject("Wide Snapshot Camera");
            try
            {
                SceneManager.MoveGameObjectToScene(camGo, scene);
                var cam = camGo.AddComponent<Camera>();
                cam.scene = scene;
                cam.enabled = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.15f, 0.15f, 0.18f);
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 300f;
                cam.fieldOfView = fov;
                cam.aspect = (float)w / h;
                camGo.transform.SetPositionAndRotation(pos, Quaternion.Euler(pitch, yaw, 0f));
                var motions = new List<TimedMotion>();
                foreach (var root in scene.GetRootGameObjects())
                {
                    motions.AddRange(root.GetComponentsInChildren<TimedMotion>(true));
                    // a photo of the scene: no help text, no rays
                    foreach (var tm in root.GetComponentsInChildren<TextMesh>(true))
                        if (tm.TryGetComponent(out Renderer r)) r.enabled = false;
                    foreach (var lr in root.GetComponentsInChildren<LineRenderer>(true)) lr.enabled = false;
                }
                var awake = typeof(TimedMotion).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
                foreach (var m in motions) awake?.Invoke(m, null);

                var rt = new RenderTexture(w, h, 24) { antiAliasing = 8 };
                var resolved = new RenderTexture(w, h, 0);
                var img = new Texture2D(w, h, TextureFormat.RGB24, false);
                string name = Path.GetFileNameWithoutExtension(scenePath);
                foreach (float t in times)
                {
                    foreach (var m in motions) m.Apply(t);
                    cam.targetTexture = rt;
                    cam.Render();
                    Graphics.Blit(rt, resolved);
                    RenderTexture.active = resolved;
                    img.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    RenderTexture.active = null;
                    img.Apply();
                    string file = Path.Combine(OutDir, $"{name}_wide_{t:0.0}.png");
                    File.WriteAllBytes(file, img.EncodeToPNG());
                    made.Add(file);
                }
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(resolved);
                Object.DestroyImmediate(img);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return made;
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
