using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ZombieGame
{
    /// <summary>
    /// Small effects: toy puffs instead of smoke, little stars instead of blood, dirt, splinters, foam darts, rings of
    /// light, rising numbers, ghosts. All pooled, nothing is created while shooting.
    /// </summary>
    public class ZFx : MonoBehaviour
    {
        public static ZFx I { get; private set; }

        public ZLibrary lib;
        public Transform ground;

        ParticleSystem _puff, _star, _chip, _wood, _dart, _casing, _heart, _glow, _ring, _burst, _petal;

        sealed class Label { public TextMeshPro text; public float age, life, size; public Vector3 pos, vel; public Color color; }
        sealed class Ghost { public Transform t, armL, armR; public float age; public Vector3 pos; public float scale, phase; }
        sealed class Lamp { public Light light; public float age, life, power; }

        readonly List<Label> _labels = new List<Label>();
        readonly List<Ghost> _ghosts = new List<Ghost>();
        readonly List<Lamp> _lamps = new List<Lamp>();
        int _nextLabel, _nextGhost, _nextLamp;

        void Awake()
        {
            I = this;
            _puff = MeshSystem("Puffs", lib.puff, lib.toy, 400, 0f, Curve(0.35f, 1f, 0f, 0.25f));
            _star = MeshSystem("Stars", lib.star, lib.toy, 300, 1.0f, Curve(0.6f, 1f, 0f, 0.6f), 0.45f);
            _heart = MeshSystem("Hearts", lib.heart, lib.toy, 40, -0.05f, Curve(0.3f, 1f, 0f, 0.5f));
            _chip = MeshSystem("Dirt", lib.cube, lib.toy, 400, 1.4f, Curve(1f, 1f, 0f, 0.6f), 0.25f);
            _wood = MeshSystem("Splinters", lib.splinter, lib.toy, 200, 1.3f, Curve(1f, 1f, 0f, 0.7f), 0.35f);
            _dart = MeshSystem("Darts", lib.dart, lib.toy, 80, 0f, null);
            _dart.GetComponent<ParticleSystemRenderer>().alignment = ParticleSystemRenderSpace.Velocity; // nose first
            _casing = MeshSystem("Casings", lib.casing, lib.toy, 160, 1.5f, Curve(1f, 1f, 0f, 0.8f), 0.45f);
            _petal = MeshSystem("Confetti", lib.petal, lib.toy, 300, 0.22f, Curve(1f, 1f, 0f, 0.8f));
            _glow = SpriteSystem("Glow", lib.glow, 120);
            _ring = SpriteSystem("Rings", lib.ring, 40, ParticleSystemRenderSpace.World);
            _burst = SpriteSystem("Bursts", lib.burst, 60);

            for (int i = 0; i < 16; i++)
            {
                var go = new GameObject("Number " + i);
                go.transform.SetParent(transform, false);
                var t = go.AddComponent<TextMeshPro>();
                t.font = lib.font;
                t.fontSharedMaterial = lib.textOver;
                t.alignment = TextAlignmentOptions.Center;
                t.textWrappingMode = TextWrappingModes.NoWrap;
                t.rectTransform.sizeDelta = new Vector2(4f, 1f);
                t.fontSize = 2f;
                go.SetActive(false);
                _labels.Add(new Label { text = t });
            }
            for (int i = 0; i < 10; i++)
            {
                var g = Instantiate(lib.ghost, transform);
                g.name = "Ghost " + i;
                g.SetActive(false);
                _ghosts.Add(new Ghost { t = g.transform, armL = Find(g.transform, "arm-left"), armR = Find(g.transform, "arm-right") });
            }
            for (int i = 0; i < 3; i++)
            {
                var go = new GameObject("Flash light " + i);
                go.transform.SetParent(transform, false);
                var l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.renderMode = i == 0 ? LightRenderMode.ForcePixel : LightRenderMode.ForceVertex;
                l.shadows = LightShadows.None;
                l.enabled = false;
                _lamps.Add(new Lamp { light = l });
            }
        }

        void OnDestroy() { if (I == this) I = null; }

        public static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        static AnimationCurve Curve(float start, float mid, float end, float hold) =>
            new AnimationCurve(new Keyframe(0f, start), new Keyframe(0.12f, mid), new Keyframe(hold, mid), new Keyframe(1f, end));

        ParticleSystem Make(string name, int max, float gravity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main;
            m.loop = false;
            m.playOnAwake = false;
            m.maxParticles = max;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.gravityModifier = gravity;
            m.startSpeed = 0f;
            var e = ps.emission; e.enabled = false;
            var s = ps.shape; s.enabled = false;
            return ps;
        }

        ParticleSystem MeshSystem(string name, Mesh mesh, Material mat, int max, float gravity, AnimationCurve size, float bounce = -1f)
        {
            var ps = Make(name, max, gravity);
            var m = ps.main;
            m.startRotation3D = true;
            m.startSize3D = true;
            if (size != null) { var s = ps.sizeOverLifetime; s.enabled = true; s.size = new ParticleSystem.MinMaxCurve(1f, size); }
            if (bounce >= 0f && ground != null)
            {
                var c = ps.collision;
                c.enabled = true;
                c.type = ParticleSystemCollisionType.Planes;
                c.AddPlane(ground);
                c.bounce = bounce;
                c.dampen = 0.35f;
                c.lifetimeLoss = 0f;
                c.radiusScale = 0.3f;
            }
            var rot = ps.rotationOverLifetime; rot.enabled = false;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = mesh;
            r.sharedMaterial = mat;
            r.enableGPUInstancing = false;
            r.alignment = ParticleSystemRenderSpace.World;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return ps;
        }

        ParticleSystem SpriteSystem(string name, Texture tex, int max, ParticleSystemRenderSpace space = ParticleSystemRenderSpace.Facing)
        {
            var ps = Make(name, max, 0f);
            var m = ps.main;
            m.startRotation3D = true;
            var s = ps.sizeOverLifetime; s.enabled = true;
            s.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f, 5f, 5f), new Keyframe(0.35f, 1f), new Keyframe(1f, 1.15f)));
            var c = ps.colorOverLifetime; c.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.75f, 0.25f), new GradientAlphaKey(0f, 1f) });
            c.color = g;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = space;
            var mat = new Material(lib.additive) { name = name, mainTexture = tex, hideFlags = HideFlags.DontSave };
            r.sharedMaterial = mat;
            r.maxParticleSize = 4f;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        // ---- one-line effects -------------------------------------------------------------------------------------

        static ParticleSystem.EmitParams P(Vector3 pos, Vector3 vel, float size, float life, Color c, Vector3 rot) =>
            new ParticleSystem.EmitParams
            {
                position = pos, velocity = vel, startSize3D = Vector3.one * size, startLifetime = life, startColor = c, rotation3D = rot,
                applyShapeToPosition = false,
            };

        static Vector3 Rand3(float a) => new Vector3(Random.Range(-a, a), Random.Range(-a, a), Random.Range(-a, a));

        /// <summary>Round toy puffs.</summary>
        public static void Puff(Vector3 at, Color c, int n = 5, float size = 0.10f, float speed = 0.7f, Vector3 push = default)
        {
            if (I == null) return;
            for (int i = 0; i < n; i++)
            {
                Vector3 d = Random.onUnitSphere;
                Color k = Color.Lerp(c, Color.white, Random.Range(0f, 0.25f));
                I._puff.Emit(P(at + d * size * 0.4f, d * speed * Random.Range(0.4f, 1f) + push, size * Random.Range(0.6f, 1.25f), Random.Range(0.28f, 0.55f), k, Rand3(180f)), 1);
            }
        }

        public static void Stars(Vector3 at, int n, float speed = 2.2f, float size = 0.09f)
        {
            if (I == null) return;
            for (int i = 0; i < n; i++)
            {
                Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) + 0.35f;
                I._star.Emit(P(at, d * speed * Random.Range(0.5f, 1f), size * Random.Range(0.7f, 1.2f), Random.Range(0.6f, 1.1f), Color.white, Rand3(180f)), 1);
            }
        }

        public static void Hearts(Vector3 at, int n)
        {
            if (I == null) return;
            for (int i = 0; i < n; i++)
                I._heart.Emit(P(at + Rand3(0.12f), new Vector3(Random.Range(-0.25f, 0.25f), Random.Range(0.35f, 0.7f), 0f), 0.09f, 1.1f, Color.white, new Vector3(0f, Random.Range(-30f, 30f), 0f)), 1);
        }

        public static void Dirt(Vector3 at, int n, float speed = 1.6f)
        {
            if (I == null) return;
            for (int i = 0; i < n; i++)
            {
                Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) * 1.3f + 0.3f;
                Color c = Color.Lerp(new Color(0.42f, 0.30f, 0.30f), new Color(0.27f, 0.20f, 0.24f), Random.value);
                I._chip.Emit(P(at + ZMath.Flat(Rand3(0.25f)), d * speed * Random.Range(0.4f, 1f), Random.Range(0.025f, 0.07f), Random.Range(0.6f, 1.1f), c, Rand3(180f)), 1);
            }
        }

        public static void Splinters(Vector3 at, Vector3 push, int n)
        {
            if (I == null) return;
            for (int i = 0; i < n; i++)
            {
                Vector3 d = Random.onUnitSphere * 1.2f + push; d.y = Mathf.Abs(d.y) + 0.4f;
                I._wood.Emit(P(at + Rand3(0.08f), d * Random.Range(0.5f, 1.1f), Random.Range(0.05f, 0.12f), Random.Range(0.7f, 1.2f), Color.white, Rand3(180f)), 1);
            }
        }

        public static void Confetti(Vector3 at, int n)
        {
            if (I == null) return;
            for (int i = 0; i < n; i++)
            {
                Vector3 d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) + 0.6f;
                I._petal.Emit(P(at, d * Random.Range(1f, 2.8f), Random.Range(0.04f, 0.08f), Random.Range(1.6f, 3f), Color.HSVToRGB(Random.value, 0.45f, 1f), Rand3(180f)), 1);
            }
        }

        public static void Dart(Vector3 from, Vector3 to, float speed = 75f)
        {
            if (I == null) return;
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 0.4f) return;
            d /= len;
            I._dart.Emit(P(from + d * 0.15f, d * speed, 1f, Mathf.Max(0.014f, (len - 0.15f) / speed), Color.white, Vector3.zero), 1);
        }

        public static void Casing(Vector3 at, Vector3 vel) =>
            I?._casing.Emit(P(at, vel, 1f, 1.4f, Color.white, Rand3(180f)), 1);

        public static void Glow(Vector3 at, float size, Color c, float life = 0.12f) =>
            I?._glow.Emit(P(at, Vector3.zero, size, life, c, Vector3.zero), 1);

        public static void Burst(Vector3 at, float size, Color c, float life = 0.07f) =>
            I?._burst.Emit(P(at, Vector3.zero, size, life, c, new Vector3(0f, 0f, Random.Range(0f, 360f))), 1);

        /// <summary>A ring of light that grows; <paramref name="normal"/> up = lying on the ground.</summary>
        public static void Ring(Vector3 at, Vector3 normal, float size, Color c, float life = 0.4f) =>
            I?._ring.Emit(P(at, Vector3.zero, size, life, c, Quaternion.LookRotation(normal).eulerAngles), 1);

        public static void Light(Vector3 at, Color c, float power, float range, float life)
        {
            if (I == null) return;
            var l = I._lamps[I._nextLamp];
            I._nextLamp = (I._nextLamp + 1) % I._lamps.Count;
            l.light.transform.position = at;
            l.light.color = c;
            l.light.range = range;
            l.light.intensity = l.power = power;
            l.light.enabled = true;
            l.age = 0f; l.life = life;
        }

        /// <summary>A number or a short word that rises and fades.</summary>
        public static void Text(Vector3 at, string s, Color c, float size = 1f, float life = 0.9f)
        {
            if (I == null) return;
            var l = I._labels[I._nextLabel];
            I._nextLabel = (I._nextLabel + 1) % I._labels.Count;
            l.text.text = s;
            l.age = 0f; l.life = life; l.size = size; l.pos = at; l.color = c;
            l.vel = new Vector3(Random.Range(-0.12f, 0.12f), 0.75f, 0f);
            l.text.gameObject.SetActive(true);
            I.Place(l);
        }

        /// <summary>The soul of a zombie floats away, waving.</summary>
        public static void Soul(Vector3 at, float scale)
        {
            if (I == null) return;
            var g = I._ghosts[I._nextGhost];
            I._nextGhost = (I._nextGhost + 1) % I._ghosts.Count;
            g.age = 0f; g.pos = at; g.scale = scale; g.phase = Random.value * 6f;
            g.t.gameObject.SetActive(true);
            g.t.position = at;
            g.t.localScale = Vector3.zero;
        }

        void Place(Label l)
        {
            var cam = ZRig.I != null ? ZRig.I.head.transform : null;
            float k = l.age / l.life, d = cam != null ? Vector3.Distance(cam.position, l.pos) : 5f;
            float pop = ZMath.PopIn(l.age / 0.16f) * (k > 0.75f ? 1f - (k - 0.75f) / 0.25f : 1f);
            l.text.transform.position = l.pos;
            if (cam != null)
            {
                // a little in front of the thing it belongs to
                l.text.transform.position = Vector3.MoveTowards(l.pos, cam.position, Mathf.Min(0.45f, d * 0.25f));
                l.text.transform.rotation = Quaternion.LookRotation(l.pos - cam.position);
            }
            l.text.transform.localScale = Vector3.one * Mathf.Max(0.001f, pop * l.size * Mathf.Lerp(0.55f, 1.5f, Mathf.InverseLerp(1.5f, 12f, d)));
            l.text.color = l.color;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            foreach (var l in _labels)
            {
                if (!l.text.gameObject.activeSelf) continue;
                l.age += dt;
                if (l.age >= l.life) { l.text.gameObject.SetActive(false); continue; }
                l.pos += l.vel * dt;
                l.vel *= Mathf.Exp(-2.2f * dt);
                Place(l);
            }
            foreach (var l in _lamps)
            {
                if (!l.light.enabled) continue;
                l.age += dt;
                float k = 1f - l.age / l.life;
                if (k <= 0f) l.light.enabled = false; else l.light.intensity = l.power * k * k;
            }
            var head = ZRig.I != null ? ZRig.I.head.transform.position : Vector3.zero;
            foreach (var g in _ghosts)
            {
                if (!g.t.gameObject.activeSelf) continue;
                g.age += dt;
                const float life = 2.1f;
                if (g.age > life) { g.t.gameObject.SetActive(false); continue; }
                float k = g.age / life;
                g.pos += new Vector3(Mathf.Sin(g.age * 3.1f + g.phase) * 0.25f, 0.55f + 0.5f * k, 0f) * dt;
                g.t.position = g.pos;
                Vector3 look = ZMath.Flat(head - g.pos);
                if (look.sqrMagnitude > 0.01f) g.t.rotation = Quaternion.LookRotation(look) * Quaternion.Euler(0f, 0f, Mathf.Sin(g.age * 5f + g.phase) * 9f);
                g.t.localScale = Vector3.one * (g.scale * ZMath.PopIn(g.age / 0.3f) * (k > 0.7f ? 1f - (k - 0.7f) / 0.3f : 1f));
                float wave = Mathf.Sin(g.age * 11f) * 35f;
                if (g.armR != null) g.armR.localRotation = Quaternion.Euler(0f, 0f, 45f + wave);
                if (g.armL != null) g.armL.localRotation = Quaternion.Euler(0f, 0f, 12f);
            }
        }
    }
}
