using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ZombieGame.EditorTools
{
    public static partial class ZombieGameBuilder
    {
        // The graveyard is a small island that floats in the night. The player stands in the middle, the front is +Z.
        const float Island = 17f, Ring = 1.55f;

        static Vector3 P(float degrees, float r, float y = 0f) => new Vector3(Mathf.Sin(degrees * Mathf.Deg2Rad) * r, y, Mathf.Cos(degrees * Mathf.Deg2Rad) * r);

        // where the zombies climb out: angle from the front, distance
        static readonly Vector2[] GraveSpots =
        {
            new Vector2(-46f, 7.6f), new Vector2(-27f, 9.6f), new Vector2(-12f, 7.7f), new Vector2(14f, 9.2f), new Vector2(30f, 7.5f), new Vector2(49f, 9.2f),
            new Vector2(-71f, 8.8f), new Vector2(-92f, 7.4f), new Vector2(-113f, 9.0f), new Vector2(72f, 7.5f), new Vector2(94f, 9.0f), new Vector2(116f, 7.7f),
            new Vector2(-141f, 8.2f), new Vector2(179f, 7.6f), new Vector2(143f, 8.7f),
        };

        // street lamps: angle from the front, distance
        static readonly Vector2[] LampSpots = { new Vector2(-20f, 5.1f), new Vector2(23f, 5.6f), new Vector2(-81f, 5.6f), new Vector2(84f, 5.9f), new Vector2(160f, 5.4f), new Vector2(-160f, 5.6f), new Vector2(-6.5f, 11.6f), new Vector2(6.5f, 11.6f) };
        static Quaternion LampTurn(Vector2 q) => Quaternion.LookRotation(-P(q.x, 1f)) * Quaternion.Euler(0f, q.x > 0f ? 35f : -35f, 0f);
        static Vector3 Bulb(Vector2 q) => P(q.x, q.y) + LampTurn(q) * new Vector3(0f, 1.90f, 0.47f);

        static readonly List<Vector3> _blocked = new List<Vector3>(); // x, z, radius of what is already there
        static readonly List<Vector3> _obstacles = new List<Vector3>();
        static System.Random _rng;
        static float R(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

        /// <summary>Is there room for a thing of this radius that is not in the way of a zombie?</summary>
        static bool Free(Vector3 p, float radius, float corridor = 0.55f)
        {
            float r = new Vector2(p.x, p.z).magnitude;
            if (r < Ring + 1.05f + radius) return false;
            if (Mathf.Abs(p.x) < 0.62f + radius && p.z > 0f && p.z < 12.6f) return false; // the path
            foreach (var g in GraveSpots)
            {
                Vector3 a = P(g.x, g.y), b = P(g.x, Ring), d = b - a;
                float k = Mathf.Clamp01(Vector3.Dot(p - a, d) / d.sqrMagnitude);
                if ((a + d * k - p).magnitude < radius + corridor) return false;
            }
            foreach (var o in _blocked) if (new Vector2(p.x - o.x, p.z - o.y).magnitude < radius + o.z) return false;
            return true;
        }

        static void Take(Vector3 p, float radius, bool obstacle = false)
        {
            _blocked.Add(new Vector3(p.x, p.z, radius));
            if (obstacle) _obstacles.Add(new Vector3(p.x, p.z, radius));
        }

        /// <summary>A model of the kit in the scene; <paramref name="wall"/> = hides what is behind it and stops shots.</summary>
        static GameObject Prop(string model, Transform parent, Vector3 at, float yaw, float scale, bool wall = false, Material mat = null, Vector3? tilt = null)
        {
            var src = Load<GameObject>(Grave + model + ".fbx");
            var go = new GameObject(model);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(tilt ?? Vector3.zero);
            go.transform.localScale = Vector3.one * scale;
            foreach (var f in src.GetComponentsInChildren<MeshFilter>(true))
            {
                var part = Part(f.name, go.transform, f.sharedMesh, src.transform.InverseTransformPoint(f.transform.position), Quaternion.Inverse(src.transform.rotation) * f.transform.rotation, mat != null ? mat : _world);
                GameObjectUtility.SetStaticEditorFlags(part, StaticEditorFlags.BatchingStatic);
                if (!wall) continue;
                var c = part.AddComponent<BoxCollider>();
                part.layer = ZLayers.Wall;
                c.center = f.sharedMesh.bounds.center;
                c.size = f.sharedMesh.bounds.size * 0.94f;
            }
            return go;
        }

        static void Halo(Transform parent, Vector3 at, float size, Color c) => _halos.Add((parent, at, size, c));

        static Light Lamp(Transform parent, Vector3 at, Color c, float range, float power)
        {
            var l = Empty("Light", parent).gameObject.AddComponent<Light>();
            l.transform.position = at;
            l.type = LightType.Point; l.color = c; l.range = range; l.intensity = power;
            l.renderMode = LightRenderMode.ForceVertex; l.shadows = LightShadows.None;
            _lamps.Add(l);
            return l;
        }

        // ---- islands ------------------------------------------------------------------------------------------------------------------------

        /// <summary>Round piece of land with a rocky underside.</summary>
        static MeshBuf Land(float radius, int sides, float step, int seed, float depth, System.Func<Vector3, Color> top)
        {
            var rng = new System.Random(seed);
            float N() => (float)rng.NextDouble() * 2f - 1f;
            float off = seed * 1.37f;
            float Edge(float a) => 1f + 0.055f * Mathf.Sin(a * 3f + off) + 0.035f * Mathf.Sin(a * 7f + off * 2f) + 0.02f * Mathf.Sin(a * 13f + off);
            var rings = new List<Vector3[]>();
            var radii = new List<float>();
            for (float r = 0f; r < radius - step * 0.4f; r += step) radii.Add(r);
            radii.Add(radius);
            foreach (float r in radii)
            {
                var p = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float a = 2f * Mathf.PI * (i + (r > 0f ? 0.32f * N() : 0f)) / sides, k = r / radius;
                    float rr = r * Mathf.Lerp(1f, Edge(a), k * k * k) + (r > 0f && r < radius ? 0.22f * step * N() : 0f);
                    float y = r < 2.6f ? 0f : 0.035f * N() * Mathf.Clamp01((r - 2.6f) / 2f);
                    if (k > 0.94f) y -= 0.10f * radius / Island;
                    p[i] = new Vector3(Mathf.Sin(a) * rr, y, Mathf.Cos(a) * rr);
                }
                rings.Add(p);
            }
            var m = new MeshBuf();
            Vector2 white = Cell.Plain.At(0.5f);
            void Band(Vector3[] a, Vector3[] b, System.Func<Vector3, Color> color, Vector3 inside)
            {
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    foreach (var t in (i & 1) == 0 ? new[] { new[] { a[i], b[i], b[j] }, new[] { a[i], b[j], a[j] } } : new[] { new[] { a[i], b[i], a[j] }, new[] { a[j], b[i], b[j] } })
                        m.Poly(t, inside == Vector3.zero ? (t[0] + t[1] + t[2]) / 3f + Vector3.down : inside, _ => white, color((t[0] + t[1] + t[2]) / 3f));
                }
            }
            for (int k = 0; k + 1 < rings.Count; k++) Band(rings[k], rings[k + 1], top, Vector3.zero);

            // the underside: soil, then rock that runs to a point
            (float r, float y)[] down = { (1.0f, -0.05f), (1.015f, -0.09f), (0.93f, -0.20f), (0.86f, -0.27f), (0.66f, -0.42f), (0.42f, -0.62f), (0.20f, -0.84f), (0.03f, -1f) };
            var last = rings[rings.Count - 1];
            Color[] layer = { new Color(0.33f, 0.50f, 0.44f), new Color(0.44f, 0.33f, 0.40f), new Color(0.38f, 0.29f, 0.40f), new Color(0.36f, 0.31f, 0.47f), new Color(0.32f, 0.28f, 0.46f), new Color(0.29f, 0.25f, 0.44f), new Color(0.26f, 0.23f, 0.42f), new Color(0.24f, 0.21f, 0.40f) };
            for (int k = 0; k < down.Length; k++)
            {
                var p = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float a = 2f * Mathf.PI * (i + 0.25f * N()) / sides;
                    float rr = radius * Edge(a) * down[k].r * (1f + (k > 1 ? 0.07f * N() : 0f));
                    p[i] = new Vector3(Mathf.Sin(a) * rr, down[k].y * depth * (1f + (k > 2 ? 0.10f * N() : 0f)), Mathf.Cos(a) * rr);
                }
                Color c = layer[k];
                Band(last, p, _ => Jitter(c, rng, 0.05f), new Vector3(0f, -depth * 0.45f, 0f));
                last = p;
            }
            return m;
        }

        static Color Jitter(Color c, System.Random rng, float amount)
        {
            float k = 1f + amount * ((float)rng.NextDouble() * 2f - 1f);
            return new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k));
        }

        static Color GroundColour(Vector3 p)
        {
            Color grassA = new Color(0.30f, 0.50f, 0.42f), grassB = new Color(0.40f, 0.62f, 0.44f), soil = new Color(0.50f, 0.39f, 0.43f), path = new Color(0.56f, 0.49f, 0.55f);
            float n = Mathf.PerlinNoise(p.x * 0.31f + 40f, p.z * 0.31f + 17f), n2 = Mathf.PerlinNoise(p.x * 0.9f + 5f, p.z * 0.9f + 70f);
            Color c = Color.Lerp(grassA, grassB, Mathf.Clamp01(n * 1.3f - 0.15f));
            float r = new Vector2(p.x, p.z).magnitude, s = 0f;
            foreach (var g in GraveSpots) s = Mathf.Max(s, 1f - Mathf.InverseLerp(0.7f, 1.7f, (P(g.x, g.y) - p).magnitude));
            s = Mathf.Max(s, 0.75f * (1f - Mathf.InverseLerp(2.1f, 3.4f, r)));
            c = Color.Lerp(c, soil, Mathf.Clamp01(s * (0.7f + 0.6f * n2)));
            if (p.z > 1.5f && p.z < 12.4f) c = Color.Lerp(c, path, 1f - Mathf.InverseLerp(0.55f, 1.05f, Mathf.Abs(p.x + 0.18f * Mathf.Sin(p.z * 0.9f))));
            c = Jitter(c, _rng, 0.045f);
            // the light of the lamps on the ground is painted: a big mesh takes only four lamps
            float lit = 0f;
            foreach (var q in LampSpots) { float d = (ZMath.Flat(Bulb(q)) - p).magnitude; lit = Mathf.Max(lit, 1f - Mathf.InverseLerp(0.3f, 3.4f, d)); }
            lit *= lit;
            return new Color(Mathf.Min(1f, c.r * (1f + 0.95f * lit)), Mathf.Min(1f, c.g * (1f + 0.45f * lit)), c.b * (1f - 0.05f * lit));
        }

        // ---- plants ---------------------------------------------------------------------------------------------------------------------------

        static void Tuft(MeshBuf m, Vector3 at, float h, Color c)
        {
            Vector2 w = Cell.Plain.At(0.5f);
            int blades = 3 + _rng.Next(2);
            for (int i = 0; i < blades; i++)
            {
                float a = 360f * i / blades + R(-30f, 30f), lean = R(0.18f, 0.5f), hh = h * R(0.7f, 1.15f), wd = h * 0.13f;
                Vector3 d = P(a, 1f), s = Vector3.Cross(Vector3.up, d) * wd, b = at + d * h * 0.09f, tip = at + d * lean * hh + Vector3.up * hh, back = b - d * wd * 0.9f;
                Color32 dark = Color.Lerp(c, new Color(0.14f, 0.26f, 0.30f), 0.45f), light = Color.Lerp(c, new Color(0.75f, 0.95f, 0.65f), 0.25f);
                foreach (var t in new[] { (b + s, b - s), (b - s, back), (back, b + s) })
                {
                    int k = m.v.Count;
                    m.Poly(new[] { t.Item1, t.Item2, tip }, (b + back) * 0.5f + Vector3.up * hh * 0.3f, _ => w, dark);
                    for (int q = k; q < m.v.Count; q++) { if (m.v[q].y > at.y + hh * 0.5f) m.c[q] = light; m.n[q] = (m.n[q] * 0.5f + Vector3.up).normalized; }
                }
            }
        }

        static void Flower(MeshBuf m, Vector3 at, float h, Color c)
        {
            Vector2 w = Cell.Plain.At(0.5f);
            m.Cylinder(at, 0.006f, 0.005f, h, 3, Cell.Plain, Quaternion.Euler(R(-10f, 10f), 0f, R(-10f, 10f)), new Color(0.30f, 0.55f, 0.36f));
            Vector3 top = at + Vector3.up * h;
            float r = h * 0.26f, turn = R(0f, 72f);
            for (int i = 0; i < 5; i++)
            {
                Vector3 a = P(turn + i * 72f - 27f, r, r * 0.32f), b = P(turn + i * 72f + 27f, r, r * 0.32f), tip = P(turn + i * 72f, r * 1.25f, r * 0.22f);
                m.Poly(new[] { top, top + a, top + tip, top + b }, top + Vector3.down, _ => w, c);
            }
            m.Ball(top + Vector3.up * r * 0.2f, Vector3.one * r * 0.36f, 0, Cell.Plain, 0f, 0, new Color(1f, 0.83f, 0.36f));
        }

        static void Mushroom(MeshBuf m, Vector3 at, float h, Cell cap)
        {
            var q = Quaternion.Euler(R(-9f, 9f), R(0f, 360f), R(-9f, 9f));
            m.Lathe(at, new[] { new Vector2(h * 0.17f, 0f), new Vector2(h * 0.11f, h * 0.35f), new Vector2(h * 0.10f, h * 0.75f) }, 5, Cell.Glove, q);
            m.Lathe(at + q * Vector3.up * h * 0.62f, new[] { new Vector2(h * 0.10f, h * 0.02f), new Vector2(h * 0.40f, 0f), new Vector2(h * 0.38f, h * 0.10f), new Vector2(h * 0.22f, h * 0.28f), new Vector2(0f, h * 0.36f) }, 7, cap, q);
        }

        // ---- the graveyard ------------------------------------------------------------------------------------------------------------------------

        static void World(Transform root, ZScenery scenery, out Transform[] graves, out ZPumpkin[] pumpkins)
        {
            _rng = new System.Random(20);
            _blocked.Clear(); _obstacles.Clear();
            var props = Empty("Props", root);

            var land = Part("Island", root, Keep(Land(Island, 72, 0.62f, 3, 11f, GroundColour), "Island"), default, null, _world, false);
            GameObjectUtility.SetStaticEditorFlags(land, StaticEditorFlags.BatchingStatic);

            // graves with their stones
            string[] stones = { "gravestone-round", "gravestone-decorative", "gravestone-cross", "gravestone-roof", "gravestone-bevel", "gravestone-wide", "gravestone-broken", "gravestone-cross-large" };
            graves = new Transform[GraveSpots.Length];
            for (int i = 0; i < GraveSpots.Length; i++)
            {
                float a = GraveSpots[i].x, r = GraveSpots[i].y;
                var g = Empty("Grave " + (i + 1), props, P(a, r));
                g.localRotation = Quaternion.LookRotation(-P(a, 1f));
                graves[i] = g;
                Prop("grave", g, new Vector3(0f, -0.045f, 0f), R(-7f, 7f), 1.32f);
                if (i % 3 == 0) Prop("grave-border", g, Vector3.zero, 0f, 1.36f);
                Prop(stones[(i * 5 + 2) % stones.Length], g, new Vector3(R(-0.05f, 0.05f), 0f, -1.12f), R(-9f, 9f), 1.45f, true, null, new Vector3(R(-7f, 3f), 0f, R(-6f, 6f)));
                Vector3 stone = P(a, r + 1.12f);
                Take(stone, 0.62f);
                if (i % 2 == 0)
                {
                    float side = _rng.Next(2) == 0 ? -1f : 1f;
                    Prop(i % 4 == 0 ? "candle-multiple" : "candle", g, new Vector3(side * 0.62f, 0f, -0.80f), R(0f, 360f), 1.15f);
                    Halo(g, new Vector3(side * 0.62f, 0.28f, -0.80f), 0.42f, new Color(1f, 0.66f, 0.28f, 0.42f));
                }
            }

            // the path to the big crypt
            var flags = new MeshBuf();
            for (float z = 2.25f; z < 12.1f; z += 0.46f)
                for (int s = -1; s <= 1; s += 2)
                {
                    float x = 0.18f * Mathf.Sin(z * 0.9f) * -1f + s * 0.27f + R(-0.05f, 0.05f), w = R(0.38f, 0.50f), d = R(0.32f, 0.40f);
                    flags.Box(new Vector3(x, 0.004f, z + R(-0.07f, 0.07f)), new Vector3(w, 0.06f, d), 0.024f, Cell.Plain, Quaternion.Euler(R(-2f, 2f), R(-13f, 13f), R(-2f, 2f)), Jitter(new Color(0.60f, 0.58f, 0.72f), _rng, 0.09f));
                }
            var fl = Part("Path", root, Keep(flags, "Path"), default, null, _world, false);
            GameObjectUtility.SetStaticEditorFlags(fl, StaticEditorFlags.BatchingStatic);

            // crypts
            void Crypt(string kind, float a, float r, float s, bool door)
            {
                var c = Empty(kind, props, P(a, r));
                c.localRotation = Quaternion.LookRotation(-P(a, 1f));
                Prop(kind, c, Vector3.zero, 0f, s, true);
                Prop(kind + "-roof", c, Vector3.up * s, 0f, s, true);
                float depth = kind == "crypt-large" ? 1.2f : 0.7f;
                if (door) Prop(kind == "crypt-large" ? "crypt-large-door" : "crypt-door", c, new Vector3(0f, 0f, (depth - 0.06f) * s), 0f, s);
                else Halo(c, new Vector3(0f, 0.55f * s, (depth - 0.35f) * s), 1.5f * s, new Color(0.45f, 1f, 0.62f, 0.38f));
                Take(P(a, r), depth * s + 0.3f);
            }
            Crypt("crypt-large", 0f, 14.1f, 1.75f, false);
            Crypt("crypt-small", -57f, 13.6f, 1.55f, true);
            Crypt("crypt-small", 62f, 13.9f, 1.55f, true);
            Crypt("crypt-small", 160f, 13.4f, 1.6f, false);
            Lamp(root, P(0f, 11.4f, 1.0f), new Color(0.45f, 1f, 0.6f), 4.5f, 1.5f);

            // street lamps
            foreach (var q in LampSpots)
            {
                Vector3 at = P(q.x, q.y), bulb = Bulb(q);
                Prop("lightpost-single", props, at, LampTurn(q).eulerAngles.y, 1.72f);
                Halo(null, bulb, 1.5f, new Color(1f, 0.76f, 0.38f, 0.60f));
                if (q.y < 8f) Lamp(root, bulb + Vector3.down * 0.35f, new Color(1f, 0.68f, 0.38f), 6.2f, 1.9f);
                Pool(root, new Vector3(bulb.x, 0.055f, bulb.z), 3.6f, new Color(1f, 0.62f, 0.30f, 0.30f));
                Take(at, 0.35f, true);
            }

            // pumpkin bombs
            var bombs = new List<ZPumpkin>();
            foreach (var q in new[] { new Vector2(-37f, 5.4f), new Vector2(5f, 6.0f), new Vector2(39f, 5.6f), new Vector2(-59f, 6.6f), new Vector2(60f, 6.5f), new Vector2(-102f, 5.6f), new Vector2(105f, 5.7f), new Vector2(166f, 5.8f), new Vector2(-153f, 6.4f) })
            {
                bombs.Add(Bomb(root, P(q.x, q.y)));
                Take(P(q.x, q.y), 0.42f, true);
            }
            pumpkins = bombs.ToArray();

            // the rim: iron fence with gaps, then trees
            int n = 62;
            for (int i = 0; i < n; i++)
            {
                float a = 360f * i / n + 2.9f, r = 15.35f;
                Vector3 at = P(a, r);
                if (Mathf.Abs(Mathf.DeltaAngle(a, 0f)) < 10f || _rng.NextDouble() < 0.12) continue;
                bool near = false;
                foreach (var o in _blocked) if (new Vector2(at.x - o.x, at.z - o.y).magnitude < o.z + 0.25f) near = true;
                if (near) continue;
                string kind = i % 4 == 0 ? "iron-fence-border-column" : _rng.NextDouble() < 0.14 ? "iron-fence-damaged" : "iron-fence-border";
                var seg = Empty("Fence " + i, props, at);
                seg.localRotation = Quaternion.LookRotation(-P(a, 1f));
                Prop(kind, seg, new Vector3(0f, -0.06f, 0.325f * 1.5f), 0f, 1.5f);
            }
            string[] trees = { "pine", "pine", "pine-crooked", "pine-fall", "pine", "pine-fall-crooked" };
            for (int i = 0, tries = 0; i < 30 && tries < 900; tries++)
            {
                float a = R(-180f, 180f), r = R(12.3f, 16.3f);
                Vector3 at = P(a, r);
                if (Mathf.Abs(Mathf.DeltaAngle(a, 0f)) < 17f || !Free(at, 0.95f)) continue;
                Prop(trees[i % trees.Length], props, at, R(0f, 360f), R(1.25f, 2.05f), false, null, new Vector3(R(-3f, 3f), 0f, R(-3f, 3f)));
                Take(at, 0.95f, true);
                i++;
            }

            // smaller things, out of the way of the zombies
            (string name, float radius, float scale, int count, float from, float to, bool wall)[] small =
            {
                ("rocks", 0.72f, 1.1f, 6, 5.5f, 15f, true), ("rocks-tall", 0.68f, 1.2f, 5, 7f, 15.5f, true), ("trunk", 0.42f, 1.2f, 3, 5f, 13f, true), ("trunk-long", 0.6f, 1.1f, 2, 7f, 14f, false),
                ("bench", 0.6f, 1.35f, 3, 5f, 11f, false), ("coffin", 0.65f, 1.3f, 2, 6f, 13f, false), ("coffin-old", 0.65f, 1.3f, 2, 6f, 13f, false), ("hay-bale", 0.45f, 1.2f, 3, 5f, 12f, true),
                ("hay-bale-bundled", 0.45f, 1.2f, 2, 5f, 12f, true), ("pumpkin", 0.32f, 1.35f, 9, 3.6f, 14f, false), ("pumpkin-tall", 0.30f, 1.35f, 6, 3.6f, 14f, false), ("cross-wood", 0.35f, 1.15f, 4, 6f, 14f, false),
                ("cross", 0.42f, 1.25f, 3, 8f, 14f, true), ("urn-round", 0.24f, 1.4f, 4, 4.5f, 12f, false), ("shovel-dirt", 0.42f, 1.3f, 3, 5f, 12f, false), ("debris", 0.40f, 1.3f, 4, 5f, 13f, false),
                ("debris-wood", 0.36f, 1.3f, 4, 5f, 13f, false), ("gravestone-round", 0.36f, 1.35f, 5, 9.5f, 14.5f, true), ("gravestone-bevel", 0.36f, 1.35f, 4, 9.5f, 14.5f, true), ("gravestone-decorative", 0.36f, 1.35f, 4, 9.5f, 14.5f, true),
                ("pillar-obelisk", 0.35f, 1.7f, 3, 9.5f, 14f, true), ("gravestone-debris", 0.42f, 1.35f, 3, 7f, 14f, false), ("stone-wall-damaged", 0.75f, 1.4f, 2, 9f, 14f, true),
            };
            foreach (var s in small)
                for (int i = 0, tries = 0; i < s.count && tries < 500; tries++)
                {
                    Vector3 at = P(R(-180f, 180f), R(s.from, s.to));
                    if (!Free(at, s.radius)) continue;
                    float yaw = s.name.StartsWith("gravestone") || s.name == "bench" || s.name.StartsWith("pillar") ? Quaternion.LookRotation(-at).eulerAngles.y + R(-16f, 16f) : R(0f, 360f);
                    Prop(s.name, props, at, yaw, s.scale * R(0.9f, 1.12f), s.wall, null, new Vector3(R(-3f, 3f), 0f, R(-3f, 3f)));
                    Take(at, s.radius, true);
                    i++;
                }

            // grass, flowers, mushrooms: a few clumps, many copies
            var grass = new Mesh[5];
            for (int k = 0; k < grass.Length; k++)
            {
                var m = new MeshBuf();
                for (int j = 0; j < 7; j++)
                    Tuft(m, new Vector3(R(-0.5f, 0.5f), -0.02f, R(-0.5f, 0.5f)), R(0.12f, 0.25f), Color.Lerp(new Color(0.30f, 0.58f, 0.44f), new Color(0.50f, 0.76f, 0.46f), R(0f, 1f)));
                grass[k] = Keep(m, "Grass " + (k + 1));
            }
            for (int i = 0, tries = 0; i < 170 && tries < 5000; tries++)
            {
                float r = Mathf.Sqrt(R(0f, 1f)) * 16f;
                Vector3 at = P(R(-180f, 180f), r);
                if (r < 2.9f || (Mathf.Abs(at.x) < 1.1f && at.z > 0f && at.z < 12.4f)) continue;
                float clump = Mathf.PerlinNoise(at.x * 0.45f + 9f, at.z * 0.45f + 3f);
                if (clump < 0.36f) continue;
                Grow("Grass", root, grass[i % grass.Length], at, R(0.75f, 1.15f) * (0.75f + 0.6f * clump), false);
                i++;
            }
            Color[] petals = { new Color(1f, 0.97f, 0.95f), new Color(1f, 0.72f, 0.86f), new Color(0.72f, 0.80f, 1f), new Color(1f, 0.88f, 0.55f), new Color(0.86f, 0.72f, 1f) };
            var flowers = new Mesh[petals.Length];
            for (int k = 0; k < flowers.Length; k++)
            {
                var m = new MeshBuf();
                for (int j = 0; j < 5; j++) Flower(m, new Vector3(R(-0.36f, 0.36f), -0.01f, R(-0.36f, 0.36f)), R(0.13f, 0.24f), petals[k]);
                flowers[k] = Keep(m, "Flowers " + (k + 1));
            }
            for (int i = 0; i < 34; i++)
            {
                Vector3 at = i < GraveSpots.Length ? P(GraveSpots[i].x + R(-6f, 6f), GraveSpots[i].y + R(0.5f, 1.2f)) : P(R(-180f, 180f), R(3.3f, 14.5f));
                if (at.magnitude < 3f || (Mathf.Abs(at.x) < 1.0f && at.z > 0f && at.z < 12.4f)) continue;
                Grow("Flowers", root, flowers[i % flowers.Length], at, R(0.9f, 1.25f), false);
            }
            var caps = new Mesh[3];
            Cell[] cap = { Cell.AquaSkin, Cell.Coral, Cell.Pink };
            for (int k = 0; k < caps.Length; k++)
            {
                var m = new MeshBuf();
                for (int j = 0; j < 4; j++) Mushroom(m, new Vector3(R(-0.2f, 0.2f), -0.01f, R(-0.2f, 0.2f)), R(0.10f, 0.27f), cap[k]);
                caps[k] = Keep(m, "Mushrooms " + (k + 1));
            }
            for (int i = 0, tries = 0; i < 18 && tries < 500; tries++)
            {
                Vector3 at = P(R(-180f, 180f), R(3.2f, 14.5f));
                if (!Free(at, 0.25f, 0.4f)) continue;
                Grow("Mushrooms", root, caps[i % 3], at, R(0.85f, 1.2f), true);
                if (i % 3 == 0) Halo(null, at + Vector3.up * 0.14f, 0.6f, new Color(0.40f, 0.95f, 1f, 0.24f));
                i++;
            }

            // small islands around
            var floats = new List<Transform>();
            var land3 = new Mesh[3];
            for (int k = 0; k < 3; k++) land3[k] = Keep(Land(3f, 18, 0.8f, 40 + k, 3.8f, p => Jitter(new Color(0.36f, 0.58f, 0.46f), _rng, 0.06f)), "Small island " + (k + 1));
            (float a, float r, float y, float size, int kind)[] isles = { (-34f, 27f, 1.5f, 3.2f, 0), (27f, 30f, 4.5f, 2.6f, 1), (74f, 26f, -1.5f, 3.0f, 2), (-86f, 29f, 3f, 3.4f, 1), (130f, 27f, 2f, 2.8f, 0), (-140f, 28f, -1f, 3.0f, 2), (-10f, 40f, 9f, 3.4f, 1), (52f, 42f, 10f, 3f, 0), (176f, 33f, 5f, 3f, 1) };
            for (int i = 0; i < isles.Length; i++)
            {
                var q = isles[i];
                var t = Empty("Small island " + (i + 1), root, P(q.a, q.r, q.y));
                Part("Land", t, land3[i % 3], default, Quaternion.Euler(0f, R(0f, 360f), 0f), _world, false).transform.localScale = Vector3.one * (q.size / 3f);
                Prop("pine", t, new Vector3(-q.size * 0.35f, 0f, q.size * 0.2f), R(0f, 360f), R(1.2f, 1.7f));
                Prop(q.kind == 1 ? "pine-fall" : "pine-crooked", t, new Vector3(q.size * 0.4f, 0f, q.size * 0.35f), R(0f, 360f), R(1f, 1.4f));
                if (q.kind == 0) { Prop("crypt-small", t, Vector3.zero, Quaternion.LookRotation(-P(q.a, 1f)).eulerAngles.y, 0.9f); Prop("crypt-small-roof", t, Vector3.up * 0.9f, Quaternion.LookRotation(-P(q.a, 1f)).eulerAngles.y, 0.9f); }
                if (q.kind == 1) { Prop("lightpost-single", t, new Vector3(0f, 0f, -q.size * 0.45f), Quaternion.LookRotation(-P(q.a, 1f)).eulerAngles.y, 1.5f); Halo(t, new Vector3(0f, 1.45f, -q.size * 0.45f), 2.2f, new Color(1f, 0.7f, 0.35f, 0.6f)); }
                if (q.kind == 2) { Prop("pumpkin-carved", t, new Vector3(0f, 0f, -q.size * 0.2f), Quaternion.LookRotation(-P(q.a, 1f)).eulerAngles.y, 3.2f); Halo(t, new Vector3(0f, 0.5f, -q.size * 0.2f), 2.2f, new Color(1f, 0.6f, 0.25f, 0.4f)); }
                foreach (var r in t.GetComponentsInChildren<Renderer>()) { GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
                floats.Add(t);
            }
            scenery.floating = floats.ToArray();

            // toy clouds, most of them below the island
            var puffs = new Mesh[3];
            for (int k = 0; k < 3; k++)
            {
                var m = new MeshBuf();
                int n2 = 6 + k;
                for (int j = 0; j < n2; j++)
                {
                    float mid = (n2 - 1) * 0.5f, x = (j - mid) * 0.62f + R(-0.12f, 0.12f), big = (1.15f - 0.17f * Mathf.Abs(j - mid)) * R(0.8f, 1.12f);
                    m.Ball(new Vector3(x, big * 0.42f + R(0f, 0.12f), R(-0.4f, 0.4f)), new Vector3(big * 0.92f, big * 0.74f, big * 0.88f), 1, Cell.Cloud, 0.04f, k * 10 + j);
                }
                puffs[k] = Keep(m, "Cloud " + (k + 1));
            }
            scenery.clouds = Empty("Clouds", root);
            for (int i = 0; i < 26; i++)
            {
                bool low = i < 19;
                Vector3 at = P(360f * i / (low ? 19f : 7f) + R(-9f, 9f), low ? R(21f, 38f) : R(48f, 62f), low ? R(-10f, -5.5f) : R(10f, 21f));
                Part("Cloud", scenery.clouds, puffs[i % 3], at, Quaternion.LookRotation(-new Vector3(at.x, 0f, at.z)), _cloud, false).transform.localScale = Vector3.one * (low ? R(2f, 3.6f) : R(2.4f, 3.8f));
            }
        }

        static void Grow(string name, Transform root, Mesh mesh, Vector3 at, float scale, bool shadows)
        {
            var g = Part(name, root, mesh, at, Quaternion.Euler(0f, R(0f, 360f), 0f), _world, shadows);
            g.transform.localScale = Vector3.one * scale;
            GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
        }

        /// <summary>Warm light on the ground.</summary>
        static void Pool(Transform root, Vector3 at, float size, Color c)
        {
            var q = Part("Light pool", root, Quad(), at, Quaternion.Euler(90f, 0f, 0f), _additive, false);
            q.transform.localScale = Vector3.one * size;
            var h = q.AddComponent<ZTint>();
            h.color = c;
        }

        static Mesh _quad;
        static Mesh Quad()
        {
            if (_quad != null) return _quad;
            var m = new Mesh { name = "Quad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f) };
            m.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            m.RecalculateBounds();
            return _quad = Keep(m);
        }

        static ZPumpkin Bomb(Transform root, Vector3 at)
        {
            var t = Empty("Pumpkin bomb", root, at);
            t.localRotation = Quaternion.LookRotation(-at) * Quaternion.Euler(0f, R(-14f, 14f), 0f);
            var body = Part("Body", t, Model(Grave + "pumpkin-carved.fbx"), default, null, _toy);
            var holder = Empty("Swell", t);
            body.transform.SetParent(holder, false);
            body.transform.localScale = Vector3.one * 1.5f;
            var p = t.gameObject.AddComponent<ZPumpkin>();
            p.body = holder;
            var g = new GameObject("Box") { layer = ZLayers.Body };
            g.transform.SetParent(t, false);
            var b = g.AddComponent<BoxCollider>();
            b.isTrigger = true; b.center = new Vector3(0f, 0.22f, 0f); b.size = new Vector3(0.58f, 0.46f, 0.58f);
            g.AddComponent<ZHitBox>().pumpkin = p;
            p.box = b;
            var s = t.gameObject.AddComponent<ZHapticSource>();
            s.frame = t; s.centre = new Vector3(0f, 0.36f, 0f); s.towardsCamera = new Vector3(0f, 0.25f, 1f); s.radius = 0.75f;
            var parts = new List<MeshFilter> { body.GetComponent<MeshFilter>() };
            // the shell in pieces for the blast: five below, five above, the stem
            var chunks = new List<Transform>();
            var shell = Shells();
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < 5; i++)
                {
                    var q = Quaternion.Euler(0f, i * 72f + row * 36f, 0f);
                    chunks.Add(Part("Shell " + (chunks.Count + 1), t, shell[row].m, q * shell[row].at, q, _toy).transform);
                }
            chunks.Add(Part("Stem", t, shell[2].m, shell[2].at, null, _toy).transform);
            foreach (var c in chunks) parts.Add(c.GetComponent<MeshFilter>());
            p.chunks = chunks.ToArray();
            p.fire = Empty("Fire", t, new Vector3(0f, 0.36f, 0f));
            parts.Add(Part("Outside", p.fire, shell[3].m, default, null, _toy, false).GetComponent<MeshFilter>());
            parts.Add(Part("Inside", p.fire, shell[4].m, default, null, _toy, false).GetComponent<MeshFilter>());
            s.parts = parts.ToArray();
            s.fullScale = PumpkinScale; s.floor = 0.12f; s.gain = 2f; // far away, but the biggest bang of the game
            p.source = s;
            Halo(holder, new Vector3(0f, 0.26f, 0.14f), 0.85f, new Color(1f, 0.58f, 0.22f, 0.34f));
            return p;
        }

        static (Mesh m, Vector3 at)[] _shells;

        /// <summary>A piece of the lower half of a pumpkin's shell, one of the upper half, the stem (each around its own middle), the two parts of the fire.</summary>
        static (Mesh m, Vector3 at)[] Shells()
        {
            if (_shells != null && _shells[0].m != null) return _shells;
            (Mesh, Vector3) Piece(string name, float span, params Vector2[] rings)
            {
                const float thick = 0.055f;
                const int cols = 2;
                Vector3 Out(int i, int k) => P(Mathf.Lerp(-span, span, i / (float)cols), rings[k].x * (i == 1 ? 1.05f : 1f), rings[k].y);
                Vector3 In(int i, int k) { Vector3 o = Out(i, k), m = new Vector3(0f, 0.22f, 0f); return o - (o - m).normalized * thick; }
                int rows = rings.Length - 1;
                Vector3 mid = Vector3.zero;
                for (int i = 0; i <= cols; i++) for (int k = 0; k <= rows; k++) mid += (Out(i, k) + In(i, k)) / (2f * (cols + 1) * (rows + 1));
                var b = new MeshBuf();
                Vector2 Skin(Vector3 p) => Cell.Orange.At(Mathf.Lerp(0.85f, 0.15f, Mathf.InverseLerp(0f, 0.42f, p.y)));
                Vector2 Glow(Vector3 p) => Cell.Yellow.At(0.3f);
                Vector2 Flesh(Vector3 p) => Cell.Cream.At(0.55f);
                for (int i = 0; i < cols; i++)
                    for (int k = 0; k < rows; k++)
                    {
                        b.Poly(new[] { Out(i, k), Out(i + 1, k), Out(i + 1, k + 1), Out(i, k + 1) }, mid, Skin);
                        b.Poly(new[] { In(i, k), In(i + 1, k), In(i + 1, k + 1), In(i, k + 1) }, mid, Glow);
                    }
                for (int i = 0; i < cols; i++) foreach (int k in new[] { 0, rows }) b.Poly(new[] { Out(i, k), Out(i + 1, k), In(i + 1, k), In(i, k) }, mid, Flesh);
                for (int k = 0; k < rows; k++) foreach (int i in new[] { 0, cols }) b.Poly(new[] { Out(i, k), Out(i, k + 1), In(i, k + 1), In(i, k) }, mid, Flesh);
                return (Keep(new MeshBuf().Add(b, Matrix4x4.Translate(-mid)), name), mid);
            }
            var stem = new MeshBuf().Lathe(new Vector3(0f, -0.06f, 0f), new[] { new Vector2(0.075f, 0f), new Vector2(0.045f, 0.03f), new Vector2(0.036f, 0.13f) }, 6, Cell.Green, Quaternion.Euler(0f, 0f, 9f));
            return _shells = new[]
            {
                Piece("Pumpkin shell low", 35f, new Vector2(0.15f, 0.01f), new Vector2(0.27f, 0.09f), new Vector2(0.29f, 0.21f)),
                Piece("Pumpkin shell high", 35f, new Vector2(0.29f, 0.22f), new Vector2(0.26f, 0.33f), new Vector2(0.12f, 0.41f)),
                (Keep(stem, "Pumpkin stem"), new Vector3(0f, 0.45f, 0f)),
                (Keep(new MeshBuf().Ball(Vector3.zero, Vector3.one * 0.56f, 1, Cell.Orange, 0.24f, 4), "Fire outside"), Vector3.zero),
                (Keep(new MeshBuf().Ball(Vector3.zero, Vector3.one * 0.50f, 1, Cell.Yellow, 0.24f, 9), "Fire inside"), Vector3.zero),
            };
        }

        // ---- the ring around the player ----------------------------------------------------------------------------------------------------------------

        static ZPanel[] Fence(Transform root)
        {
            Mesh all = Model(Grave + "fence.fbx");
            var isle = ZMeshKit.Islands(all, out var b);
            const float s = 1.24f;
            var boards = new List<int>();
            var rails = new List<int>();
            for (int i = 0; i < b.Count; i++)
            {
                if (b[i].size.x > 0.8f) rails.Add(i);
                else if (Mathf.Abs(b[i].center.x) < 0.42f) boards.Add(i);
            }
            // the ones in the middle come off first, so they are last in the list
            boards.Sort((x, y) => Mathf.Abs(b[y].center.x).CompareTo(Mathf.Abs(b[x].center.x)));
            var boardMesh = new List<(Mesh m, Vector3 at)>();
            foreach (int i in boards)
            {
                Vector3 foot = new Vector3(b[i].center.x, 0f, b[i].center.z) * s;
                boardMesh.Add((Keep(new MeshBuf().Add(all, Matrix4x4.Translate(-foot) * Matrix4x4.Scale(Vector3.one * s), t => isle[t] == i), "Fence board " + i), foot));
            }
            var railMesh = new List<(Mesh m, Vector3 at)>();
            foreach (int i in rails)
            {
                Vector3 c = b[i].center * s;
                railMesh.Add((Keep(new MeshBuf().Add(all, Matrix4x4.Translate(-c) * Matrix4x4.Scale(Vector3.one * s), t => isle[t] == i), "Fence rail " + i), c));
            }

            var ring = Empty("Fence", root);
            var post = Keep(new MeshBuf()
                .Box(new Vector3(0f, 0.40f, 0f), new Vector3(0.13f, 0.86f, 0.13f), 0.022f, Cell.Brown)
                .Box(new Vector3(0f, 0.845f, 0f), new Vector3(0.175f, 0.05f, 0.175f), 0.016f, Cell.Wood), "Fence post");
            var result = new ZPanel[8];
            for (int i = 0; i < 8; i++)
            {
                float a = i * 45f;
                var t = Empty("Panel " + (i + 1), ring, P(a, Ring));
                t.localRotation = Quaternion.LookRotation(P(a, 1f));
                var p = t.gameObject.AddComponent<ZPanel>();
                p.boards = new Transform[boardMesh.Count];
                for (int k = 0; k < boardMesh.Count; k++) p.boards[k] = Part("Board " + k, t, boardMesh[k].m, boardMesh[k].at).transform;
                p.rails = new Transform[railMesh.Count];
                for (int k = 0; k < railMesh.Count; k++) p.rails[k] = Part("Rail " + k, t, railMesh[k].m, railMesh[k].at).transform;
                var s2 = t.gameObject.AddComponent<ZHapticSource>();
                s2.frame = t; s2.centre = new Vector3(0f, 0.37f, 0f); s2.towardsCamera = new Vector3(0f, 0.35f, -1f); s2.radius = 0.66f;
                s2.parts = t.GetComponentsInChildren<MeshFilter>(true);
                s2.fullScale = PanelScale; s2.floor = 0.10f;
                p.source = s2;
                result[i] = p;

                Vector3 corner = P(a + 22.5f, Ring / Mathf.Cos(22.5f * Mathf.Deg2Rad));
                Part("Post " + (i + 1), ring, post, corner, Quaternion.LookRotation(P(a + 22.5f, 1f)));
                if (i % 2 == 0)
                {
                    Prop("lantern-candle", ring, corner + Vector3.up * 0.868f, a + 22.5f, 0.62f, false, _toy);
                    Halo(ring, corner + Vector3.up * 0.98f, 0.55f, new Color(1f, 0.68f, 0.32f, 0.36f));
                }
                else if (i % 4 == 1) Prop("pumpkin", ring, corner + Vector3.up * 0.868f, R(0f, 360f), 0.62f, false, _toy);
                else Prop("candle", ring, corner + Vector3.up * 0.868f, 0f, 0.8f, false, _toy);
            }

            // the wooden floor the player stands on
            var deck = new MeshBuf();
            const int planks = 13;
            float radius = Ring + 0.10f, w = 2f * radius / planks;
            for (int i = 0; i < planks; i++)
            {
                float x = -radius + (i + 0.5f) * w, len = 2f * Mathf.Sqrt(Mathf.Max(0.05f, radius * radius - x * x));
                deck.Box(new Vector3(x, -0.004f, R(-0.02f, 0.02f)), new Vector3(w - 0.012f, 0.05f, len), 0.012f, i % 3 == 0 ? Cell.Wood : Cell.Tan, null, Jitter(new Color(0.66f, 0.60f, 0.74f), _rng, 0.10f), 0.35f, 0.9f);
            }
            GameObjectUtility.SetStaticEditorFlags(Part("Deck", ring, Keep(deck, "Deck"), default, null, _world, false), StaticEditorFlags.BatchingStatic);
            return result;
        }
    }
}
