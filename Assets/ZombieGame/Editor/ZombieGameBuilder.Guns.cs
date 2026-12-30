using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace ZombieGame.EditorTools
{
    public static partial class ZombieGameBuilder
    {
        // Gun space: the middle of the grip is the origin, the barrel points along +Z, metres.

        const float MgScale = 0.62f;

        /// <summary>Machine gun: Kenney's twin-barrel blaster, taken apart so that the barrels, the bolt handles and the
        /// magazine can move.</summary>
        static ZGun MachineGun(Transform parent)
        {
            string file = Blaster + "blaster-p.fbx";
            Mesh all = Model(file, "blaster-p"), mag = Model(file, "magazine");
            var isle = ZMeshKit.Islands(all, out var b);
            // which island is which, by its box in the kit's units (muzzle towards -Z there)
            bool Near(float a, float c) => Mathf.Abs(a - c) < 0.012f;
            int Find(System.Func<Bounds, bool> f, string what)
            {
                for (int i = 0; i < b.Count; i++) if (f(b[i])) return i;
                Debug.LogError("[ZombieGame] blaster-p: no " + what);
                return -1;
            }
            int upper = Find(q => Near(q.min.z, -0.431f) && q.center.y > 0.04f, "upper barrel");
            int lower = Find(q => Near(q.min.z, -0.431f) && q.center.y < 0.02f, "lower barrel");
            var bolts = Enumerable.Range(0, b.Count).Where(i => Mathf.Abs(b[i].center.x) > 0.045f && b[i].size.z < 0.05f && b[i].center.y > 0.02f && b[i].center.y < 0.10f).ToArray();
            // the shoulder stock is left out: it would stand between the eye and the sights, and in the player's arm
            var stock = Enumerable.Range(0, b.Count).Where(i => b[i].min.z > 0.27f).ToArray();
            var k = Matrix4x4.TRS(new Vector3(0f, 0.0329f, 0.1463f), Quaternion.Euler(0f, 180f, 0f), Vector3.one * MgScale);

            Mesh Cut(string name, System.Func<int, bool> keep, out Vector3 pivot, Vector3? at = null)
            {
                var m = new MeshBuf().Add(all, k, t => keep(isle[t]), BlasterToPalette);
                pivot = at ?? m.Bounds.center;
                return Keep(new MeshBuf().Add(m, Matrix4x4.Translate(-pivot)), name);
            }

            var gun = GunRoot("Machine Gun", parent, GunKind.MachineGun, out var recoil);
            Part("Body", recoil, Cut("MG body", i => i != upper && i != lower && !bolts.Contains(i) && !stock.Contains(i), out _, Vector3.zero));
            var up = Part("Upper barrel", recoil, Cut("MG upper barrel", i => i == upper, out var pu), default).transform;
            up.localPosition = pu;
            var lo = Part("Lower barrel", recoil, Cut("MG lower barrel", i => i == lower, out var pl), default).transform;
            lo.localPosition = pl;
            Vector3 bp = Vector3.zero;
            Transform bolt = null;
            if (bolts.Length > 0)
            {
                bolt = Part("Bolt", recoil, Cut("MG bolt", i => bolts.Contains(i), out bp)).transform;
                bolt.localPosition = bp;
            }
            var mm = new MeshBuf().Add(mag, Matrix4x4.Scale(Vector3.one * MgScale) * Matrix4x4.Rotate(Quaternion.Euler(0f, 180f, 0f)), null, BlasterToPalette);
            var magT = Part("Magazine", recoil, Keep(mm, "MG magazine"), k.MultiplyPoint3x4(new Vector3(0f, -0.035f, -0.034f))).transform;

            gun.slide = bolt; gun.slideTravel = 0.036f;
            gun.barrels = new[] { up, lo }; gun.barrelTravel = 0.034f;
            gun.magazine = magT;
            gun.muzzles = new[] { Empty("Muzzle up", recoil, new Vector3(0f, pu.y, 0.418f)), Empty("Muzzle low", recoil, new Vector3(0f, pl.y, 0.418f)) };
            gun.ejection = Empty("Ejection", recoil, new Vector3(0.05f, 0.075f, 0.14f));
            gun.automatic = true; gun.interval = 0.095f; gun.magazineSize = 40; gun.startReserve = 120; gun.damage = 1f; gun.headFactor = 1.8f;
            gun.spreadDegrees = 1.15f; gun.reloadSeconds = 1.25f;
            gun.kickBack = 2.3f; gun.kickUp = 190f; gun.kickSide = 95f; gun.kickHz = 14f; gun.kickDamping = 0.42f;
            gun.slideTimes = new Vector3(0.011f, 0.012f, 0.042f);

            Part("Glove", recoil, GloveMesh(), new Vector3(0f, -0.002f, 0.004f));
            Counter(gun, recoil, new Vector3(0f, 0.195f, 0.02f), 0.030f);
            Charm(gun, recoil, new Vector3(-0.036f, 0.004f, 0.262f), Keep(new MeshBuf()
                .Add(Model(Grave + "pumpkin-carved.fbx"), Matrix4x4.TRS(new Vector3(0f, -0.068f, 0f), Quaternion.identity, Vector3.one * 0.125f)), "Charm pumpkin"));
            Source(gun, MachineGunScale, new Vector3(0f, 0.045f, 0.12f), new Vector3(-0.85f, 0.42f, -0.62f), 0.30f);
            return gun;
        }

        /// <summary>Pistol: made for the game (slide, frame, hammer, trigger, magazine), with the grip of Kenney's orange blaster.</summary>
        static ZGun Pistol(Transform parent)
        {
            Mesh all = Model(Blaster + "blaster-c.fbx");
            var isle = ZMeshKit.Islands(all, out var b);
            int grip = -1;
            for (int i = 0; i < b.Count; i++) if (Mathf.Abs(b[i].min.y + 0.167f) < 0.012f && b[i].min.z > 0.05f) grip = i;
            var k = Matrix4x4.TRS(new Vector3(0f, 0.0457f, 0.0894f), Quaternion.Euler(0f, 180f, 0f), Vector3.one * 0.55f);

            var gun = GunRoot("Pistol", parent, GunKind.Pistol, out var recoil);
            var frame = new MeshBuf()
                .Add(all, k, t => isle[t] == grip, BlasterToPalette)
                .Box(new Vector3(0f, 0.055f, 0.046f), new Vector3(0.036f, 0.028f, 0.178f), 0.006f, Cell.Red)
                .Box(new Vector3(0f, 0.0135f, 0.058f), new Vector3(0.013f, 0.007f, 0.056f), 0.002f, Cell.Red)
                .Box(new Vector3(0f, 0.028f, 0.0865f), new Vector3(0.013f, 0.032f, 0.007f), 0.002f, Cell.Red)
                .Box(new Vector3(0f, 0.0345f, 0.112f), new Vector3(0.026f, 0.020f, 0.046f), 0.004f, Cell.Dark)
                .Box(new Vector3(0f, 0.0345f, 0.1365f), new Vector3(0.012f, 0.010f, 0.005f), 0.002f, Cell.Yellow)
                .Box(new Vector3(0f, 0.060f, -0.052f), new Vector3(0.028f, 0.016f, 0.022f), 0.004f, Cell.Red)
                .Cylinder(new Vector3(0f, 0.086f, 0.05f), 0.0105f, 0.0105f, 0.105f, 9, Cell.Grey, Quaternion.Euler(90f, 0f, 0f))
                .Lathe(new Vector3(0f, 0.086f, 0.150f), new[] { new Vector2(0.0135f, 0f), new Vector2(0.0135f, 0.010f), new Vector2(0.017f, 0.028f), new Vector2(0.012f, 0.0285f), new Vector2(0.010f, 0.016f) }, 9, Cell.Dark, Quaternion.Euler(90f, 0f, 0f));
            Part("Frame", recoil, Keep(frame, "Pistol frame"));

            Vector3 sp = new Vector3(0f, 0.086f, 0.044f);
            var slide = new MeshBuf()
                .Box(Vector3.zero, new Vector3(0.041f, 0.038f, 0.206f), 0.008f, Cell.Cream)
                .Box(new Vector3(0f, -0.002f, 0.078f), new Vector3(0.0425f, 0.024f, 0.014f), 0.003f, Cell.Orange)
                .Box(new Vector3(0.0195f, 0.006f, 0.012f), new Vector3(0.006f, 0.015f, 0.036f), 0.002f, Cell.Dark)
                .Box(new Vector3(0f, 0.0225f, 0.090f), new Vector3(0.006f, 0.010f, 0.011f), 0.002f, Cell.Yellow)
                .Box(new Vector3(-0.0095f, 0.0225f, -0.092f), new Vector3(0.007f, 0.010f, 0.010f), 0.002f, Cell.Dark)
                .Box(new Vector3(0.0095f, 0.0225f, -0.092f), new Vector3(0.007f, 0.010f, 0.010f), 0.002f, Cell.Dark);
            for (int i = 0; i < 4; i++) slide.Box(new Vector3(0f, -0.001f, -0.058f - i * 0.010f), new Vector3(0.0430f, 0.027f, 0.0042f), 0.0015f, Cell.Tan);
            var slideT = Part("Slide", recoil, Keep(slide, "Pistol slide"), sp).transform;
            var hammer = Part("Hammer", recoil, Keep(new MeshBuf().Box(new Vector3(0f, 0.012f, -0.005f), new Vector3(0.010f, 0.026f, 0.010f), 0.003f, Cell.Dark), "Pistol hammer"), new Vector3(0f, 0.072f, -0.062f)).transform;
            var trigger = Part("Trigger", recoil, Keep(new MeshBuf().Box(new Vector3(0f, -0.011f, 0.002f), new Vector3(0.008f, 0.024f, 0.008f), 0.002f, Cell.Dark), "Pistol trigger"), new Vector3(0f, 0.041f, 0.056f)).transform;
            var mag = Part("Magazine", recoil, Keep(new MeshBuf()
                .Box(new Vector3(0f, 0.004f, 0f), new Vector3(0.018f, 0.074f, 0.030f), 0.003f, Cell.Grey)
                .Box(new Vector3(0f, -0.036f, 0f), new Vector3(0.026f, 0.009f, 0.040f), 0.003f, Cell.Orange), "Pistol magazine"), new Vector3(0f, -0.014f, -0.017f), Quaternion.Euler(18f, 0f, 0f)).transform;

            gun.slide = slideT; gun.slideTravel = 0.033f;
            gun.hammer = hammer; gun.trigger = trigger; gun.magazine = mag;
            gun.muzzles = new[] { Empty("Muzzle", recoil, new Vector3(0f, 0.086f, 0.182f)) };
            gun.ejection = Empty("Ejection", recoil, new Vector3(0.024f, 0.094f, 0.056f));
            gun.automatic = false; gun.interval = 0.13f; gun.magazineSize = 12; gun.startReserve = -1; gun.damage = 2f; gun.headFactor = 2f;
            gun.spreadDegrees = 0.12f; gun.reloadSeconds = 0.85f;
            gun.kickBack = 2.1f; gun.kickUp = 560f; gun.kickSide = 55f; gun.kickHz = 6.5f; gun.kickDamping = 0.42f;
            gun.slideTimes = new Vector3(0.012f, 0.026f, 0.05f);

            Part("Glove", recoil, GloveMesh());
            Counter(gun, recoil, new Vector3(0f, 0.150f, -0.03f), 0.028f);
            Charm(gun, recoil, new Vector3(-0.014f, 0.027f, 0.116f), Keep(GhostCharm(), "Charm ghost"));
            Source(gun, PistolScale, new Vector3(0f, 0.045f, 0.045f), new Vector3(-0.85f, 0.42f, -0.62f), 0.165f);
            return gun;
        }

        static ZGun GunRoot(string name, Transform parent, GunKind kind, out Transform recoil)
        {
            var root = Empty(name, parent);
            var gun = root.gameObject.AddComponent<ZGun>();
            gun.kind = kind;
            gun.recoil = recoil = Empty("Recoil", root);
            return gun;
        }

        static void Source(ZGun gun, float fullScale, Vector3 centre, Vector3 towards, float radius)
        {
            var s = gun.gameObject.AddComponent<ZHapticSource>();
            s.held = true;
            // the frame is the grip itself, not the root that grows when the gun is drawn
            s.frame = gun.transform.parent;
            s.centre = centre; s.towardsCamera = towards; s.radius = radius;
            s.fullScale = fullScale;
            // the glove and the figure on the string swing with the arm: not part of the picture
            s.parts = gun.GetComponentsInChildren<MeshFilter>(true).Where(f => f.name != "Glove" && !f.name.StartsWith("Charm") && f.GetComponent<TextMeshPro>() == null).ToArray();
            gun.source = s;
        }

        static void Counter(ZGun gun, Transform recoil, Vector3 at, float letter)
        {
            gun.counter = Text("Rounds", recoil, at, letter, new Vector2(0.2f, 0.05f), "12", TextAlignmentOptions.Center, _textThin);
            gun.counter.transform.localRotation = Quaternion.Euler(12f, 0f, 0f);
        }

        static void Charm(ZGun gun, Transform recoil, Vector3 at, Mesh mesh)
        {
            gun.charmHook = Empty("Charm hook", recoil, at);
            var cord = new MeshBuf().Cylinder(Vector3.down * 0.030f, 0.0011f, 0.0011f, 0.030f, 4, Cell.Cream);
            gun.charm = Part("Charm", recoil, null, at).transform;
            Part("Charm cord", gun.charm, Keep(cord, "Charm cord"), default, null, null, false);
            Part("Charm figure", gun.charm, mesh, default, null, null, false);
        }

        static MeshBuf GhostCharm()
        {
            var m = new MeshBuf();
            foreach (var f in Load<GameObject>(Grave + "character-ghost.fbx").GetComponentsInChildren<MeshFilter>(true))
            {
                Vector3 p = f.transform.localPosition;
                if (f.name != "torso") p += f.transform.parent.localPosition;
                m.Add(f.sharedMesh, Matrix4x4.Translate(new Vector3(0f, -0.072f, 0f)) * Matrix4x4.Scale(Vector3.one * 0.055f) * Matrix4x4.Translate(p));
            }
            return m;
        }

        static Mesh _glove;

        /// <summary>A cartoon glove closed around a grip at the origin (right hand).</summary>
        static Mesh GloveMesh()
        {
            if (_glove != null) return _glove;
            var g = Cell.Glove;
            var m = new MeshBuf()
                .Ball(new Vector3(0.016f, -0.006f, -0.030f), new Vector3(0.031f, 0.047f, 0.031f), 1, g, 0f, 0, null, Quaternion.Euler(14f, 0f, 0f));
            float[] y = { 0.004f, -0.027f }, z = { 0f, -0.009f };
            for (int i = 0; i < 2; i++)
            {
                m.Capsule(new Vector3(0.033f, y[i], -0.022f + z[i]), new Vector3(0.032f, y[i], 0.018f + z[i]), 0.0155f, 8, g);
                m.Capsule(new Vector3(0.028f, y[i], 0.027f + z[i]), new Vector3(-0.016f, y[i], 0.033f + z[i]), 0.0155f, 8, g);
                m.Capsule(new Vector3(-0.028f, y[i], 0.026f + z[i]), new Vector3(-0.030f, y[i], 0.004f + z[i]), 0.0145f, 8, g);
            }
            m.Capsule(new Vector3(0.028f, 0.033f, -0.018f), new Vector3(0.024f, 0.035f, 0.048f), 0.0138f, 8, g);     // index finger
            m.Capsule(new Vector3(-0.008f, 0.030f, -0.038f), new Vector3(-0.029f, 0.035f, -0.008f), 0.0150f, 8, g);  // thumb
            m.Capsule(new Vector3(-0.030f, 0.035f, -0.006f), new Vector3(-0.030f, 0.038f, 0.022f), 0.0140f, 8, g);
            var back = Quaternion.FromToRotation(Vector3.up, new Vector3(0.06f, -0.42f, -1f).normalized);
            m.Lathe(new Vector3(0.013f, -0.014f, -0.050f), new[] { new Vector2(0.028f, 0f), new Vector2(0.038f, 0.005f), new Vector2(0.041f, 0.013f), new Vector2(0.038f, 0.021f), new Vector2(0.030f, 0.024f) }, 10, g, back);
            m.Lathe(new Vector3(0.013f, -0.014f, -0.050f) + back * Vector3.up * 0.020f, new[] { new Vector2(0.031f, 0f), new Vector2(0.034f, 0.012f), new Vector2(0.038f, 0.048f), new Vector2(0.034f, 0.052f) }, 10, Cell.Coral, back);
            return _glove = Keep(m, "Glove");
        }

        /// <summary>The lamp in the other hand: it lights the faces of the zombies that come close.</summary>
        static void HandLamp(Transform anchor, ZScenery scenery)
        {
            // the fist of the left hand, back of the hand up, around a bar the lamp hangs from
            var hand = Part("Glove", anchor, GloveMesh());
            hand.transform.localScale = new Vector3(-1f, 1f, 1f);
            hand.transform.localRotation = Quaternion.Euler(0f, 0f, -72f);
            Part("Handle", anchor, Keep(new MeshBuf().Capsule(new Vector3(0f, -0.056f, 0.004f), new Vector3(0f, 0.062f, 0.004f), 0.0085f, 7, Cell.Dark), "Lamp handle"), default, Quaternion.Euler(0f, 0f, -72f));
            scenery.handLampHook = Empty("Lamp hook", anchor, new Vector3(0f, -0.004f, 0.004f));
            var lamp = Empty("Lamp", anchor);
            scenery.handLamp = lamp;
            var m = new MeshBuf()
                .Add(Model(Grave + "lantern-glass.fbx"), Matrix4x4.TRS(new Vector3(0f, -0.292f, 0f), Quaternion.identity, Vector3.one * 0.50f))
                .Capsule(new Vector3(0f, -0.105f, 0f), Vector3.zero, 0.0035f, 5, Cell.Dark);
            Part("Lamp body", lamp, Keep(m, "Hand lamp"));
            var l = Empty("Lamp light", lamp, new Vector3(0f, -0.10f, 0.12f)).gameObject.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1f, 0.76f, 0.48f);
            l.range = 8.5f; l.intensity = 1.0f;
            l.renderMode = LightRenderMode.ForceVertex;
            l.shadows = LightShadows.None;
            _lamps.Add(l);
            _halos.Add((lamp, new Vector3(0f, -0.215f, 0f), 0.34f, new Color(1f, 0.70f, 0.32f, 0.36f)));
        }

        static readonly List<Light> _lamps = new List<Light>();
        static readonly List<(Transform parent, Vector3 at, float size, Color color)> _halos = new List<(Transform, Vector3, float, Color)>();
    }
}
