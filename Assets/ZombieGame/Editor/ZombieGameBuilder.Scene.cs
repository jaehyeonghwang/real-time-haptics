using System.Collections.Generic;
using System.Linq;
using HapticLens;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZombieGame.EditorTools
{
    public static partial class ZombieGameBuilder
    {
        static void BuildScene()
        {
            _glove = null; _quad = null; _shells = null;
            _lamps.Clear(); _halos.Clear();

            Night();
            var world = Empty("Graveyard", null);
            var scenery = world.gameObject.AddComponent<ZScenery>();
            World(world, scenery, out var graves, out var pumpkins);
            var panels = Fence(world);
            Fireflies(world);
            Mist(world);

            var root = Empty("Zombie Game", null);
            var rig = Player(root, scenery, out var guns);
            var haptics = Vibration(root, rig, guns);
            Effects(root);
            Music(root);

            var game = root.gameObject.AddComponent<ZGame>();
            game.lib = _lib; game.rig = rig; game.guns = guns; game.haptics = haptics;
            game.graves = graves; game.panels = panels; game.pumpkins = pumpkins; game.obstacles = _obstacles.ToArray();
            game.board = Board(root, rig);
            game.hud = Hud(root, rig, game);

            foreach (var (parent, at, size, color) in _halos)
            {
                var h = Part("Halo", parent != null ? parent : world, Quad(), at, null, _additive, false).AddComponent<ZHalo>();
                h.size = size; h.color = color;
            }
            scenery.lamps = _lamps.ToArray();
        }

        // ---- light ------------------------------------------------------------------------------------------------------------------------------

        static void Night()
        {
            RenderSettings.skybox = _sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.38f, 0.36f, 0.66f);
            RenderSettings.ambientEquatorColor = new Color(0.36f, 0.29f, 0.52f);
            RenderSettings.ambientGroundColor = new Color(0.19f, 0.17f, 0.33f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.reflectionIntensity = 0f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.026f;
            RenderSettings.fogColor = new Color(0.27f, 0.19f, 0.46f);
            var moon = Empty("Moon light", null).gameObject.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.transform.rotation = Quaternion.LookRotation(-(Quaternion.Euler(-43f, -52f, 0f) * Vector3.forward));
            moon.color = new Color(0.66f, 0.72f, 1f);
            moon.intensity = 1.08f;
            moon.shadows = LightShadows.Soft;
            moon.shadowStrength = 0.72f;
            moon.shadowBias = 0.03f; moon.shadowNormalBias = 0.35f;
            RenderSettings.sun = moon;
        }

        static ParticleSystem Drift(string name, Transform root, float rate, Vector3 at, Vector3 box, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main;
            m.loop = true; m.prewarm = true; m.playOnAwake = true; m.maxParticles = max; m.startSpeed = 0f;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            var e = ps.emission; e.rateOverTime = rate;
            var s = ps.shape; s.shapeType = ParticleSystemShapeType.Box; s.position = at; s.scale = box;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = _additive;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; r.maxParticleSize = 6f;
            r.alignment = ParticleSystemRenderSpace.Facing;
            return ps;
        }

        static Gradient Fade(params (float t, float a)[] keys)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, keys.Select(k => new GradientAlphaKey(k.a, k.t)).ToArray());
            return g;
        }

        static void Fireflies(Transform root)
        {
            var ps = Drift("Fireflies", root, 13f, new Vector3(0f, 1.0f, 0f), new Vector3(26f, 1.7f, 26f), 110);
            var m = ps.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(4f, 8f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
            m.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.90f, 0.42f), new Color(0.60f, 1f, 0.55f));
            var n = ps.noise; n.enabled = true; n.strength = 0.34f; n.frequency = 0.32f; n.scrollSpeed = 0.12f; n.quality = ParticleSystemNoiseQuality.Low;
            var c = ps.colorOverLifetime; c.enabled = true;
            c.color = Fade((0f, 0f), (0.15f, 1f), (0.35f, 0.15f), (0.5f, 1f), (0.68f, 0.2f), (0.85f, 0.9f), (1f, 0f));
        }

        static void Mist(Transform root)
        {
            var ps = Drift("Mist", root, 1.2f, new Vector3(0f, 0.22f, 0f), new Vector3(25f, 0.1f, 25f), 20);
            var m = ps.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(11f, 16f);
            m.startSize = new ParticleSystem.MinMaxCurve(5f, 8.5f);
            m.startColor = new Color(0.42f, 0.38f, 0.80f, 0.13f);
            var v = ps.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.World;
            v.x = new ParticleSystem.MinMaxCurve(-0.12f, 0.12f); v.y = new ParticleSystem.MinMaxCurve(0f, 0f); v.z = new ParticleSystem.MinMaxCurve(-0.12f, 0.12f);
            var c = ps.colorOverLifetime; c.enabled = true;
            c.color = Fade((0f, 0f), (0.3f, 1f), (0.7f, 1f), (1f, 0f));
            ps.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
        }

        // ---- the player -----------------------------------------------------------------------------------------------------------------------------

        static ZRig Player(Transform root, ZScenery scenery, out ZGuns guns)
        {
            var xr = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(RigPrefab));
            xr.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var all = xr.GetComponentsInChildren<Transform>(true);
            Transform Find(string n) => all.FirstOrDefault(t => t.name == n);

            // of the rig only the head, the hands and their vibration are used: no walking, no rays, no controller models
            Transform left = Find("Left Controller"), right = Find("Right Controller"), offset = Find("Camera Offset");
            Find("Locomotion").gameObject.SetActive(false);
            foreach (Transform t in offset) if (t != left && t != right && t.GetComponent<Camera>() == null) t.gameObject.SetActive(false);
            foreach (var hand in new[] { left, right }) foreach (Transform t in hand) t.gameObject.SetActive(false);
            var unused = new HashSet<string> { "ControllerInputActionManager", "XRInteractionGroup", "XRGazeAssistance", "XRInputModalityManager" };
            foreach (var b in xr.GetComponentsInChildren<Behaviour>(true)) if (b != null && unused.Contains(b.GetType().Name)) b.enabled = false;
            foreach (var c in xr.GetComponentsInChildren<CharacterController>(true)) c.enabled = false; // it would stop the shots

            var cam = xr.GetComponentInChildren<Camera>(true);
            cam.nearClipPlane = 0.05f; cam.farClipPlane = 130f; cam.fieldOfView = 72f; cam.allowHDR = false;
            cam.transform.position = new Vector3(0f, 1.42f, 0f);

            var rig = root.gameObject.AddComponent<ZRig>();
            rig.origin = xr.transform; rig.head = cam; rig.leftHand = left; rig.rightHand = right;

            rig.gunAnchor = Empty("Gun hand", cam.transform, new Vector3(0.17f, -0.20f, 0.44f));
            guns = rig.gunAnchor.gameObject.AddComponent<ZGuns>();
            guns.rig = rig;
            guns.pistol = Pistol(rig.gunAnchor);
            guns.machineGun = MachineGun(rig.gunAnchor);
            guns.machineGun.gameObject.SetActive(true);

            var aim = Empty("Aim", root);
            var dot = Part("Dot", aim, Reticle(), new Vector3(0f, 1f, 8f), null, _over, false);
            guns.dot = dot.transform; guns.dotRenderer = dot.GetComponent<Renderer>();
            var beam = Empty("Beam", aim).gameObject.AddComponent<LineRenderer>();
            beam.sharedMaterial = _additive;
            beam.positionCount = 2;
            beam.SetPositions(new[] { new Vector3(0.17f, 1.3f, 0.7f), new Vector3(0.17f, 1.3f, 2f) });
            beam.startWidth = beam.endWidth = 0.014f;
            beam.startColor = new Color(1f, 0.42f, 0.55f, 0.75f); beam.endColor = new Color(1f, 0.42f, 0.55f, 0f);
            beam.shadowCastingMode = ShadowCastingMode.Off; beam.receiveShadows = false;
            guns.beam = beam;

            rig.lampAnchor = Empty("Lamp hand", cam.transform, new Vector3(-0.30f, -0.18f, 0.50f));
            HandLamp(rig.lampAnchor, scenery);
            return rig;
        }

        static ZHaptics Vibration(Transform root, ZRig rig, ZGuns guns)
        {
            const string shaders = "Assets/HapticLens/Runtime/Resources/";
            var go = Empty("Vibration", root).gameObject;
            var player = go.AddComponent<XRIHapticPlayerOutput>();
            player.leftPlayer = rig.leftHand.GetComponent<UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics.HapticImpulsePlayer>();
            player.rightPlayer = rig.rightHand.GetComponent<UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics.HapticImpulsePlayer>();
            var h = go.AddComponent<ZHaptics>();
            h.rig = rig; h.guns = guns;
            h.fftShader = Load<ComputeShader>(shaders + "HapticLensFFT.compute");
            h.motionShader = Load<ComputeShader>(shaders + "HapticLensMotion.compute");
            h.lensShader = _lib.lens; h.palette = _lib.palette;
            h.outputs = new List<HapticOutputBase> { player };
            return h;
        }

        static void Effects(Transform root)
        {
            var fx = Empty("Effects", root).gameObject.AddComponent<ZFx>();
            fx.lib = _lib;
            fx.ground = Empty("Ground plane", fx.transform);
        }

        static void Music(Transform root)
        {
            var a = Empty("Sounds", root).gameObject.AddComponent<ZAudio>();
            a.lib = _lib;
            AudioSource Loop(string file, float volume)
            {
                var s = Empty(file, a.transform).gameObject.AddComponent<AudioSource>();
                s.clip = Load<AudioClip>(Own + file + ".ogg");
                s.loop = true; s.playOnAwake = true; s.spatialBlend = 0f; s.volume = volume; s.priority = 0;
                return s;
            }
            a.music = Loop("waltz", 0f);
            a.night = Loop("night", 0.30f);
        }

        // ---- the board and the display ----------------------------------------------------------------------------------------------------------------

        static ZBoard Board(Transform root, ZRig rig)
        {
            var t = Empty("Board", root, new Vector3(0f, 0f, 3.3f));
            var b = t.gameObject.AddComponent<ZBoard>();
            b.rig = rig;
            var rng = new System.Random(5);
            float N(float a) => a * ((float)rng.NextDouble() * 2f - 1f);
            var wood = new MeshBuf();
            for (int i = 0; i < 4; i++)
                wood.Box(new Vector3(N(0.03f), 0.93f + i * 0.375f, N(0.006f)), new Vector3(2.86f + N(0.08f), 0.382f, 0.055f), 0.020f, Cell.Wood, Quaternion.Euler(0f, 0f, N(0.22f)), Jitter(new Color(0.86f, 0.80f, 0.86f), rng, 0.08f), 0.25f, 0.8f);
            foreach (float x in new[] { -1.22f, 1.22f })
            {
                wood.Box(new Vector3(x, 0.95f, 0.075f), new Vector3(0.13f, 2.5f, 0.10f), 0.022f, Cell.Brown, Quaternion.Euler(0f, 0f, N(1f)));
                for (int i = 0; i < 4; i++) for (int s = -1; s <= 1; s += 2) wood.Cylinder(new Vector3(x + N(0.01f), 0.93f + i * 0.375f + s * 0.10f, -0.024f), 0.018f, 0.012f, 0.010f, 6, Cell.Grey, Quaternion.Euler(-90f, 0f, 0f));
                Prop(x < 0f ? "pumpkin-carved" : "pumpkin-tall-carved", t, new Vector3(x, 2.19f, 0.06f), 180f + (x < 0f ? 14f : -14f), 0.95f, false, _toy);
                Halo(t, new Vector3(x, 2.36f, -0.05f), 0.95f, new Color(1f, 0.62f, 0.26f, 0.36f));
            }
            Part("Wood", t, Keep(wood, "Board"));
            foreach (var r in t.GetComponentsInChildren<Renderer>()) GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0); // it moves

            b.title = Text("Title", t, new Vector3(0f, 2.02f, -0.045f), 0.30f, new Vector2(2.6f, 0.4f), "꼬마 좀비 묘지", TextAlignmentOptions.Center, _text, new Color(1f, 0.93f, 0.70f));
            b.body = Text("Body", t, new Vector3(0f, 1.47f, -0.045f), 0.094f, new Vector2(2.6f, 0.8f), "", TextAlignmentOptions.Center, _textThin, new Color(1f, 0.98f, 0.94f));
            b.body.lineSpacing = 12f;
            b.hint = Text("Hint", t, new Vector3(0f, 0.93f, -0.045f), 0.135f, new Vector2(2.6f, 0.3f), "방아쇠를 당기면 시작!", TextAlignmentOptions.Center, _text, new Color(0.72f, 1f, 0.72f));
            return b;
        }

        static ZHud Hud(Transform root, ZRig rig, ZGame game)
        {
            var h = root.gameObject.AddComponent<ZHud>();
            h.game = game; h.rig = rig;
            var shelf = h.shelf = Empty("Shelf", root, new Vector3(0f, 0.8f, 0.95f));
            shelf.localRotation = Quaternion.Euler(33f, 0f, 0f);
            Part("Plank", shelf, Keep(new MeshBuf()
                .Box(new Vector3(0f, 0f, 0.016f), new Vector3(0.62f, 0.158f, 0.022f), 0.009f, Cell.Plain, null, new Color(0.25f, 0.19f, 0.40f), 0.25f, 0.8f)
                .Box(new Vector3(0f, -0.084f, 0.012f), new Vector3(0.64f, 0.018f, 0.034f), 0.006f, Cell.Brown)
                .Box(new Vector3(0f, 0.084f, 0.012f), new Vector3(0.64f, 0.018f, 0.034f), 0.006f, Cell.Brown), "Shelf"));
            h.hearts = new Transform[5];
            for (int i = 0; i < 5; i++)
            {
                h.hearts[i] = Empty("Heart " + (i + 1), shelf, new Vector3(-0.262f + i * 0.059f, 0.034f, -0.006f));
                Part("Mesh", h.hearts[i], _lib.heart, default, null, _shiny, false).transform.localScale = new Vector3(0.054f, 0.054f, 0.05f);
            }
            h.scoreText = Text("Score", shelf, new Vector3(0.140f, 0.033f, -0.004f), 0.058f, new Vector2(0.30f, 0.07f), "0", TextAlignmentOptions.Right, _text, new Color(1f, 0.90f, 0.52f));
            h.waveText = Text("Round", shelf, new Vector3(-0.140f, -0.038f, -0.004f), 0.031f, new Vector2(0.30f, 0.05f), "라운드 1/6", TextAlignmentOptions.Left, _textThin);
            h.leftText = Text("Left", shelf, new Vector3(0.140f, -0.038f, -0.004f), 0.031f, new Vector2(0.30f, 0.05f), "준비", TextAlignmentOptions.Right, _textThin);

            h.words = Text("Words", root, new Vector3(0f, 2.2f, 5.2f), 0.62f, new Vector2(9f, 2f), "라운드 1", TextAlignmentOptions.Center, _text, new Color(1f, 0.95f, 0.78f));

            var arrow = Keep(new MeshBuf().Prism(new List<Vector2> { new Vector2(0.062f, 0f), new Vector2(0f, 0.062f), new Vector2(0f, 0.026f), new Vector2(-0.052f, 0.026f), new Vector2(-0.052f, -0.026f), new Vector2(0f, -0.026f), new Vector2(0f, -0.062f) }, 0.012f, Cell.Coral), "Arrow");
            Transform Arrow(string name, float side)
            {
                var a = Empty(name, rig.head.transform, new Vector3(side * 0.66f, 0.03f, 1f));
                Part("Mesh", a, arrow, default, Quaternion.Euler(0f, 0f, side < 0f ? 180f : 0f), _shiny, false);
                a.gameObject.SetActive(false);
                return a;
            }
            h.arrowLeft = Arrow("Arrow left", -1f);
            h.arrowRight = Arrow("Arrow right", 1f);
            h.vignette = Part("Vignette", rig.head.transform, Vignette(), new Vector3(0f, 0f, 0.5f), null, _over, false).GetComponent<Renderer>();
            h.vignette.enabled = false;
            return h;
        }

        /// <summary>Aiming ring with a dot in the middle, both with a dark edge, one wide.</summary>
        static Mesh Reticle()
        {
            const int n = 28;
            var v = new List<Vector3>(); var c = new List<Color>(); var uv = new List<Vector2>(); var t = new List<int>();
            void Ring(float r0, float r1, Color color)
            {
                int k = v.Count;
                for (int i = 0; i <= n; i++)
                {
                    float w = 2f * Mathf.PI * i / n;
                    foreach (float r in new[] { r0, r1 }) { v.Add(new Vector3(Mathf.Cos(w), Mathf.Sin(w)) * r); c.Add(color); uv.Add(Vector2.one * 0.5f); }
                    if (i < n) t.AddRange(new[] { k + 2 * i, k + 2 * i + 1, k + 2 * i + 3, k + 2 * i, k + 2 * i + 3, k + 2 * i + 2 });
                }
            }
            var edge = new Color(0.10f, 0.05f, 0.20f, 0.70f);
            Ring(0.29f, 0.50f, edge); Ring(0f, 0.125f, edge);
            Ring(0.335f, 0.455f, Color.white); Ring(0f, 0.08f, Color.white);
            var m = new Mesh { name = "Reticle" };
            m.SetVertices(v); m.SetColors(c); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return Keep(m);
        }

        /// <summary>A ring around the view, clear in the middle.</summary>
        static Mesh Vignette()
        {
            const int n = 48;
            float[] r = { 0.22f, 0.36f, 0.60f, 1.7f }, a = { 0f, 0.30f, 0.85f, 1f };
            var v = new List<Vector3>(); var c = new List<Color>(); var uv = new List<Vector2>(); var t = new List<int>();
            for (int k = 0; k < r.Length; k++)
                for (int i = 0; i < n; i++)
                {
                    float w = 2f * Mathf.PI * i / n;
                    v.Add(new Vector3(Mathf.Cos(w), Mathf.Sin(w)) * r[k]); c.Add(new Color(1f, 1f, 1f, a[k])); uv.Add(Vector2.one * 0.5f);
                    if (k == 0) continue;
                    int j = (i + 1) % n, p = (k - 1) * n, q = k * n;
                    t.AddRange(new[] { p + i, q + i, q + j, p + i, q + j, p + j });
                }
            var m = new Mesh { name = "Vignette" };
            m.SetVertices(v); m.SetColors(c); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return Keep(m);
        }
    }
}
