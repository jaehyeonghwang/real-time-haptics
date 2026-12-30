using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ZombieGame.EditorTools
{
    /// <summary>
    /// Checks of the zombie game without a headset: pictures, the size of the phase motion of every thing, a game played by
    /// a bot. Batch mode with graphics, the project closed, without -quit:
    /// <c>Unity.exe -batchmode -force-d3d11 -projectPath . -executeMethod ZombieGame.EditorTools.ZombieGameCheck.Shots</c>
    /// (or <c>.Measure</c>, <c>.Bot</c>; <c>-zombieBuild</c> builds the scene first). Results go to Library/ZombieGame.
    /// </summary>
    [InitializeOnLoad]
    public static class ZombieGameCheck
    {
        const string Key = "ZombieGame.Check", OutDir = "Library/ZombieGame";

        static ZombieGameCheck()
        {
            if (Application.isBatchMode) EditorApplication.playModeStateChanged += StateChanged;
        }

        public static void Shots() => Run(1);
        public static void Measure() => Run(2);
        public static void Bot() => Run(3);

        /// <summary>A lens that saw nothing at first must still feel what comes into its picture later.</summary>
        public static void Black()
        {
            var cs = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensMotion.compute");
            var fft = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensFFT.compute");
            var a = new HapticLens.AnalysisSettings { resolution = HapticLens.AnalysisResolution.R64, motionFreqHz = 8f, accelKernel = HapticLens.AccelKernel.SecondDifference };
            foreach (float grain in new[] { 0f, 1f / 255f, 2f / 255f })
            {
                var gpu = new HapticLens.HapticLensMotionGPU(fft, cs, a);
                var x = new HapticLens.MotionSignalExtractor();
                var stats = new float[HapticLens.MotionStats.FloatCount];
                var cmd = new UnityEngine.Rendering.CommandBuffer();
                var line = new StringBuilder();
                for (int f = 0; f < 16; f++)
                {
                    // black for 6 frames, then a ball comes in from below and speeds up
                    var luma = new float[64 * 64];
                    float y = -20f + (f < 6 ? 0f : (f - 5) * (f - 5) * 0.55f + 9f);
                    for (int i = 0; i < luma.Length; i++)
                    {
                        int px = i % 64, py = i / 64;
                        float d = Mathf.Sqrt((px - 30f) * (px - 30f) + (py - y) * (py - y));
                        luma[i] = Mathf.Max(Mathf.Clamp01(11f - d) * 0.7f, grain * ((px * 73 + py * 151 + px * py * 7) % 11 < 5 ? 1f : 0f));
                    }
                    gpu.UploadLuma(luma);
                    cmd.Clear();
                    gpu.EnqueueAnalysis(cmd, new RectInt(0, 0, 64, 64), 0f, false, 1f);
                    Graphics.ExecuteCommandBuffer(cmd);
                    gpu.StatsBuffer.GetData(stats);
                    x.Process(HapticLens.MotionStats.FromArray(stats, gpu.PixelCount), new HapticLens.ExtractionSettings(), f / 72.0, out _, 1f);
                    line.Append(x.LastRaw.ToString("0.0000", Inv)).Append(' ');
                }
                Debug.Log($"[ZombieGame] BLACK grain {(grain * 255f).ToString("0", Inv)}/255: {line}");
                gpu.Dispose(); cmd.Release();
            }
            EditorApplication.Exit(0);
        }

        static void Run(int what)
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
            if (Environment.GetCommandLineArgs().Contains("-zombieBuild")) ZombieGameBuilder.Build();
            EditorSceneManager.OpenScene(ZombieGameBuilder.ScenePath);
            SessionState.SetInt(Key, what);
            EditorApplication.EnterPlaymode();
        }

        static void StateChanged(PlayModeStateChange state)
        {
            int run = SessionState.GetInt(Key, 0);
            if (run == 0) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                var g = UnityEngine.Object.FindAnyObjectByType<ZGame>();
                if (g == null) { EditorApplication.Exit(1); return; }
                Directory.CreateDirectory(OutDir);
                Time.captureFramerate = 72;
                UnityEngine.Random.InitState(7);
                g.StartCoroutine(Guard(run == 1 ? Pictures(g) : run == 2 ? Motions(g) : Play(g)));
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseInt(Key);
                EditorApplication.Exit(run > 0 ? 0 : 1);
            }
        }

        static IEnumerator Guard(IEnumerator steps)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(steps);
            while (stack.Count > 0)
            {
                object now = null;
                bool pushed = false;
                try
                {
                    var top = stack.Peek();
                    if (!top.MoveNext()) { stack.Pop(); continue; }
                    now = top.Current;
                    if (now is IEnumerator inner) { stack.Push(inner); pushed = true; }
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    SessionState.SetInt(Key, -1);
                    break;
                }
                if (!pushed) yield return now;
            }
            EditorApplication.ExitPlaymode();
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Seconds(float s) { float until = Time.time + s; while (Time.time < until) yield return null; }
        static IEnumerator Until(Func<bool> done, float limit, string what)
        {
            float until = Time.time + limit;
            while (!done()) { if (Time.time > until) { Debug.LogError("[ZombieGame] Check: waited too long for " + what); yield break; } yield return null; }
        }

        // ---- pictures ---------------------------------------------------------------------------------------------------------------------------

        static void Snap(Camera cam, string name, float fov, int w = 1600, int h = 1000)
        {
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
            var target = cam.targetTexture;
            float f = cam.fieldOfView;
            cam.targetTexture = rt; cam.fieldOfView = fov;
            cam.Render();
            cam.targetTexture = target; cam.fieldOfView = f;
            var old = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
            RenderTexture.active = old;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes($"{OutDir}/{name}.png", t.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(t);
        }

        static Camera Outside(Camera like)
        {
            var c = new GameObject("Outside camera").AddComponent<Camera>();
            c.CopyFrom(like);
            c.enabled = false;
            c.farClipPlane = 200f;
            return c;
        }

        static void SnapFrom(Camera cam, Vector3 at, Vector3 look, string name, float fov, int w = 1600, int h = 1000)
        {
            cam.transform.SetPositionAndRotation(at, Quaternion.LookRotation(look - at));
            Snap(cam, name, fov, w, h);
        }

        /// <summary>The pictures of all lenses side by side, enlarged.</summary>
        static void Lenses(ZHaptics h, string name)
        {
            const int k = 5;
            int n = h.Views[0].image.width, count = h.Views.Count;
            var all = new Texture2D(count * n * k, n * k, TextureFormat.RGB24, false);
            var one = new Texture2D(n, n, TextureFormat.RGB24, false);
            var old = RenderTexture.active;
            for (int i = 0; i < count; i++)
            {
                RenderTexture.active = h.Views[i].image;
                one.ReadPixels(new Rect(0, 0, n, n), 0, 0); one.Apply();
                var p = one.GetPixels32();
                bool used = h.Views[i].source != null;
                for (int y = 0; y < n * k; y++) for (int x = 0; x < n * k; x++) all.SetPixel(i * n * k + x, y, used ? p[(y / k) * n + x / k] : new Color32(30, 30, 30, 255));
            }
            RenderTexture.active = old;
            all.Apply();
            File.WriteAllBytes($"{OutDir}/{name}.png", all.EncodeToPNG());
        }

        static IEnumerator Pictures(ZGame g)
        {
            foreach (var f in Directory.GetFiles(OutDir, "*.png")) File.Delete(f);
            var rig = g.rig;
            var head = rig.head;
            var outside = Outside(head);
            rig.scripted = true;
            rig.scriptedLook = new Vector3(0f, 1.45f, 3.3f);
            yield return Seconds(2.5f);
            Snap(head, "01_title", 72f);
            SnapFrom(outside, new Vector3(-17f, 12f, -21f), new Vector3(0f, -0.5f, 1.5f), "02_island", 52f);
            SnapFrom(outside, new Vector3(1.4f, 2.6f, -3.2f), new Vector3(0f, 0.7f, 2f), "03_over_shoulder", 68f);

            g.staged = true; g.immortal = true;
            rig.scriptedLook = new Vector3(0f, 0.95f, 6f);
            rig.scriptedFire = true; yield return null; rig.scriptedFire = false;
            yield return Seconds(1.2f);
            Snap(head, "04_round_1", 78f);
            yield return Until(() => g.Now == ZGame.Phase.Wave, 6f, "the first round");
            // zombies of all kinds from the graves in front
            g.SpawnAt(ZombieKind.Normal, 2, 1f); g.SpawnAt(ZombieKind.Kid, 3, 1f); g.SpawnAt(ZombieKind.Normal, 4, 1f);
            yield return Seconds(0.75f);
            Snap(head, "05_rising", 60f);
            yield return Seconds(0.8f);
            g.SpawnAt(ZombieKind.Pumpkin, 1, 1f); g.SpawnAt(ZombieKind.Big, 0, 1f); g.SpawnAt(ZombieKind.Normal, 5, 1f);
            yield return Seconds(3.2f);
            Snap(head, "06_fight_front", 78f);
            SnapFrom(outside, new Vector3(2.6f, 1.1f, 3.2f), new Vector3(0.2f, 0.62f, 5.2f), "07_faces", 50f);
            rig.scriptedLook = new Vector3(0f, 0.55f, 3f);
            yield return Until(() => g.Zombies.Any(z => z.Now == ZZombie.State.AtFence), 14f, "a zombie at the fence");
            yield return Seconds(1.0f);
            Snap(head, "08_at_the_fence", 78f);
            Lenses(g.haptics, "09_lenses_fence");

            // pistol: head shot on the nearest one
            ZZombie Nearest() => g.Zombies.Where(z => z.Alive).OrderBy(z => z.DistanceToPlayer).FirstOrDefault();
            var target = Nearest();
            for (int i = 0; i < 4 && target != null && target.Alive; i++)
            {
                rig.scriptedAim = target.head.position + Vector3.up * 0.2f;
                rig.scriptedLook = target.head.position;
                yield return Frames(3);
                rig.scriptedAim = target.head.position + Vector3.up * 0.2f;
                rig.scriptedFire = true; yield return null;
                if (i == 0) { yield return null; Snap(head, "10_pistol_shot", 78f); Lenses(g.haptics, "11_lenses_shot"); }
                rig.scriptedFire = false;
                yield return Seconds(0.2f);
            }
            yield return Seconds(0.1f);
            Snap(head, "12_beaten", 78f);
            yield return Seconds(0.35f);
            Snap(head, "13_ghost", 78f);

            // machine gun
            rig.scriptedSwitch = true;
            target = Nearest();
            if (target != null) { rig.scriptedLook = target.torso.position; rig.scriptedAim = target.torso.position; }
            yield return Seconds(0.5f);
            Snap(head, "14_machine_gun", 78f);
            rig.scriptedFire = true;
            yield return Seconds(0.36f);
            Snap(head, "15_machine_gun_fire", 78f);
            rig.scriptedFire = false;
            yield return Seconds(0.3f);

            // a pumpkin with zombies around it
            foreach (var z in g.Zombies.ToArray()) z.Remove();
            for (int i = 1; i < 5; i++) g.SpawnAt(i == 2 ? ZombieKind.Kid : ZombieKind.Normal, i, 1f);
            yield return Seconds(4.2f);
            var p = g.pumpkins.OrderBy(q => (q.transform.position - new Vector3(0f, 0f, 5.5f)).sqrMagnitude).First();
            rig.scriptedLook = p.transform.position + Vector3.up * 0.4f; rig.scriptedAim = p.transform.position + Vector3.up * 0.25f;
            yield return Seconds(0.3f);
            Snap(head, "16_pumpkin", 60f);
            rig.scriptedFire = true; yield return Frames(2); rig.scriptedFire = false;
            yield return Seconds(0.31f);
            Snap(head, "17_blast", 78f);
            yield return Seconds(0.12f);
            Snap(head, "18_blast_later", 78f);

            // around: the other directions
            foreach (var z in g.Zombies.ToArray()) z.Remove();
            rig.scriptedAim = null;
            foreach (var (n, look) in new[] { ("19_left", new Vector3(-6f, 0.9f, 0f)), ("20_right", new Vector3(6f, 0.9f, 0f)), ("21_back", new Vector3(0f, 0.9f, -6f)) })
            {
                rig.scriptedLook = look;
                yield return Seconds(0.8f);
                Snap(head, n, 78f);
            }
            // gun close up
            rig.scriptedLook = new Vector3(0f, 0.95f, 6f);
            yield return Seconds(0.4f);
            Transform gun = g.guns.transform;
            SnapFrom(outside, gun.position - gun.right * 0.62f + gun.up * 0.22f + gun.forward * 0.12f, gun.position + gun.forward * 0.12f, "22_machine_gun_side", 38f);
            rig.scriptedSwitch = true;
            yield return Seconds(0.6f);
            SnapFrom(outside, gun.position - gun.right * 0.42f + gun.up * 0.15f + gun.forward * 0.05f, gun.position + gun.forward * 0.05f, "23_pistol_side", 38f);
            SnapFrom(outside, gun.position + gun.right * 0.35f + gun.up * 0.22f - gun.forward * 0.30f, gun.position + gun.forward * 0.04f, "24_pistol_back", 40f);
            Transform lamp = rig.lampAnchor;
            SnapFrom(outside, lamp.position + new Vector3(0.35f, 0.12f, -0.55f), lamp.position + Vector3.down * 0.1f, "25_lamp", 40f);

            // a round is over, the end
            g.staged = false; // the queue is empty of zombies that matter: beat what comes
            yield return Seconds(0.2f);
            Debug.Log("[ZombieGame] Check: pictures done");
        }

        // ---- motion of every thing --------------------------------------------------------------------------------------------------------------

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Records the raw motion of one source while something happens; prints peak, 95th percentile and mean.</summary>
        sealed class Probe
        {
            readonly ZHaptics _h;
            readonly StringBuilder _csv;
            public Probe(ZHaptics h, StringBuilder csv) { _h = h; _csv = csv; }

            public IEnumerator Watch(string what, ZHapticSource s, float seconds, Action each = null)
            {
                var raw = new List<float>();
                float until = Time.time + seconds;
                int missed = 0;
                while (Time.time < until)
                {
                    each?.Invoke();
                    yield return null; // what is read now was made at the end of the frame before (batch mode has no WaitForEndOfFrame)
                    var v = _h.Views.FirstOrDefault(q => q.source == s);
                    if (v == null || v.raw <= 0f && raw.Count == 0) { missed++; continue; }
                    raw.Add(v.raw);
                    _csv.AppendLine(string.Format(Inv, "{0},{1:0.0000},{2:0.0000},{3:0.000},{4:0.00}", what, Time.time, v.raw, v.level, v.seen));
                }
                raw.Sort();
                float P(float k) => raw.Count == 0 ? -1f : raw[Mathf.Clamp(Mathf.RoundToInt(k * (raw.Count - 1)), 0, raw.Count - 1)];
                Debug.Log(string.Format(Inv, "[ZombieGame] MOTION {0,-26} n {1,4}  missed {2,3}  mean {3:0.000}  p50 {4:0.000}  p90 {5:0.000}  p98 {6:0.000}  max {7:0.000}", what, raw.Count, missed, raw.Count > 0 ? raw.Average() : -1f, P(0.5f), P(0.9f), P(0.98f), P(1f)));
            }
        }

        static IEnumerator Motions(ZGame g)
        {
            var csv = new StringBuilder("what,time,raw,level,seen\n");
            var h = g.haptics;
            var probe = new Probe(h, csv);
            var rig = g.rig;
            rig.scripted = true; g.staged = g.immortal = true;
            rig.scriptedLook = new Vector3(0f, 0.9f, 5f);
            yield return Seconds(1f);
            rig.scriptedFire = true; yield return null; rig.scriptedFire = false;
            yield return Until(() => g.Now == ZGame.Phase.Wave, 6f, "the first round");
            h.mode = FeelMode.Everything;

            var args = Environment.GetCommandLineArgs();
            int o = Array.IndexOf(args, "-zombieOnly"); // "Big,pumpkin": only these
            string only = o >= 0 ? args[o + 1] : null;
            bool Wanted(string what) => only == null || only.Split(',').Contains(what);

            // guns, shooting into the sky
            rig.scriptedAim = new Vector3(0f, 7f, 12f);
            yield return Seconds(0.5f);
            if (Wanted("guns")) yield return Guns();
            foreach (ZombieKind kind in Enum.GetValues(typeof(ZombieKind))) if (Wanted(kind.ToString())) yield return Zombie(kind);
            if (Wanted("pumpkin")) yield return Pumpkin();
            File.WriteAllText(OutDir + "/motion.csv", csv.ToString());
            Debug.Log($"[ZombieGame] Check: motion done, {h.CostMs.ToString("0.00", Inv)} ms per frame");

            IEnumerator Guns()
            {
            yield return probe.Watch("pistol still", g.guns.pistol.source, 0.7f);
            int n = 0;
            yield return probe.Watch("pistol shots", g.guns.pistol.source, 2.5f, () => { rig.scriptedFire = n % 30 < 3; n++; });
            rig.scriptedFire = false; rig.scriptedReload = true;
            yield return probe.Watch("pistol reload", g.guns.pistol.source, 1.0f);
            rig.scriptedSwitch = true;
            yield return Seconds(0.1f);
            yield return probe.Watch("machine gun drawn", g.guns.machineGun.source, 0.5f);
            yield return probe.Watch("machine gun still", g.guns.machineGun.source, 0.7f);
            rig.scriptedFire = true;
            yield return probe.Watch("machine gun fire", g.guns.machineGun.source, 2.5f);
            rig.scriptedFire = false;
            yield return Seconds(0.3f);
            rig.scriptedReload = true;
            yield return probe.Watch("machine gun reload", g.guns.machineGun.source, 1.4f);
            }

            // zombies: walk, hits, blow against the fence, end
            IEnumerator Zombie(ZombieKind kind)
            {
                var z = g.SpawnAt(kind, 2, 1f);
                yield return probe.Watch(kind + " rising", z.source, 1.5f);
                yield return Until(() => z.Now == ZZombie.State.Walking, 3f, "walking");
                yield return probe.Watch(kind + " walking", z.source, 1.5f);
                int k = 0;
                if (kind != ZombieKind.Kid)
                {
                    yield return probe.Watch(kind + " hit (mg body)", z.source, 0.5f, () => { if (k++ == 2) z.Hit(1f, z.torso.position + new Vector3(0.1f, 0f, -0.1f), Vector3.forward, false); });
                    k = 0;
                    yield return probe.Watch(kind + " hit (pistol body)", z.source, 0.5f, () => { if (k++ == 2) z.Hit(2f, z.torso.position + new Vector3(-0.1f, 0f, -0.1f), Vector3.forward, false); });
                }
                yield return Until(() => z.Now == ZZombie.State.AtFence, 16f, "the fence");
                var panel = z.Panel;
                yield return probe.Watch(kind + " banging", z.source, 3f);
                yield return probe.Watch(kind + " bangs panel", panel.source, 4f);
                k = 0;
                yield return probe.Watch(kind + " beaten", z.source, 0.7f, () => { if (k++ == 2) z.Hit(99f, z.head.position + Vector3.up * 0.1f, Vector3.forward, true, true); });
                yield return Seconds(0.8f);
                foreach (var p in g.panels) p.Repair(false);
            }

            IEnumerator Pumpkin()
            {
            var pumpkin = g.pumpkins[0];
            yield return probe.Watch("pumpkin waiting", pumpkin.source, 0.8f);
            int m = 0;
            yield return probe.Watch("pumpkin hit", pumpkin.source, 1.1f, () => { if (m++ == 2) pumpkin.Hit(pumpkin.transform.position); });
            }
        }

        // ---- a bot plays ---------------------------------------------------------------------------------------------------------------------------

        static IEnumerator Play(ZGame g)
        {
            var rig = g.rig;
            var h = g.haptics;
            int errors = 0;
            string firstError = null;
            void Log(string s, string trace, LogType t)
            {
                if (t == LogType.Log || t == LogType.Warning || trace.Contains("UnityEditor.Search")) return; // the editor's own search index fails at the start
                errors++;
                firstError ??= s;
            }
            Application.logMessageReceived += Log;
            var args = Environment.GetCommandLineArgs();
            int from = Array.IndexOf(args, "-zombieRounds");
            int rounds = from >= 0 ? int.Parse(args[from + 1]) : g.waves.Count;
            bool lazy = args.Contains("-zombieLazy"); // does not shoot: the player must lose
            bool clumsy = args.Contains("-zombieClumsy"); // more like a person: needs time for a new target, trembles, shoots slower
            float errorTime = 0f;
            Quaternion error = Quaternion.identity;
            ZZombie before = null;
            float Bell() => (UnityEngine.Random.value + UnityEngine.Random.value + UnityEngine.Random.value - 1.5f) * 2f; // about -3..3 with a spread of 1
            rig.scripted = true;
            rig.head.enabled = false; // faster: only the lenses are drawn, the pictures at the end draw the view themselves
            yield return Seconds(0.6f);
            rig.scriptedFire = true; yield return null; rig.scriptedFire = false;

            Vector3 look = new Vector3(0f, 0.9f, 5f);
            float started = Time.time, pause = 0f, rowStart = Time.time;
            int unseenFelt = 0, unseenFrames = 0, seenActive = 0, seenFelt = 0, wave = -1, hurt = 0, pulls = 0, lastShots = 0, frames = 0, gunShotFrames = 0, gunSilent = 0;
            float maxLeft = 0f, maxRight = 0f;
            double cost = 0;
            g.Hurt += () => hurt++;
            bool fire = false, shot = false;
            while (Time.time - started < 900f)
            {
                if (g.Now == ZGame.Phase.Over || g.Now == ZGame.Phase.Won) break;
                if (g.WaveIndex >= rounds) break;
                if (g.WaveIndex != wave) { wave = g.WaveIndex; Debug.Log(string.Format(Inv, "[ZombieGame] BOT round {0} at {1:0} s, hearts {2}, hurt {5}, score {3}, machine gun rounds {4}", wave + 1, Time.time - started, g.Hearts, g.Score, g.guns.machineGun.Loaded + g.guns.machineGun.Reserve, hurt)); }
                float dt = Time.deltaTime;
                ZZombie target = null;
                float best = float.MaxValue;
                foreach (var z in g.Zombies)
                {
                    if (!z.Alive || z.Now == ZZombie.State.Rising) continue;
                    float c = z.DistanceToPlayer + 0.02f * Mathf.Abs(ZMath.Yaw(rig.head.transform.forward, z.transform.position)) - (z.Now == ZZombie.State.AtPlayer ? 3f : z.Threat ? 1.2f : 0f);
                    if (c < best) { best = c; target = z; }
                }
                Vector3 want = target != null ? target.torso.position + Vector3.up * 0.1f : new Vector3(0f, 0.9f, 5f);
                // the head and the hand turn at a human speed
                Vector3 eye = new Vector3(0f, rig.eyeHeight, 0f);
                look = eye + Vector3.RotateTowards((look - eye).normalized, (want - eye).normalized, (clumsy ? 110f : 170f) * Mathf.Deg2Rad * dt, 0f) * Mathf.Max(1f, (want - eye).magnitude);
                if (clumsy)
                {
                    if ((errorTime -= dt) < 0f) { errorTime = 0.28f; error = Quaternion.Euler(Bell() * 1.9f, Bell() * 1.9f, 0f); }
                    if (target != before) { before = target; pause = Mathf.Max(pause, 0.45f); }
                }
                rig.scriptedLook = look; rig.scriptedAim = eye + error * (look - eye);
                bool on = target != null && Vector3.Angle(look - eye, want - eye) < (clumsy ? 5f : 2.5f) && target.DistanceToPlayer < 9f;
                bool mg = g.guns.Current.kind == GunKind.MachineGun;
                if (!lazy)
                {
                    bool wantMg = g.guns.machineGun.Loaded + g.guns.machineGun.Reserve > 0 && target != null && (target.kind == ZombieKind.Big || target.kind == ZombieKind.Pumpkin || g.Zombies.Count > 5);
                    if (target != null && wantMg != mg && !fire) rig.scriptedSwitch = true;
                    pause -= dt;
                    if (mg) fire = on && (!clumsy || pause <= 0f);
                    else if (fire) fire = false;
                    else if (on && pause <= 0f) { fire = true; pause = clumsy ? 0.42f : 0.30f; pulls++; }
                    rig.scriptedFire = fire;
                }
                yield return null;

                frames++;
                cost += h.CostMs;
                maxLeft = Mathf.Max(maxLeft, h.LeftOut); maxRight = Mathf.Max(maxRight, h.RightOut);
                for (int i = 1; i < h.Views.Count; i++)
                {
                    var v = h.Views[i];
                    if (v.source == null) continue;
                    Vector3 p = v.source.Centre;
                    Vector3 vp = rig.head.WorldToViewportPoint(p);
                    bool far = vp.z < 0f || vp.x < -0.25f || vp.x > 1.25f || vp.y < -0.5f || vp.y > 1.5f;
                    if (far)
                    {
                        unseenFrames++;
                        if (v.seen <= 0f && (v.left > 0f || v.right > 0f)) unseenFelt++;
                    }
                    else if (v.seen > 0.99f && v.level > 0.2f) { seenActive++; if (v.left + v.right > 0f) seenFelt++; }
                }
                // the vibration of the frame with the shot is there one step later
                if (shot) { gunShotFrames++; if (h.GunLevel < 0.2f) gunSilent++; }
                shot = g.guns.Shots != lastShots;
                lastShots = g.guns.Shots;
            }
            rig.scriptedFire = false;
            Application.logMessageReceived -= Log;
            Debug.Log(string.Format(Inv, "[ZombieGame] BOT end: {0}, round {1}, {2:0} s, hearts {3}, hurt {4}, score {5}, beaten {6}, shots {7} (pistol pulls {8}), hits {9}, heads {10}", g.Now, g.WaveIndex + 1, Time.time - started, g.Hearts, hurt, g.Score, g.Kills, g.guns.Shots, pulls, g.guns.Hits, g.guns.Heads));
            Debug.Log(string.Format(Inv, "[ZombieGame] BOT vibration: {0} frames, unseen lens frames {1} of which felt {2}; seen and moving {3} of which felt {4}; frames with a shot {5}, silent {6}; max left {7:0.00} right {8:0.00}; {9:0.00} ms", frames, unseenFrames, unseenFelt, seenActive, seenFelt, gunShotFrames, gunSilent, maxLeft, maxRight, cost / Math.Max(1, frames)));
            Debug.Log($"[ZombieGame] BOT errors in the log: {errors} {firstError}");
            Snap(rig.head, lazy ? "31_lost" : "30_end", 78f);
            yield return Seconds(1.2f);
            rig.scriptedAim = null; rig.scriptedLook = new Vector3(0f, 1.45f, 3.3f);
            yield return Seconds(0.8f);
            Snap(rig.head, lazy ? "33_lost_board" : "32_end_board", 72f);
            // once more from the board
            if (g.Now == ZGame.Phase.Over || g.Now == ZGame.Phase.Won)
            {
                yield return Seconds(1f);
                rig.scriptedFire = true; yield return Frames(2); rig.scriptedFire = false;
                yield return Seconds(0.5f);
                Debug.Log($"[ZombieGame] BOT restart: {g.Now}, hearts {g.Hearts}, score {g.Score}, zombies {g.Zombies.Count}");
            }
            if (errors > 0) SessionState.SetInt(Key, -1);
        }
    }
}
