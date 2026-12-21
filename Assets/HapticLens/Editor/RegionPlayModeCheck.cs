using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Plays each region scenario for one gaze loop (desktop, scripted), so the controller writes its CSV log, and
    /// saves a few snapshots: the user's view and the 8 region-lens views side by side.
    ///   Unity -batchmode -projectPath . -executeMethod HapticLens.EditorTools.RegionPlayModeCheck.Run
    /// (no -quit, no -nographics; the check exits the editor itself). Output folder: argument -regionCheckOut, else
    /// Library/RegionCheck.
    /// </summary>
    [InitializeOnLoad]
    public static class RegionPlayModeCheck
    {
        const string KeyQueue = "HapticLens.RegionCheck.Queue";
        const string KeyOut = "HapticLens.RegionCheck.Out";
        const string KeySeconds = "HapticLens.RegionCheck.Seconds";
        static readonly float[] SnapshotTimes = { 3f, 9f, 18f, 22f, 33f, 37f };

        static double s_t0 = -1;
        static int s_nextSnap;
        static RegionHapticsController s_ctrl;
        static int s_frames;
        static bool s_done;
        static readonly float[] s_maxAmp = new float[RegionHapticsController.ConditionCount];

        static RegionPlayModeCheck()
        {
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        public static void Run()
        {
            string outDir = "Library/RegionCheck";
            float seconds = 42f;
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-regionCheckOut") outDir = args[i + 1];
                if (args[i] == "-regionCheckSeconds") float.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out seconds);
            }
            Directory.CreateDirectory(outDir);
            SessionState.SetString(KeyOut, outDir);
            SessionState.SetFloat(KeySeconds, seconds);
            SessionState.SetString(KeyQueue, string.Join("|", RegionScenarioBuilder.AllPaths));
            StartNext();
        }

        static void StartNext()
        {
            string q = SessionState.GetString(KeyQueue, "");
            if (string.IsNullOrEmpty(q))
            {
                Debug.Log("[RegionCheck] done");
                EditorApplication.Exit(0);
                return;
            }
            var parts = new List<string>(q.Split('|'));
            string scene = parts[0];
            parts.RemoveAt(0);
            SessionState.SetString(KeyQueue, string.Join("|", parts));
            if (parts.Count == 0) SessionState.SetString(KeyQueue, "");
            EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
            s_t0 = -1;
            s_nextSnap = 0;
            s_frames = 0;
            s_done = false;
            for (int i = 0; i < s_maxAmp.Length; i++) s_maxAmp[i] = 0f;
            Debug.Log($"[RegionCheck] playing {scene}");
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange s)
        {
            if (s != PlayModeStateChange.EnteredEditMode || string.IsNullOrEmpty(SessionState.GetString(KeyOut, ""))) return;
            EditorApplication.delayCall += StartNext;
        }

        static void Tick()
        {
            if (s_done || !EditorApplication.isPlaying || string.IsNullOrEmpty(SessionState.GetString(KeyOut, ""))) return;
            if (s_t0 < 0)
            {
                s_ctrl = Object.FindAnyObjectByType<RegionHapticsController>();
                if (s_ctrl == null) return;
                s_done = false;
                s_t0 = Time.realtimeSinceStartupAsDouble;
                return;
            }
            float e = Time.timeSinceLevelLoad;
            s_frames++;
            for (int c = 0; c < s_maxAmp.Length; c++) s_maxAmp[c] = Mathf.Max(s_maxAmp[c], s_ctrl.RegionAmplitude[c]);
            if (s_nextSnap < SnapshotTimes.Length && e >= SnapshotTimes[s_nextSnap])
            {
                Snapshot(SnapshotTimes[s_nextSnap]);
                s_nextSnap++;
            }
            if (e >= SessionState.GetFloat(KeySeconds, 42f))
            {
                Debug.Log($"[RegionCheck] {s_ctrl.scenarioName}: {s_frames} editor frames, error={s_ctrl.LastError ?? "none"}, " +
                          $"max amplitude eye {s_maxAmp[0]:0.00} hand {s_maxAmp[1]:0.00} around {s_maxAmp[2]:0.00} world {s_maxAmp[3]:0.00} switch {s_maxAmp[4]:0.00}, log {s_ctrl.LogPath}");
                s_done = true;
                s_ctrl.StopRecording();
                EditorApplication.ExitPlaymode();
            }
        }

        static void Snapshot(float t)
        {
            string outDir = SessionState.GetString(KeyOut, "Library/RegionCheck");
            string name = s_ctrl.scenarioName.Replace(' ', '_');
            var lens = s_ctrl.lens;
            var cam = lens != null ? lens.Head : Camera.main;
            if (cam != null)
            {
                var rt = new RenderTexture(480, 360, 24);
                var prev = cam.targetTexture;
                cam.targetTexture = rt;
                bool submitted = false;
                if (GraphicsSettings.currentRenderPipeline != null)
                {
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) { RenderPipeline.SubmitRenderRequest(cam, req); submitted = true; }
                }
                if (!submitted) cam.Render();
                cam.targetTexture = prev;
                Save(rt, Path.Combine(outDir, $"{name}_view_{t:0}s.png"));
                rt.Release();
                Object.DestroyImmediate(rt);
            }
            var panel = GameObject.Find("[Region Panel]");
            if (panel != null)
            {
                var go = new GameObject("Check Panel Camera");
                var pc = go.AddComponent<Camera>();
                pc.enabled = false;
                pc.fieldOfView = 40f;
                pc.nearClipPlane = 0.01f;
                pc.clearFlags = CameraClearFlags.SolidColor;
                pc.backgroundColor = Color.gray;
                var pt = panel.transform;
                go.transform.SetPositionAndRotation(pt.position - pt.forward * 0.75f, pt.rotation);
                var rt = new RenderTexture(480, 600, 24);
                pc.targetTexture = rt;
                bool sub = false;
                if (GraphicsSettings.currentRenderPipeline != null)
                {
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(pc, req)) { RenderPipeline.SubmitRenderRequest(pc, req); sub = true; }
                }
                if (!sub) pc.Render();
                pc.targetTexture = null;
                Save(rt, Path.Combine(outDir, $"{name}_panel_{t:0}s.png"));
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(go);
            }
            if (lens != null && lens.Size > 0)
            {
                int n = lens.Size, scale = 3;
                var sheet = new Texture2D(RegionLens.ViewCount * n * scale, n * scale, TextureFormat.RGBA32, false);
                for (int i = 0; i < RegionLens.ViewCount; i++)
                {
                    var tex = ReadBack(lens.Texture(i));
                    var m = lens.Mask(i);
                    var rot = lens.MaskMatrix(i);
                    var rot2 = lens.MaskMatrix2(i);
                    for (int y = 0; y < n * scale; y++)
                        for (int x = 0; x < n * scale; x++)
                        {
                            Color col = tex.GetPixel(x / scale, y / scale);
                            if (!RegionLens.Keeps(m, rot, rot2, (x / scale) + 0.5f, (y / scale) + 0.5f, n))
                                col = m.w > 1.5f ? Color.Lerp(col, Color.black, 0.7f) : Color.Lerp(col, Color.red, 0.45f);
                            sheet.SetPixel(i * n * scale + x, y, col);
                        }
                    Object.DestroyImmediate(tex);
                }
                sheet.Apply();
                File.WriteAllBytes(Path.Combine(outDir, $"{name}_lens_{t:0}s.png"), sheet.EncodeToPNG());
                Object.DestroyImmediate(sheet);
            }
        }

        static Texture2D ReadBack(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            return tex;
        }

        static void Save(RenderTexture rt, string path)
        {
            var tex = ReadBack(rt);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
