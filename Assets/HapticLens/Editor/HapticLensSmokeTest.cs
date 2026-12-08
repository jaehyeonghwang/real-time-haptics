using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// End-to-end check on the demo scene without entering play mode: the lens camera renders a held object,
    /// the GPU pipeline analyses it, and the extracted signal must rise when the object's working part moves
    /// (and stay at zero for the control object). Also writes screenshots of the scene and lens views.
    ///   Unity -batchmode -projectPath . -executeMethod HapticLens.EditorTools.HapticLensSmokeTest.Run [-outDir dir]
    /// (needs a GPU, so do not pass -nographics)
    /// </summary>
    public static class HapticLensSmokeTest
    {
        public static void Run()
        {
            int code;
            try
            {
                string outDir = Arg("-outDir") ?? "Temp/HapticLensSmoke";
                code = Execute(outDir) ? 0 : 1;
            }
            catch (Exception e) { Debug.LogException(e); code = 2; }
            EditorApplication.Exit(code);
        }

        [MenuItem("HapticLens/Diagnostics/Run Smoke Test (demo scene)", priority = 201)]
        public static void RunMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            bool ok = Execute("Temp/HapticLensSmoke");
            EditorUtility.DisplayDialog("HapticLens", ok ? "Smoke test passed (see Console)." : "Smoke test FAILED (see Console).", "OK");
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        public static bool Execute(string outDir)
        {
            Directory.CreateDirectory(outDir);
            EditorSceneManager.OpenScene(HapticLensDemoBuilder.ScenePath, OpenSceneMode.Single);
            var lensSys = Object.FindAnyObjectByType<HapticLensLens>();
            Camera view = lensSys != null && lensSys.viewCamera != null ? lensSys.viewCamera : Object.FindAnyObjectByType<Camera>();

            // Screenshots of the scene
            RenderView(view, Path.Combine(outDir, "view_rig_camera.png"));
            var overview = new GameObject("Overview Cam").AddComponent<Camera>();
            overview.transform.SetPositionAndRotation(new Vector3(0f, 1.3f, 0.02f), Quaternion.LookRotation(new Vector3(0f, 0.74f, 0.7f) - new Vector3(0f, 1.3f, 0.02f)));
            overview.fieldOfView = 55f;
            overview.nearClipPlane = 0.02f;
            RenderView(overview, Path.Combine(outDir, "view_overview.png"));
            Object.DestroyImmediate(overview.gameObject);

            bool ok = true;
            // Spinning parts. The acceleration algorithm (HapticLens default) responds to CHANGES of motion: a steady
            // spin gives ~0, a speed-varying spin gives a signal. The linear (velocity-like) mode responds to a steady spin.
            Action<Transform, Quaternion, int> steadySpin = (t, b, f) => t.localRotation = b * Quaternion.Euler(0f, 0f, f * 18f);
            Action<Transform, Quaternion, int> varyingSpin = (t, b, f) => t.localRotation = b * Quaternion.Euler(0f, 0f, f * 18f + 40f * Mathf.Sin(2f * Mathf.PI * 2.5f * f / 60f));
            ok &= TestObject("Power Drill", "Chuck", varyingSpin, true, view, outDir);
            ok &= TestObject("Power Drill", "Chuck", steadySpin, true, view, outDir, MotionAlgorithm.LinearPhase, "steady spin, linear");
            TestObject("Power Drill", "Chuck", steadySpin, null, view, outDir, MotionAlgorithm.AccelerationPhase, "steady spin, accel (expect ~0)");
            ok &= TestObject("Handheld Fan", "Blades", varyingSpin, true, view, outDir);
            ok &= TestObject("Electric Toothbrush", "Head", (t, b, f) => t.localRotation = b * Quaternion.Euler(0f, 0f, 22f * Mathf.Sin(2f * Mathf.PI * 11f * f / 60f)), true, view, outDir);
            // The beaters sit under the mixer body, so look at it from the side (as when it is held up).
            var side = new GameObject("Side Cam").AddComponent<Camera>();
            var mixer = FindTarget("Hand Mixer");
            if (mixer != null)
            {
                var focus = mixer.focusRegion != null ? mixer.focusRegion.position : mixer.transform.position;
                side.transform.SetPositionAndRotation(focus + new Vector3(0.05f, 0.08f, -0.45f), Quaternion.LookRotation(new Vector3(-0.05f, -0.08f, 0.45f)));
            }
            ok &= TestObject("Hand Mixer", "Beater L", (t, b, f) => t.localRotation = b * Quaternion.Euler(0f, -f * 21f, 0f), true, side, outDir);
            Object.DestroyImmediate(side.gameObject);
            ok &= TestObject("Wooden Block", null, null, false, view, outDir);
            Debug.Log(ok ? "[HapticLens smoke] PASS" : "[HapticLens smoke] FAIL");
            return ok;
        }

        static bool TestObject(string name, string partName, Action<Transform, Quaternion, int> animate, bool? expectMotion, Camera view, string outDir,
            MotionAlgorithm algorithm = MotionAlgorithm.AccelerationPhase, string label = null)
        {
            HapticLensTarget target = FindTarget(name);
            if (target == null) { Debug.LogError($"[HapticLens smoke] {name} not found"); return false; }
            target.RefreshBounds();

            Transform part = partName != null ? FindDeep(target.transform, partName) : null;
            Quaternion baseRot = part != null ? part.localRotation : Quaternion.identity;

            var lensGo = new GameObject("Smoke Lens");
            var lens = lensGo.AddComponent<HapticLensLens>();
            lens.viewCamera = view;
            lens.mode = LensMode.ObjectCentered; // single-view check of the core pipeline
            var settings = new AnalysisSettings { algorithm = algorithm };
            lens.Configure(settings.Size);
            var xs = new ExtractionSettings();
            var ss = new SynthesisSettings();
            var extractor = new MotionSignalExtractor();
            var synth = new HapticSignalSynthesizer();
            var stats = new float[16];
            var cmd = new CommandBuffer { name = "smoke" };
            float staticRoi = 0f, movingRoi = 0f, movingSignal = 0f, maxAmp = 0f, movingFrameMean = 0f, movingFrameMax = 0f;
            int staticN = 0, movingN = 0;
            RectInt lastRoi = default;
            bool rendered = true;

            var fft = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensFFT.compute");
            var motion = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensMotion.compute");
            using (var gpu = new HapticLensMotionGPU(fft, motion, settings))
            {
                for (int f = 0; f < 120; f++)
                {
                    if (f >= 40 && part != null) animate(part, baseRot, f - 40);
                    if (!lens.RenderTarget(target, RoiSource.AffordanceRegion, out var roi)) { rendered = false; break; }
                    lastRoi = roi;
                    cmd.Clear();
                    gpu.EnqueueCapture(cmd, lens.Texture, HapticLensLens.SourceIsLinear);
                    gpu.EnqueueAnalysis(cmd, roi, extractor.WindowMin, true, 0.5f);
                    Graphics.ExecuteCommandBuffer(cmd);
                    gpu.StatsBuffer.GetData(stats);
                    var st = MotionStats.FromArray(stats, gpu.PixelCount);
                    double time = f / 60.0;
                    extractor.Process(st, xs, time, out float sig);
                    var frame = synth.Push(sig, time, settings.analysisRateHz, ss);
                    float roiMean = st.roiCount > 0 ? st.roiSumMag / st.roiCount : 0f;
                    if (f >= 20 && f < 40) { staticRoi += roiMean; staticN++; }
                    if (f >= 60)
                    {
                        movingRoi += roiMean; movingSignal += sig; movingN++;
                        maxAmp = Mathf.Max(maxAmp, frame.amplitude);
                        movingFrameMean += st.sumMag / st.pixelCount;
                        movingFrameMax = Mathf.Max(movingFrameMax, st.maxMag);
                    }
                    if (f == 100 && label == null)
                    {
                        string slug = name.Replace(' ', '_');
                        SaveRT(lens.Texture, Path.Combine(outDir, $"lens_{slug}.png"));
                        SaveRT(gpu.VisualizationTexture, Path.Combine(outDir, $"motion_{slug}.png"));
                    }
                }
            }
            cmd.Release();
            if (part != null) part.localRotation = baseRot;
            Object.DestroyImmediate(lensGo);

            if (!rendered) { Debug.LogError($"[HapticLens smoke] {name}: object not visible to the lens"); return false; }
            staticRoi /= Mathf.Max(1, staticN);
            movingRoi /= Mathf.Max(1, movingN);
            movingSignal /= Mathf.Max(1, movingN);
            movingFrameMean /= Mathf.Max(1, movingN);
            bool pass = expectMotion == null || (expectMotion.Value ? movingRoi > 0.1f && movingRoi > 5f * staticRoi + 1e-3f : movingRoi < 0.05f);
            string verdict = expectMotion == null ? "info" : pass ? "ok" : "UNEXPECTED";
            Debug.Log($"[HapticLens smoke] {name + (label != null ? " (" + label + ")" : ""),-44} roi {lastRoi} | static roi |f| {staticRoi:0.0000} | moving roi |f| {movingRoi:0.000} " +
                      $"| frame mean {movingFrameMean:0.000} max {movingFrameMax:0.00} | mean signal {movingSignal:0.000} | max amplitude {maxAmp:0.00} -> {verdict}");
            return pass;
        }

        static HapticLensTarget FindTarget(string name)
        {
            foreach (var t in Object.FindObjectsByType<HapticLensTarget>(FindObjectsInactive.Exclude))
                if (t.displayName == name) return t;
            return null;
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                var r = FindDeep(c, name);
                if (r != null) return r;
            }
            return null;
        }

        static void RenderView(Camera cam, string path)
        {
            if (cam == null) return;
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            var prevTarget = cam.targetTexture;
            var prevEye = cam.stereoTargetEye;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = prevTarget;
            cam.stereoTargetEye = prevEye;
            SaveRT(rt, path);
            rt.Release();
            Object.DestroyImmediate(rt);
        }

        static void SaveRT(RenderTexture rt, string path)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
