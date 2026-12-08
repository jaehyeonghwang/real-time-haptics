using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Command-line entry points (Unity -batchmode -executeMethod ...):
    ///   HapticLens.EditorTools.HapticLensBatch.Setup        import XRI Starter Assets + configure OpenXR
    ///   HapticLens.EditorTools.HapticLensBatch.BuildDemo    build the demo scene
    ///   HapticLens.EditorTools.HapticLensBatch.Parity       GPU parity + benchmark (do NOT pass -nographics)
    ///         -parityDir &lt;dir with meta.json + frames.f32&gt;   [-refUnwrap 0|1]
    /// </summary>
    public static class HapticLensBatch
    {
        public static void Setup()
        {
            int code = 0;
            try
            {
                if (!HapticLensProjectSetup.ImportXriStarterAssets()) code = 1;
                HapticLensProjectSetup.ConfigureOpenXR();
                AssetDatabase.SaveAssets();
            }
            catch (Exception e) { Debug.LogException(e); code = 2; }
            EditorApplication.Exit(code);
        }

        public static void BuildDemo()
        {
            int code = 0;
            try { HapticLensDemoBuilder.BuildDemoScene(); }
            catch (Exception e) { Debug.LogException(e); code = 2; }
            EditorApplication.Exit(code);
        }

        [Serializable] class Roi { public int x, y, w, h; }
        [Serializable] class Meta { public int size; public int frames; public float fs; public Roi roi; }

        [MenuItem("HapticLens/Diagnostics/Run GPU Benchmark", priority = 200)]
        public static void BenchmarkMenu()
        {
            Benchmark(64, PyramidType.HalfOctave, 60f);
            Benchmark(128, PyramidType.HalfOctave, 60f);
            Benchmark(128, PyramidType.FullOctave, 60f);
        }

        public static void Parity()
        {
            int code = 0;
            try
            {
                string dir = Arg("-parityDir");
                bool refUnwrap = Arg("-refUnwrap") == "1";
                if (!string.IsNullOrEmpty(dir)) RunParity(dir, refUnwrap);
                Benchmark(64, PyramidType.HalfOctave, 60f);
                Benchmark(128, PyramidType.HalfOctave, 60f);
                Benchmark(128, PyramidType.FullOctave, 60f);
                Benchmark(256, PyramidType.FullOctave, 60f);
            }
            catch (Exception e) { Debug.LogException(e); code = 2; }
            EditorApplication.Exit(code);
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        static ComputeShader Load(string n) =>
            AssetDatabase.LoadAssetAtPath<ComputeShader>($"Assets/HapticLens/Runtime/Resources/{n}.compute");

        static void RunParity(string dir, bool refUnwrap)
        {
            var meta = JsonUtility.FromJson<Meta>(File.ReadAllText(Path.Combine(dir, "meta.json")));
            int n = meta.size, nn = n * n;
            byte[] bytes = File.ReadAllBytes(Path.Combine(dir, "frames.f32"));
            var all = new float[meta.frames * nn];
            Buffer.BlockCopy(bytes, 0, all, 0, Math.Min(bytes.Length, all.Length * 4));

            var settings = new AnalysisSettings
            {
                resolution = (AnalysisResolution)n,
                pyramid = PyramidType.HalfOctave,
                algorithm = MotionAlgorithm.AccelerationPhase,
                analysisRateHz = meta.fs,
                motionFreqHz = 4f,
                phaseBoundPerc = 0.1f,
                includeFinestLevelQuirk = true,
                referencePhaseUnwrap = refUnwrap,
                amplitudeMask = 0f, // reference behaviour
            };
            using (var gpu = new HapticLensMotionGPU(Load("HapticLensFFT"), Load("HapticLensMotion"), settings))
            {
                Debug.Log($"[HapticLens parity] {n}x{n}, {gpu.Pyramid.NumLevels} levels, kernel {gpu.KernelLength}, refUnwrap={refUnwrap}");
                var roi = new RectInt(meta.roi.x, meta.roi.y, meta.roi.w, meta.roi.h);
                var frame = new float[nn];
                var field = new Vector2[nn];
                var output = new float[meta.frames * nn * 2];
                var stats = new float[16];
                var cmd = new CommandBuffer { name = "parity" };
                for (int f = 0; f < meta.frames; f++)
                {
                    Array.Copy(all, f * nn, frame, 0, nn);
                    gpu.UploadLuma(frame);
                    cmd.Clear();
                    gpu.EnqueueAnalysis(cmd, roi, 0f, false, 1f);
                    Graphics.ExecuteCommandBuffer(cmd);
                    gpu.FieldBuffer.GetData(field);
                    gpu.StatsBuffer.GetData(stats);
                    for (int i = 0; i < nn; i++)
                    {
                        output[(f * nn + i) * 2] = field[i].x;
                        output[(f * nn + i) * 2 + 1] = field[i].y;
                    }
                    if (f % 12 == 0)
                        Debug.Log($"[HapticLens parity] frame {f}: max|f| {stats[1]:0.###} mean|f| {stats[0] / nn:0.###} roi mean {(stats[3] > 0 ? stats[4] / stats[3] : 0):0.###}");
                }
                cmd.Release();
                var outBytes = new byte[output.Length * 4];
                Buffer.BlockCopy(output, 0, outBytes, 0, outBytes.Length);
                string name = refUnwrap ? "unity_field_refunwrap.f32" : "unity_field.f32";
                File.WriteAllBytes(Path.Combine(dir, name), outBytes);
                Debug.Log($"[HapticLens parity] wrote {Path.Combine(dir, name)}");
            }
        }

        /// <summary>
        /// GPU time per analysis frame (including a synchronous readback, so this is an upper bound; the runtime
        /// uses an asynchronous readback). Runs on the editor GPU.
        /// </summary>
        static void Benchmark(int n, PyramidType pyramid, float rate)
        {
            var settings = new AnalysisSettings
            {
                resolution = (AnalysisResolution)n,
                pyramid = pyramid,
                algorithm = MotionAlgorithm.AccelerationPhase,
                analysisRateHz = rate,
            };
            using (var gpu = new HapticLensMotionGPU(Load("HapticLensFFT"), Load("HapticLensMotion"), settings))
            {
                var rng = new System.Random(1);
                var frame = new float[n * n];
                var stats = new float[16];
                var cmd = new CommandBuffer { name = "bench" };
                var roi = new RectInt(n / 4, n / 4, n / 2, n / 2);
                const int warmup = 20, runs = 200;
                var sw = new Stopwatch();
                for (int f = 0; f < warmup + runs; f++)
                {
                    for (int i = 0; i < frame.Length; i++) frame[i] = (float)rng.NextDouble();
                    if (f == warmup) sw.Start();
                    gpu.UploadLuma(frame);
                    cmd.Clear();
                    gpu.EnqueueAnalysis(cmd, roi, 0f, false, 1f);
                    Graphics.ExecuteCommandBuffer(cmd);
                    gpu.StatsBuffer.GetData(stats);
                }
                sw.Stop();
                cmd.Release();
                Debug.Log($"[HapticLens bench] {SystemInfo.graphicsDeviceName} | {n}x{n} {pyramid} ({gpu.Pyramid.NumBands} bands, kernel {gpu.KernelLength}): " +
                          $"{sw.Elapsed.TotalMilliseconds / runs:0.00} ms/frame incl. sync readback, GPU memory {gpu.GpuBytes / (1024.0 * 1024.0):0.0} MB");
            }
        }
    }
}
