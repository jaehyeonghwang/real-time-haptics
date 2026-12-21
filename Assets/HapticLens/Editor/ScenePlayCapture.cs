using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Plays scenes one after the other (Play starts in the scene, the open scene stays) and records, every analysis
    /// frame, the amplitude of each region condition, and every shotSec a strip of the user's four directions.
    /// Trigger: Temp/scene_play.txt with lines "Assets/.../Scene.unity|seconds|shotSec". Output: Temp/ScenePlay/
    /// &lt;scene&gt;_amp.csv, &lt;scene&gt;_strip_&lt;n&gt;.png (8 rows each) and done.txt (also the controller's own log path).
    /// </summary>
    [InitializeOnLoad]
    public static class ScenePlayCapture
    {
        const string Trigger = "Temp/scene_play.txt";
        const string OutDir = "Temp/ScenePlay";
        const string KeyQueue = "HapticLens.PlayCapture.Queue", KeyCurrent = "HapticLens.PlayCapture.Current";
        const int Tile = 200, RowsPerSheet = 8;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static double s_next, s_start = -1, s_nextShot;
        static float s_seconds, s_shot;
        static string s_name;
        static StringBuilder s_csv;
        static Texture2D s_sheet;
        static int s_row, s_sheetNo;
        static Camera s_cam;
        static RenderTexture s_rt;
        static RegionHapticsController s_ctrl;

        static ScenePlayCapture()
        {
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        static void Tick()
        {
            if (EditorApplication.isPlaying) { Record(); return; }
            if (EditorApplication.timeSinceStartup < s_next || EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) return;
            s_next = EditorApplication.timeSinceStartup + 1.0;
            if (!File.Exists(Trigger)) return;
            var lines = File.ReadAllLines(Trigger);
            File.Delete(Trigger);
            Directory.CreateDirectory(OutDir);
            File.WriteAllText(Path.Combine(OutDir, "done.txt"), "");
            SessionState.SetString(KeyQueue, string.Join("\n", lines));
            StartNext();
        }

        static void StartNext()
        {
            var q = SessionState.GetString(KeyQueue, "").Split('\n');
            int i = 0;
            while (i < q.Length && q[i].Trim().Length == 0) i++;
            if (i >= q.Length)
            {
                SessionState.SetString(KeyQueue, "");
                SessionState.SetString(KeyCurrent, "");
                EditorSceneManager.playModeStartScene = null;
                File.AppendAllText(Path.Combine(OutDir, "done.txt"), "finished\n");
                return;
            }
            string line = q[i].Trim();
            SessionState.SetString(KeyQueue, string.Join("\n", q, i + 1, q.Length - i - 1));
            SessionState.SetString(KeyCurrent, line);
            var asset = AssetDatabase.LoadAssetAtPath<SceneAsset>(line.Split('|')[0]);
            if (asset == null) { File.AppendAllText(Path.Combine(OutDir, "done.txt"), "missing " + line + "\n"); StartNext(); return; }
            EditorSceneManager.playModeStartScene = asset;
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayMode(PlayModeStateChange s)
        {
            if (s == PlayModeStateChange.EnteredEditMode && SessionState.GetString(KeyCurrent, "").Length > 0)
            {
                SessionState.SetString(KeyCurrent, "");
                StartNext();
            }
        }

        static void Record()
        {
            string line = SessionState.GetString(KeyCurrent, "");
            if (line.Length == 0) return;
            double now = EditorApplication.timeSinceStartup;
            if (s_start < 0 || s_name == null)
            {
                var p = line.Split('|');
                s_name = Path.GetFileNameWithoutExtension(p[0]);
                s_seconds = p.Length > 1 ? float.Parse(p[1], Inv) : 30f;
                s_shot = p.Length > 2 ? float.Parse(p[2], Inv) : 1f;
                s_start = now;
                s_nextShot = now + 1.0;
                s_csv = new StringBuilder("t");
                foreach (var n in System.Enum.GetNames(typeof(RegionCondition))) s_csv.Append(",amp_").Append(n.ToLowerInvariant());
                s_csv.Append('\n');
                s_row = 0; s_sheetNo = 0;
                s_sheet = new Texture2D(Tile * 4, Tile * RowsPerSheet, TextureFormat.RGB24, false);
                s_rt = new RenderTexture(Tile, Tile, 24);
                s_cam = new GameObject("Play Capture Camera").AddComponent<Camera>();
                s_cam.enabled = false;
                s_cam.fieldOfView = 90f;
                s_cam.nearClipPlane = 0.05f;
                s_cam.stereoTargetEye = StereoTargetEyeMask.None;
                s_ctrl = Object.FindAnyObjectByType<RegionHapticsController>();
                // optional 4th field: a gaze tour for the desktop viewer, "yaw:pitch:sec;..." (test only, not saved)
                var viewer = p.Length > 3 ? Object.FindAnyObjectByType<HapticLens.Demo.ScriptedViewer>() : null;
                if (viewer != null)
                {
                    var keys = new List<HapticLens.Demo.ScriptedViewer.GazeKey>();
                    float kt = 0f;
                    foreach (var k in p[3].Split(';'))
                    {
                        var f = k.Split(':');
                        keys.Add(new HapticLens.Demo.ScriptedViewer.GazeKey(kt, float.Parse(f[0], Inv), float.Parse(f[1], Inv)));
                        kt += float.Parse(f[2], Inv);
                    }
                    viewer.keys = keys.ToArray();
                    viewer.loopSec = kt;
                }
            }
            float t = (float)(now - s_start);
            if (s_ctrl != null)
            {
                s_csv.Append(t.ToString("0.000", Inv));
                foreach (var a in s_ctrl.RegionAmplitude) s_csv.Append(',').Append(a.ToString("0.000", Inv));
                s_csv.Append('\n');
            }
            if (now >= s_nextShot && s_cam != null)
            {
                s_nextShot += s_shot;
                for (int k = 0; k < 4; k++)
                {
                    s_cam.transform.SetPositionAndRotation(new Vector3(0f, 1.6f, 0f), Quaternion.Euler(10f, k * 90f, 0f));
                    s_cam.targetTexture = s_rt;
                    s_cam.Render();
                    RenderTexture.active = s_rt;
                    s_sheet.ReadPixels(new Rect(0, 0, Tile, Tile), k * Tile, (RowsPerSheet - 1 - s_row) * Tile);
                    RenderTexture.active = null;
                }
                s_cam.targetTexture = null;
                if (++s_row == RowsPerSheet) FlushSheet();
            }
            if (t >= s_seconds) Finish();
        }

        static void FlushSheet()
        {
            if (s_row == 0) return;
            s_sheet.Apply();
            File.WriteAllBytes(Path.Combine(OutDir, $"{s_name}_strip_{s_sheetNo++}.png"), s_sheet.EncodeToPNG());
            var clear = new Color32[s_sheet.width * s_sheet.height];
            s_sheet.SetPixels32(clear);
            s_row = 0;
        }

        static void Finish()
        {
            FlushSheet();
            File.WriteAllText(Path.Combine(OutDir, s_name + "_amp.csv"), s_csv.ToString());
            File.AppendAllText(Path.Combine(OutDir, "done.txt"), s_name + (s_ctrl != null && s_ctrl.LogPath != null ? " log " + s_ctrl.LogPath : "") + "\n");
            if (s_rt != null) Object.DestroyImmediate(s_rt);
            if (s_sheet != null) Object.DestroyImmediate(s_sheet);
            s_start = -1; s_name = null; s_cam = null; s_ctrl = null;
            EditorApplication.ExitPlaymode();
        }
    }
}
