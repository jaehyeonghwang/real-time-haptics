using System.Collections.Generic;
using System.IO;
using HapticLens.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using B = HapticLens.EditorTools.HapticLensDemoBuilder;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Builds the event study scene (pilot study 1): the participant stands inside a bench ring and holds a power tool
    /// in the right hand; the drop button is on the left bench; the impact rig (plate, ball hopper, pendulum) stands
    /// either in the front gap (in view) or in the rear gap (out of view), on its own pedestal (disconnected) or on a
    /// bridge that makes the bench whole (connected). The tool is on layer 30 and the rig on layer 29: each has its own
    /// HapticLens camera, so the hand and the environment signal never see each other. The rig is lit by its own light
    /// only, so its camera image is the same in front and behind the participant.
    /// </summary>
    public static class EventStudyBuilder
    {
        public const int BuildVersion = 13;
        public const string ScenePath = "Assets/HapticLens/Scenarios/EventStudy.unity";
        const int HandLayer = 30, EventLayer = 29, UiLayer = 5;
        const int RigMask = (1 << EventLayer) | (1 << EventStudyRig.PlateLayer);
        /// <summary>Free CC0 models and textures from Poly Haven (see the README in that folder). Without them the
        /// builder falls back to its own plain parts.</summary>
        const string PolyDir = "Assets/HapticLens/Demo/ThirdParty/PolyHaven";
        const float BenchTop = 0.9f, EyeHeight = 1.6f;

        [MenuItem("HapticLens/Event Study/Build Scene", false, 40)]
        public static void BuildMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Build();
        }

        [MenuItem("HapticLens/Event Study/Open Scene", false, 41)]
        public static void OpenMenu()
        {
            if (!File.Exists(ScenePath)) { BuildMenu(); return; }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        public static void Build()
        {
            B.EnsureFolder("Assets/HapticLens/Scenarios");
            B.EnsureFolder("Assets/HapticLens/Demo/Generated");
            var p = new B.Palette();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // ---------------------------------------------------------------- light and room
            var sun = new GameObject("Directional Light").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.05f;
            sun.shadows = LightShadows.Soft;
            sun.cullingMask = ~RigMask; // the rig has its own light (it moves with the rig)
            sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.46f, 0.47f, 0.5f);

            // a second, shadowless light from the other side for the room only (layer 0): the back half is no longer in
            // the dark; the tool (layer 30), the plate and the rig keep exactly the light they had
            var fill = new GameObject("Fill Light").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.3f;
            fill.shadows = LightShadows.None;
            fill.cullingMask = 1 << 0;
            fill.transform.rotation = Quaternion.Euler(50f, 150f, 0f);

            // The room is in neither phase image (those show the tool and the plate only), so it is calm: plain walls
            // over a darker panel, a tiled floor with thin joints, a ceiling with two light panels.
            var env = new GameObject("Environment").transform;
            var floorM = Surface(p, "Floor", "grey_tiles", new Color(0.82f, 0.83f, 0.85f), new Vector2(6f / 2.2f, 6f / 2.2f), 0.3f)
                ?? Soft(p, "Floor", new Color(0.5f, 0.51f, 0.52f), "tiles", 10, 10, 0.2f);
            var wallM = Surface(p, "Wall", "plastered_wall_04", new Color(0.97f, 0.97f, 0.95f), new Vector2(6f / 3.2f, 3f / 3.2f), 0.05f)
                ?? Soft(p, "Wall", new Color(0.8f, 0.8f, 0.78f), null, 1, 1, 0.05f);
            // the ceiling lamps are no real lights (a real light would change what the tool looks like): walls and
            // ceiling glow a little instead, so the room is not gloomy on the sides away from the sun
            Glow(wallM, 0.3f);
            var panelM = Soft(p, "Wall Panel", new Color(0.4f, 0.47f, 0.53f), null, 1, 1, 0.1f);
            var trimM = Soft(p, "Wall Trim", new Color(0.2f, 0.22f, 0.25f), null, 1, 1, 0.2f);
            var topM = Soft(p, "Bench Top", new Color(0.6f, 0.49f, 0.36f), null, 1, 1, 0.25f);
            // plywood on the bench tops: one material per block size, so the grain has the same scale on every block
            Material Top(float sx, float sz) => Surface(p, $"Bench Top {Mathf.RoundToInt(sx * 100f)}x{Mathf.RoundToInt(sz * 100f)}", "plywood",
                new Color(0.8f, 0.78f, 0.74f), new Vector2(sx / 0.8f, sz / 0.8f), 0.3f) ?? topM;
            var cabM = Soft(p, "Bench Cabinet", new Color(0.24f, 0.28f, 0.33f), null, 1, 1, 0.2f);
            var standM = Soft(p, "Pedestal", new Color(0.17f, 0.19f, 0.22f), null, 1, 1, 0.2f);
            B.Part(env, PrimitiveType.Cube, "Floor", new Vector3(0f, -0.05f, 0f), new Vector3(6f, 0.1f, 6f), floorM);
            NoShadow(B.Part(env, PrimitiveType.Cube, "Ceiling", new Vector3(0f, 3.05f, 0f), new Vector3(6.2f, 0.1f, 6.2f), Glow(Soft(p, "Ceiling", new Color(0.9f, 0.9f, 0.88f), null, 1, 1, 0.05f), 0.5f), default, false));
            var props = B.Pivot(env, "Props", Vector3.zero);
            // the model holds seven kinds of lamp side by side: one kind is used, four times
            foreach (float zs in new[] { -1f, 1f })
                if (Prop(p, props, "mounted_fluorescent_lights", new Vector3(-0.95f, 3f, zs * 1.2f), new Vector3(0.5f, 1f, 0.5f), Vector3.zero, 1.6f, 0.3f, false, "_g") != null)
                    Prop(p, props, "mounted_fluorescent_lights", new Vector3(0.95f, 3f, zs * 1.2f), new Vector3(0.5f, 1f, 0.5f), Vector3.zero, 1.6f, 0.3f, false, "_g");
                else
                    NoShadow(B.Part(env, PrimitiveType.Cube, "Ceiling Light", new Vector3(0f, 2.995f, zs * 1.1f), new Vector3(1.6f, 0.02f, 0.4f), LampMat("Ceiling Light", new Color(1f, 0.99f, 0.95f)), default, false));
            for (int k = 0; k < 4; k++)
            {
                // k: front, back, left, right; the walls cast no shadow (the low sun would darken half the floor)
                bool alongX = k < 2;
                float sgn = k % 2 == 0 ? 1f : -1f;
                if (!alongX) sgn = -sgn;
                string name = k == 0 ? "Front" : k == 1 ? "Back" : k == 2 ? "Left" : "Right";
                Vector3 At(float d, float y) => alongX ? new Vector3(0f, y, sgn * d) : new Vector3(sgn * d, y, 0f);
                Vector3 Size(float h, float t) => alongX ? new Vector3(6f, h, t) : new Vector3(t, h, 6f);
                NoShadow(B.Part(env, PrimitiveType.Cube, $"Wall {name}", At(3f, 1.5f), Size(3f, 0.1f), wallM, default, false));
                NoShadow(B.Part(env, PrimitiveType.Cube, $"Wall Panel {name}", At(2.94f, 0.55f), Size(0.9f, 0.02f), panelM, default, false));
                NoShadow(B.Part(env, PrimitiveType.Cube, $"Wall Rail {name}", At(2.935f, 1.015f), Size(0.03f, 0.03f), trimM, default, false));
                NoShadow(B.Part(env, PrimitiveType.Cube, $"Baseboard {name}", At(2.935f, 0.05f), Size(0.1f, 0.03f), trimM, default, false));
            }

            // Workshop furniture along the walls (CC0 models), all out of reach. The sun lights the tool too, so their
            // shadows must stay off the participant: on the left and front walls they fall away from the centre, on the
            // right and back walls they end more than half a metre short of the benches. The wall behind the fixation
            // board stays empty.
            Prop(p, props, "steel_frame_shelves_01", new Vector3(-2.9f, 0f, 1.5f), new Vector3(0f, 0f, 0.5f), new Vector3(0f, 90f, 0f));
            Prop(p, props, "tool_cart", new Vector3(-2.85f, 0f, -1.1f), new Vector3(0f, 0f, 0.5f), new Vector3(0f, 90f, 0f));
            var desk = Prop(p, props, "metal_office_desk", new Vector3(2.9f, 0f, 0.5f), new Vector3(1f, 0f, 0.5f), new Vector3(0f, -90f, 0f));
            if (desk != null)
                Prop(p, props, "metal_tool_chest", new Vector3(2.5f, Bounds(desk).max.y, 1.0f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0f, -90f, 0f));
            Prop(p, props, "worn_metal_rack", new Vector3(1.7f, 0f, -2.9f), new Vector3(0.5f, 0f, 0f), Vector3.zero);
            Prop(p, props, "power_box_01", new Vector3(-2.2f, 1.6f, 2.95f), new Vector3(0.5f, 0.5f, 1f), new Vector3(0f, 180f, 0f), 1f, 0.3f, false);
            Prop(p, props, "fire_alarm", new Vector3(-2.95f, 1.45f, -0.1f), new Vector3(0f, 0.5f, 0.5f), new Vector3(0f, 90f, 0f), 1f, 0.3f, false);

            // ---------------------------------------------------------------- bench ring with a gap in front and behind
            var bench = B.Pivot(env, "Bench", Vector3.zero);
            const float zRow = 0.75f, depth = 0.3f, gap = 0.2f, outer = 0.65f, side = 0.5f;
            foreach (float zs in new[] { 1f, -1f })
            {
                string row = zs > 0 ? "Front" : "Rear";
                foreach (float xs in new[] { -1f, 1f })
                    BenchBlock(bench, $"{row} {(xs < 0 ? "Left" : "Right")}", new Vector3(xs * (gap + outer) / 2f, 0f, zs * zRow),
                        new Vector2(outer - gap, depth), Top(outer - gap, depth), cabM);
            }
            foreach (float xs in new[] { -1f, 1f })
                BenchBlock(bench, xs < 0 ? "Left" : "Right", new Vector3(xs * side, 0f, 0f), new Vector2(depth, 2f * zRow - depth), Top(depth, 2f * zRow - depth), cabM);

            // the gap is closed by a bridge (connected) or holds a free-standing pedestal (disconnected)
            var bridges = new GameObject[2];
            var stands = new GameObject[2];
            var mounts = new Transform[2];
            for (int k = 0; k < 2; k++)
            {
                float zs = k == 0 ? 1f : -1f;
                string row = k == 0 ? "Front" : "Rear";
                var bridge = B.Pivot(bench, $"{row} Bridge", new Vector3(0f, 0f, zs * zRow));
                // half a millimetre lower than the bench tops it overlaps: two faces in one plane flicker and take the fill light twice
                B.Part(bridge, PrimitiveType.Cube, "Top", new Vector3(0f, BenchTop - 0.0205f, 0f), new Vector3(2f * gap + 0.02f, 0.04f, depth), Top(2f * gap + 0.02f, depth), default, false);
                B.Part(bridge, PrimitiveType.Cube, "Rail", new Vector3(0f, BenchTop - 0.07f, 0f), new Vector3(2f * gap, 0.06f, depth - 0.04f), cabM, default, false);
                bridges[k] = bridge.gameObject;
                var stand = B.Pivot(bench, $"{row} Pedestal", new Vector3(0f, 0f, zs * zRow));
                B.Part(stand, PrimitiveType.Cube, "Column", new Vector3(0f, BenchTop / 2f - 0.01f, 0f), new Vector3(0.28f, BenchTop - 0.02f, 0.24f), standM, default, false);
                B.Part(stand, PrimitiveType.Cube, "Top", new Vector3(0f, BenchTop - 0.01f, 0f), new Vector3(0.3f, 0.02f, 0.26f), cabM, default, false);
                B.Part(stand, PrimitiveType.Cube, "Foot", new Vector3(0f, 0.015f, 0f), new Vector3(0.36f, 0.03f, 0.32f), cabM, default, false);
                stands[k] = stand.gameObject;
                bridge.gameObject.SetActive(k == 1);
                stand.gameObject.SetActive(k == 0);
                mounts[k] = B.Pivot(env, $"{row} Mount", new Vector3(0f, BenchTop, zs * zRow), new Vector3(0f, k == 0 ? 0f : 180f, 0f));
            }

            // fixation target behind the front gap: looking at it keeps the front rig in view. It stands on the floor.
            var fixBoard = B.Pivot(env, "Fixation Board", new Vector3(0f, 0f, zRow + 0.2f));
            B.Part(fixBoard, PrimitiveType.Cube, "Post", new Vector3(0f, (BenchTop + 0.2f) / 2f, 0.03f), new Vector3(0.035f, BenchTop + 0.2f, 0.035f), standM, default, false);
            B.Part(fixBoard, PrimitiveType.Cylinder, "Foot", new Vector3(0f, 0.008f, 0.03f), new Vector3(0.3f, 0.008f, 0.3f), standM, default, false);
            B.Part(fixBoard, PrimitiveType.Cube, "Frame", new Vector3(0f, BenchTop + 0.24f, 0.006f), new Vector3(0.18f, 0.14f, 0.012f), standM, default, false);
            B.Part(fixBoard, PrimitiveType.Cube, "Board", new Vector3(0f, BenchTop + 0.24f, 0f), new Vector3(0.16f, 0.12f, 0.012f), Soft(p, "Fixation Board", new Color(0.93f, 0.93f, 0.9f), null, 1, 1, 0.05f), default, false);
            var fixation = B.Part(fixBoard, PrimitiveType.Cylinder, "Fixation", new Vector3(0f, BenchTop + 0.24f, -0.008f), new Vector3(0.035f, 0.002f, 0.035f),
                LampMat("Fixation", new Color(0.95f, 0.3f, 0.2f)), B.AlongZ, false).transform;
            // cue lamp used when the drop button is hidden: on the board right of the marker, in view while looking at it
            var markerCue = B.Part(fixBoard, PrimitiveType.Sphere, "Marker Cue Lamp", new Vector3(0.055f, BenchTop + 0.24f, -0.012f), Vector3.one * 0.025f,
                LampMat("Lamp", Color.gray), default, false).GetComponent<Renderer>();
            markerCue.gameObject.SetActive(false);

            // experiment 2: a monitor just in front of the fixation board (it covers the board). Two tiles on the dark
            // screen, the same in every trial: the source icon on the left, the countdown digit on the right. The top
            // middle stays empty: in the tutorial the hopper of the rig in front stands before it.
            var monitorRoot = B.Pivot(env, "Front Monitor", new Vector3(0f, BenchTop + 0.25f, zRow + 0.2f - 0.03f));
            var bezelM = Soft(p, "Monitor Bezel", new Color(0.07f, 0.07f, 0.08f), null, 1, 1, 0.45f);
            B.Part(monitorRoot, PrimitiveType.Cube, "Bezel", Vector3.zero, new Vector3(0.44f, 0.3f, 0.02f), bezelM, default, false);
            B.Part(monitorRoot, PrimitiveType.Quad, "Screen", new Vector3(0f, 0f, -0.0105f), new Vector3(0.412f, 0.272f, 1f), LampMat("Monitor Screen", new Color(0.03f, 0.035f, 0.045f)), default, false);
            var tileM = LampMat("Monitor Tile", new Color(0.075f, 0.085f, 0.105f));
            foreach (float xs in new[] { -1f, 1f })
                B.Part(monitorRoot, PrimitiveType.Quad, xs < 0 ? "Icon Tile" : "Count Tile", new Vector3(xs * 0.1f, 0f, -0.011f), new Vector3(0.188f, 0.232f, 1f), tileM, default, false);
            var iconMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/HapticLens/Demo/Generated/Evt Monitor Icon.mat");
            if (iconMat == null)
            {
                iconMat = new Material(Shader.Find("Unlit/Transparent")) { name = "Evt Monitor Icon" };
                AssetDatabase.CreateAsset(iconMat, "Assets/HapticLens/Demo/Generated/Evt Monitor Icon.mat");
            }
            var iconQuad = B.Part(monitorRoot, PrimitiveType.Quad, "Icon", new Vector3(-0.1f, 0f, -0.0115f), new Vector3(0.15f, 0.15f, 1f), iconMat, default, false).GetComponent<Renderer>();
            var countAnchor = B.Pivot(monitorRoot, "Countdown Anchor", new Vector3(0.1f, 0.004f, -0.0115f));
            var monitor = monitorRoot.gameObject.AddComponent<EventStudyMonitor>();
            monitor.icon = iconQuad;
            monitor.countAnchor = countAnchor;
            monitor.digitSize = 0.0125f;
            monitor.iconPixels = 256;
            foreach (var r in monitorRoot.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            monitorRoot.gameObject.SetActive(false);

            // ---------------------------------------------------------------- impact rig (layer 29)
            var rigRoot = B.Pivot(env, "Impact Rig", mounts[0].position, mounts[0].eulerAngles);
            var steel = M(p, "Rig Steel", new Color(0.5f, 0.52f, 0.55f), "noise", 1, 1);
            var dark = M(p, "Rig Dark", new Color(0.16f, 0.17f, 0.19f), "noise", 1, 2);
            var plateM = M(p, "Impact Plate", new Color(0.72f, 0.74f, 0.78f), "checker", 6, 6);
            var ballM = M(p, "Steel Ball", new Color(0.82f, 0.83f, 0.86f), "checker", 3, 3);
            var rubber = M(p, "Rubber", new Color(0.08f, 0.08f, 0.09f), "plain");
            B.Part(rigRoot, PrimitiveType.Cube, "Base", new Vector3(0f, 0.01f, 0f), new Vector3(0.3f, 0.02f, 0.3f), dark, default, false);
            foreach (var c in new[] { new Vector2(1, 1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(-1, -1) })
                B.Part(rigRoot, PrimitiveType.Cylinder, "Mount", new Vector3(c.x * 0.1f, 0.0235f, c.y * 0.1f), new Vector3(0.018f, 0.0035f, 0.018f), rubber, default, false);
            var plate = B.Part(rigRoot, PrimitiveType.Cube, "Plate", new Vector3(0f, 0.031f, 0f), new Vector3(0.24f, 0.01f, 0.24f), plateM, default, false).transform;

            // ball hopper on a post: the ball rests on a flap under the tube
            B.Part(rigRoot, PrimitiveType.Cube, "Hopper Post", new Vector3(-0.135f, 0.26f, 0f), new Vector3(0.02f, 0.5f, 0.02f), steel, default, false);
            B.Part(rigRoot, PrimitiveType.Cube, "Hopper Arm", new Vector3(-0.07f, 0.47f, 0f), new Vector3(0.13f, 0.015f, 0.02f), steel, default, false);
            // the tube, flap and ball are shown in ball trials only (the post, lever and lamp stay: they start every event)
            var ballAsm = B.Pivot(rigRoot, "Ball Hopper", Vector3.zero);
            B.Part(ballAsm, PrimitiveType.Cylinder, "Hopper Tube", new Vector3(0f, 0.43f, 0f), new Vector3(0.056f, 0.04f, 0.056f), dark, default, false);
            var flap = B.Pivot(ballAsm, "Hopper Flap", new Vector3(-0.03f, 0.388f, 0f));
            B.Part(flap, PrimitiveType.Cube, "Leaf", new Vector3(0.03f, 0f, 0f), new Vector3(0.06f, 0.004f, 0.06f), steel, default, false);
            var ball = B.Part(ballAsm, PrimitiveType.Sphere, "Ball", new Vector3(0f, 0.41f, 0f), Vector3.one * 0.04f, ballM, default, false).transform;

            // automatic release: a lever on a small motor box, and a lamp on the post (lit in external trials)
            B.Part(rigRoot, PrimitiveType.Cube, "Release Motor", new Vector3(-0.1f, 0.47f, 0.035f), new Vector3(0.04f, 0.03f, 0.03f), dark, default, false);
            var arm = B.Pivot(rigRoot, "Release Lever", new Vector3(-0.07f, 0.47f, 0.05f));
            B.Part(arm, PrimitiveType.Cube, "Lever", new Vector3(0.035f, 0f, 0f), new Vector3(0.07f, 0.008f, 0.008f), steel, default, false);
            var autoLamp = B.Part(rigRoot, PrimitiveType.Sphere, "Auto Lamp", new Vector3(-0.135f, 0.525f, 0f), Vector3.one * 0.03f,
                LampMat("Lamp", Color.gray), default, false).GetComponent<Renderer>();

            // pendulum on a gantry (study 1 only; hidden in the pilot)
            var pendAsm = B.Pivot(rigRoot, "Pendulum Assembly", Vector3.zero);
            foreach (float xs in new[] { -1f, 1f })
                B.Part(pendAsm, PrimitiveType.Cube, "Gantry Post", new Vector3(xs * 0.05f, 0.145f, -0.07f), new Vector3(0.012f, 0.27f, 0.012f), steel, default, false);
            B.Part(pendAsm, PrimitiveType.Cube, "Gantry Bar", new Vector3(0f, 0.27f, -0.07f), new Vector3(0.112f, 0.012f, 0.012f), steel, default, false);
            var pendulum = B.Pivot(pendAsm, "Pendulum", new Vector3(0f, 0.26f, -0.07f));
            B.Part(pendulum, PrimitiveType.Cube, "Rod", new Vector3(0f, -0.1f, 0f), new Vector3(0.006f, 0.2f, 0.006f), steel, default, false);
            B.Part(pendulum, PrimitiveType.Sphere, "Bob", new Vector3(0f, -0.2f, 0f), Vector3.one * 0.05f, ballM, default, false);
            B.Part(pendAsm, PrimitiveType.Cube, "Latch Post", new Vector3(0f, 0.115f, -0.29f), new Vector3(0.012f, 0.23f, 0.012f), steel, default, false);
            var latch = B.Pivot(pendAsm, "Latch", new Vector3(0f, 0.215f, -0.28f));
            B.Part(latch, PrimitiveType.Cube, "Hook", new Vector3(0f, 0f, 0.015f), new Vector3(0.01f, 0.008f, 0.03f), dark, default, false);
            pendAsm.gameObject.SetActive(false);

            // motor-driven hammer (repeated impact): a cam motor on a post lifts the handle and lets the head drop onto
            // the centre of the plate; the head rests on the plate between events. Hammer and machine are in no phase
            // image (experiments 1 and 2 image the plate only), so they are plain: a wooden handle with a steel head and
            // a red band, an orange housing with vents.
            // The assembly is turned a quarter: the axle stands right of the plate and the participant sees the hammer
            // from the side, as on the monitor's icon; the handle's end reaches over the bench on the right.
            var hammerAsm = B.Pivot(rigRoot, "Hammer Assembly", Vector3.zero, new Vector3(0f, 90f, 0f));
            var bright = Soft(p, "Rig Bright Steel", new Color(0.78f, 0.8f, 0.83f), null, 1, 1, 0.6f);
            var red = Soft(p, "Rig Red", new Color(0.8f, 0.17f, 0.12f), null, 1, 1, 0.4f);
            var hammer = B.Pivot(hammerAsm, "Hammer", new Vector3(0f, 0.11f, 0.135f));
            // a real hammer (CC0 model, scaled down): its face rests on the plate centre, 0.0565 under the axle and
            // 0.135 in front of it; the handle runs back between the two uprights and is clamped to the axle. At this
            // size the handle's end still clears the bench top when the head is lifted (35 degrees)
            var hammerModel = HammerModel(p, hammer, "sledgehammer_01", 0.26f, new Vector3(0f, -0.0565f, -0.135f));
            if (hammerModel != null)
            {
                foreach (float xs in new[] { -1f, 1f })
                    B.Part(hammerAsm, PrimitiveType.Cube, "Hammer Upright", new Vector3(xs * 0.028f, 0.065f, 0.135f), new Vector3(0.008f, 0.11f, 0.022f), steel, default, false);
                B.Part(hammerAsm, PrimitiveType.Cube, "Hammer Base", new Vector3(0f, 0.024f, 0.135f), new Vector3(0.064f, 0.008f, 0.022f), steel, default, false);
                B.Part(hammerAsm, PrimitiveType.Cube, "Cam Motor", new Vector3(-0.052f, 0.11f, 0.135f), new Vector3(0.04f, 0.04f, 0.035f), dark, default, false);
                B.Part(hammer, PrimitiveType.Cylinder, "Axle", Vector3.zero, new Vector3(0.016f, 0.036f, 0.016f), bright, new Vector3(0f, 0f, 90f), false);
                float handleY = hammer.InverseTransformPoint(Bounds(hammerModel).center).y;
                B.Part(hammer, PrimitiveType.Cube, "Clamp", new Vector3(0f, 0.5f * (handleY - 0.004f), 0f), new Vector3(0.03f, Mathf.Abs(handleY) + 0.02f, 0.014f), steel, default, false);
            }
            else
            {
                B.Part(hammerAsm, PrimitiveType.Cube, "Hammer Post", new Vector3(0f, 0.065f, 0.135f), new Vector3(0.022f, 0.09f, 0.022f), steel, default, false);
                B.Part(hammerAsm, PrimitiveType.Cube, "Cam Motor", new Vector3(0f, 0.11f, 0.152f), new Vector3(0.045f, 0.045f, 0.03f), dark, default, false);
                B.Part(hammer, PrimitiveType.Cylinder, "Axle", Vector3.zero, new Vector3(0.022f, 0.016f, 0.022f), bright, new Vector3(0f, 0f, 90f), false);
                B.Part(hammer, PrimitiveType.Cube, "Arm", new Vector3(0f, 0f, -0.0675f), new Vector3(0.014f, 0.014f, 0.135f),
                    Soft(p, "Hammer Handle", new Color(0.7f, 0.5f, 0.3f), "grain", 1, 1, 0.3f), default, false);
                B.Part(hammer, PrimitiveType.Cylinder, "Head", new Vector3(0f, -0.039f, -0.135f), new Vector3(0.042f, 0.035f, 0.042f), bright, default, false);
                B.Part(hammer, PrimitiveType.Cylinder, "Head Band", new Vector3(0f, -0.022f, -0.135f), new Vector3(0.044f, 0.007f, 0.044f), red, default, false);
            }
            hammerAsm.gameObject.SetActive(false);

            // machine on the plate (continuous vibration): a housing with an eccentric rotor on top
            var machAsm = B.Pivot(rigRoot, "Machine Assembly", Vector3.zero);
            var machine = B.Pivot(machAsm, "Machine", new Vector3(0f, 0.036f, 0f));
            B.Part(machine, PrimitiveType.Cube, "Feet", new Vector3(0f, 0.003f, 0f), new Vector3(0.1f, 0.006f, 0.08f), rubber, default, false);
            B.Part(machine, PrimitiveType.Cube, "Body", new Vector3(0f, 0.025f, 0f), new Vector3(0.09f, 0.05f, 0.07f),
                Soft(p, "Machine Body", new Color(0.93f, 0.5f, 0.1f), null, 1, 1, 0.35f), default, false);
            B.Part(machine, PrimitiveType.Cube, "Lid", new Vector3(0f, 0.0515f, 0f), new Vector3(0.094f, 0.003f, 0.074f), dark, default, false);
            for (int k = 0; k < 3; k++) // vents on the two long sides, as on the monitor's icon
                foreach (float zs in new[] { -1f, 1f })
                    B.Part(machine, PrimitiveType.Cube, "Vent", new Vector3(0f, 0.014f + 0.011f * k, zs * 0.0352f), new Vector3(0.056f, 0.004f, 0.001f), dark, default, false);
            B.Part(machine, PrimitiveType.Cylinder, "Shaft", new Vector3(0f, 0.056f, 0f), new Vector3(0.012f, 0.006f, 0.012f), dark, default, false);
            var rotor = B.Pivot(machine, "Rotor", new Vector3(0f, 0.062f, 0f));
            B.Part(rotor, PrimitiveType.Cylinder, "Disc", Vector3.zero, new Vector3(0.055f, 0.004f, 0.055f), bright, default, false);
            B.Part(rotor, PrimitiveType.Cube, "Weight", new Vector3(0.018f, 0.008f, 0f), new Vector3(0.016f, 0.012f, 0.012f), red, default, false);
            machAsm.gameObject.SetActive(false);

            var rigLight = new GameObject("Rig Light").AddComponent<Light>();
            rigLight.transform.SetParent(rigRoot, false);
            rigLight.transform.localPosition = new Vector3(0.25f, 0.7f, 0.35f);
            rigLight.type = LightType.Point;
            rigLight.range = 2f;
            rigLight.intensity = 1.6f;
            rigLight.shadows = LightShadows.None;
            rigLight.cullingMask = RigMask;
            var eventView = B.Pivot(rigRoot, "Event View", new Vector3(0.38f, 0.1f, 0f));
            eventView.rotation = Quaternion.LookRotation(rigRoot.TransformPoint(new Vector3(0f, 0.045f, 0f)) - eventView.position, rigRoot.up);
            SetLayer(rigRoot, EventLayer);
            plate.gameObject.layer = EventStudyRig.PlateLayer;

            // ---------------------------------------------------------------- XR rig and hands
            var cam = B.CreateRig();
            var xr = cam.transform.root;
            if (xr == cam.transform)
            {
                var body = new GameObject("Viewer Body").transform;
                cam.transform.SetParent(body, true);
                xr = body;
            }
            xr.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var mb in xr.GetComponentsInChildren<MonoBehaviour>(true))
                if (mb != null && mb.GetType().Name == "JumpProvider")
                {
                    mb.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(mb);
                }
            cam.transform.position = new Vector3(0f, EyeHeight, 0f);
#if HAPTICLENS_XRI3
            var hider = xr.gameObject.AddComponent<XRControllerVisualHider>();
            hider.hideControllers = true;
            hider.showHandMarker = false;
#endif

            // left bench: drop button with cue lamp and status label
            var device = B.Pivot(env, "Drop Button", new Vector3(-side, BenchTop, 0.22f), new Vector3(0f, 90f, 0f));
            B.Part(device, PrimitiveType.Cube, "Base Plate", new Vector3(0f, 0.003f, 0f), new Vector3(0.15f, 0.006f, 0.13f), standM, default, false);
            B.Part(device, PrimitiveType.Cube, "Housing", new Vector3(0f, 0.025f, 0f), new Vector3(0.13f, 0.05f, 0.11f), Soft(p, "Button Housing", new Color(0.95f, 0.72f, 0.12f), null, 1, 1, 0.35f), default, false);
            B.Part(device, PrimitiveType.Cylinder, "Button Collar", new Vector3(0f, 0.052f, -0.012f), new Vector3(0.066f, 0.003f, 0.066f), standM, default, false);
            var cap = B.Part(device, PrimitiveType.Cylinder, "Button Cap", new Vector3(0f, 0.06f, -0.012f), new Vector3(0.055f, 0.012f, 0.055f), Soft(p, "Button Cap", new Color(0.82f, 0.13f, 0.1f), null, 1, 1, 0.5f), default, false).transform;
            var cueLamp = B.Part(device, PrimitiveType.Sphere, "Cue Lamp", new Vector3(0f, 0.06f, 0.04f), Vector3.one * 0.026f, LampMat("Lamp", Color.gray), default, false).GetComponent<Renderer>();
            var leftTarget = B.Pivot(env, "Left Hand Target", device.position + new Vector3(0f, 0.1f, 0f));
            var statusAnchor = B.Pivot(env, "Status Anchor", device.position + new Vector3(0.05f, 0.3f, 0.12f));
            statusAnchor.rotation = Quaternion.LookRotation(statusAnchor.position - new Vector3(0f, EyeHeight, 0f));

            // right bench: tool rest (the hand holds the tool above it)
            var rest = B.Pivot(env, "Tool Rest", new Vector3(side, BenchTop, 0.22f));
            B.Part(rest, PrimitiveType.Cube, "Cradle", new Vector3(0f, 0.02f, 0f), new Vector3(0.12f, 0.04f, 0.18f), Soft(p, "Rubber Mat", new Color(0.12f, 0.13f, 0.14f), null, 1, 1, 0.1f), default, false);
            var rightTarget = B.Pivot(env, "Right Hand Target", rest.position + new Vector3(0f, 0.15f, 0f));

            var rightAnchor = new GameObject("Right Hand Anchor").transform;
            rightAnchor.position = rightTarget.position;
            var rightDriver = rightAnchor.gameObject.AddComponent<HandAnchorDriver>();
            rightDriver.vrHandName = "Right Controller";
            rightDriver.visual = RegionScenarioBuilder.BuildHandModel(p, rightAnchor, "Right Hand Model", 0.02f, false).gameObject;
            var leftAnchor = new GameObject("Left Hand Anchor").transform;
            leftAnchor.position = leftTarget.position;
            var leftDriver = leftAnchor.gameObject.AddComponent<HandAnchorDriver>();
            leftDriver.vrHandName = "Left Controller";
            leftDriver.visual = RegionScenarioBuilder.BuildHandModel(p, leftAnchor, "Left Hand Model", 0.02f, true).gameObject;

            // ---------------------------------------------------------------- power tool in the right hand (layer 30)
            // hand frame: handle along +y through the origin, the hand reaches along +z, back of the hand at +x
            var tool = B.Pivot(rightAnchor, "Power Tool", Vector3.zero);
            var toolBody = M(p, "Tool Body", new Color(0.15f, 0.55f, 0.75f), "checker", 3, 3);
            var grip = M(p, "Tool Grip", new Color(0.14f, 0.14f, 0.16f), "checker", 2, 4);
            B.Part(tool, PrimitiveType.Cylinder, "Handle", Vector3.zero, new Vector3(0.04f, 0.06f, 0.044f), grip, default, false);
            B.Part(tool, PrimitiveType.Cube, "Battery", new Vector3(0f, -0.075f, 0.01f), new Vector3(0.06f, 0.035f, 0.085f), M(p, "Tool Battery", new Color(0.2f, 0.2f, 0.22f), "noise"), default, false);
            B.Part(tool, PrimitiveType.Cube, "Trigger", new Vector3(0f, 0.035f, 0.03f), new Vector3(0.012f, 0.025f, 0.012f), grip, default, false);
            var housing = B.Pivot(tool, "Motor Housing", new Vector3(0f, 0.085f, 0.02f));
            B.Part(housing, PrimitiveType.Cylinder, "Shell", Vector3.zero, new Vector3(0.066f, 0.075f, 0.066f), toolBody, B.AlongZ, false);
            B.Part(housing, PrimitiveType.Cube, "Vents", new Vector3(0f, 0.031f, -0.035f), new Vector3(0.04f, 0.008f, 0.05f), grip, default, false);
            var fly = B.Pivot(housing, "Flywheel", new Vector3(0f, 0f, 0.088f));
            B.Part(fly, PrimitiveType.Cylinder, "Disc", Vector3.zero, new Vector3(0.06f, 0.01f, 0.06f), M(p, "Flywheel", new Color(0.75f, 0.76f, 0.78f), "checker", 4, 4), B.AlongZ, false);
            B.Part(fly, PrimitiveType.Cube, "Marker", new Vector3(0f, 0.02f, 0.011f), new Vector3(0.008f, 0.02f, 0.004f), M(p, "Marker Red", new Color(0.85f, 0.15f, 0.1f), "plain"), default, false);
            var handView = B.Pivot(tool, "Hand View", new Vector3(0.22f, 0.09f, 0.05f));
            handView.rotation = Quaternion.LookRotation(tool.TransformPoint(new Vector3(0f, 0.085f, 0.05f)) - handView.position, tool.up);
            SetLayer(tool, HandLayer);

            // ---------------------------------------------------------------- study components
            var sys = new GameObject("Event Study");
            var rig = sys.AddComponent<EventStudyRig>();
            rig.head = cam;
            rig.leftHand = leftAnchor;
            rig.rightHand = rightAnchor;
            rig.leftTarget = leftTarget;
            rig.rightTarget = rightTarget;
            rig.fixation = fixation;
            rig.plateRig = rigRoot;
            rig.plate = plate;
            rig.ball = ball;
            rig.ballRestY = 0.056f;
            rig.hopperFlap = flap;
            rig.pendulum = pendulum;
            rig.pendulumAssembly = pendAsm.gameObject;
            rig.latch = latch;
            rig.autoArm = arm;
            rig.autoLamp = autoLamp;
            rig.ballAssembly = ballAsm.gameObject;
            rig.hammerAssembly = hammerAsm.gameObject;
            rig.hammer = hammer;
            rig.machineAssembly = machAsm.gameObject;
            rig.machine = machine;
            rig.machineRotor = rotor;
            rig.frontMount = mounts[0];
            rig.rearMount = mounts[1];
            rig.frontBridge = bridges[0];
            rig.rearBridge = bridges[1];
            rig.frontStand = stands[0];
            rig.rearStand = stands[1];
            rig.tool = tool;
            rig.motorHousing = housing;
            rig.flywheel = fly;
            rig.flywheelAxis = Vector3.forward;
            rig.buttonCap = cap;
            rig.cueLamp = cueLamp;
            rig.triggerDevice = device.gameObject;
            rig.markerCueLamp = markerCue;
            rig.statusAnchor = statusAnchor;
            // a short knock (about 60 ms of plate motion) rather than a long ring
            rig.plateRingHz = 9f;
            rig.plateRingTau = 0.06f;
            rig.ballRestitution = 0.25f;

            var haptics = sys.AddComponent<EventStudyHaptics>();
            haptics.handView = handView;
            haptics.eventView = eventView;
            haptics.handLayer = HandLayer;
            haptics.eventLayer = EventLayer;
            haptics.handFov = 50f;
            haptics.eventFov = 40f;
            // lowest latency: one-frame kernel, every display frame, same-frame readback
            haptics.analysis.accelKernel = AccelKernel.SecondDifference;
            haptics.everyFrame = true;
            haptics.immediateReadback = true;
            haptics.fftShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensFFT.compute");
            haptics.motionShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensMotion.compute");
            haptics.outputs.Clear();
#if HAPTICLENS_XRI3
            haptics.outputs.Add(sys.AddComponent<XRIHapticPlayerOutput>());
#else
            haptics.outputs.Add(sys.AddComponent<XRControllerHapticOutput>());
#endif
            haptics.rightHandOutput = true;
            haptics.leftHandOutput = false;
            haptics.envToLeftHand = true; // the impact reaches both hands, the tool only the right
            haptics.gain = 0.5f; // two normalised channels can coincide at full amplitude in Sum

            var exp = sys.AddComponent<EventStudyExperiment>();
            exp.rig = rig;
            exp.haptics = haptics;
            exp.colorMaterial = LampMat("Panel Color", Color.white);
            exp.monitor = monitor;
            exp.mode = EventStudyExperiment.Mode.RearPilot;
            exp.practice = false;
            exp.baselineSec = 0.83f; // the cue lamp lights soon after the start (was 2.5 s)

            // desktop only (off with a headset): looking at the fixation target
            var viewer = sys.AddComponent<ScriptedViewer>();
            viewer.viewCamera = cam;
            viewer.body = xr;
            viewer.eyeOffset = new Vector3(0f, EyeHeight, 0f);
            viewer.swayDeg = 0f;
            viewer.loopSec = 1000f;
            viewer.keys = new[] { new ScriptedViewer.GazeKey(0f, 0f, 22f) };

            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.SaveScene(scene, ScenePath);
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(x => x.path == ScenePath))
            {
                scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }
            AssetDatabase.SaveAssets();
            EventStudyAutoBuild.MarkBuilt();
            Debug.Log($"[HapticLens] Event study scene built: {ScenePath}");
        }

        // ------------------------------------------------------------------ helpers

        static Material M(B.Palette p, string name, Color c, string pattern = "noise", float tx = 1f, float ty = 1f) =>
            p.Mat("Evt " + name, c, pattern, new Vector2(tx, ty));

        /// <summary>A plain or softly textured material for the parts no phase image shows (room, benches, stands,
        /// hammer, machine). kind: null plain, "tiles" a tile with a thin joint, "grain" fine wood grain.</summary>
        static Material Soft(B.Palette p, string name, Color c, string kind, float tx, float ty, float gloss)
        {
            var m = p.Mat("Evt " + name, c, "plain", Vector2.one);
            if (kind != null)
            {
                m.mainTexture = SoftTexture(kind);
                m.mainTextureScale = new Vector2(tx, ty);
            }
            m.SetFloat("_Glossiness", gloss);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Texture2D SoftTexture(string kind)
        {
            string path = $"Assets/HapticLens/Demo/Generated/EvtTex_{kind}.png";
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (float)x / n * 2f * Mathf.PI, w = (float)y / n * 2f * Mathf.PI, v;
                    if (kind == "tiles") v = x < 2 || y < 2 ? 0.8f : 0.97f + 0.03f * Mathf.Sin(u) * Mathf.Sin(w);
                    else v = 0.95f + 0.03f * Mathf.Sin(9f * w) + 0.02f * Mathf.Sin(23f * w + 1.3f); // straight streaks, repeats without a seam
                    byte b = (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);
                    px[y * n + x] = new Color32(b, b, b, 255);
                }
            tex.SetPixels32(px);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.filterMode = FilterMode.Trilinear;
            imp.mipmapEnabled = true;
            imp.anisoLevel = 8;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ------------------------------------------------------------------ free CC0 assets (Poly Haven)

        static Texture2D PolyTexture(string path, bool normal)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return null;
            var want = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != want || imp.anisoLevel != 8 || imp.maxTextureSize != 1024)
            {
                imp.textureType = want;
                imp.anisoLevel = 8;
                imp.maxTextureSize = 1024;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static string PolyFile(string dir, string key)
        {
            if (!Directory.Exists(dir)) return null;
            foreach (var f in Directory.GetFiles(dir))
                if (!f.EndsWith(".meta") && Path.GetFileName(f).Contains(key)) return f.Replace('\\', '/');
            return null;
        }

        /// <summary>A Standard material with the colour and normal map of a Poly Haven texture set, null when the set
        /// is not in the project.</summary>
        static Material Surface(B.Palette p, string name, string set, Color tint, Vector2 tiling, float gloss) =>
            PolyMaterial(p, name, $"{PolyDir}/Textures/{set}", tint, tiling, gloss);

        static Material PolyMaterial(B.Palette p, string name, string dir, Color tint, Vector2 tiling, float gloss)
        {
            string diff = PolyFile(dir, "_diff_");
            var d = diff != null ? PolyTexture(diff, false) : null;
            if (d == null) return null;
            var m = p.Mat("Evt " + name, tint, "plain", Vector2.one);
            m.mainTexture = d;
            m.mainTextureScale = tiling;
            string nor = PolyFile(dir, "_nor_gl_");
            var n = nor != null ? PolyTexture(nor, true) : null;
            if (n != null)
            {
                m.SetTexture("_BumpMap", n);
                m.EnableKeyword("_NORMALMAP");
            }
            string emi = PolyFile(dir, "_emission_");
            var e = emi != null ? PolyTexture(emi, false) : null;
            if (e != null)
            {
                m.SetTexture("_EmissionMap", e);
                m.SetColor("_EmissionColor", Color.white);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            m.SetFloat("_Glossiness", gloss);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Bounds Bounds(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>A copy of a Poly Haven model with its own material, null when the model is not in the project.</summary>
        static GameObject PolyModel(B.Palette p, string asset, float gloss, bool shadows, bool readable = false)
        {
            string dir = $"{PolyDir}/Models/{asset}", path = $"{dir}/{asset}.fbx";
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null) return null;
            if (imp.materialImportMode != ModelImporterMaterialImportMode.None || imp.importCameras || imp.importLights || imp.isReadable != readable)
            {
                imp.materialImportMode = ModelImporterMaterialImportMode.None;
                imp.importCameras = imp.importLights = imp.importAnimation = false;
                imp.isReadable = readable;
                imp.SaveAndReimport();
            }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var mat = PolyMaterial(p, "Poly " + asset, dir, new Color(0.85f, 0.85f, 0.85f), Vector2.one, gloss); // the room's light is strong: white tops would burn out
            if (prefab == null || mat == null) return null;
            var go = UnityEngine.Object.Instantiate(prefab);
            go.name = asset;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
                r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }
            foreach (var c in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(c);
            return go;
        }

        /// <summary>Places a Poly Haven model by its bounding box: the point <paramref name="anchor"/> of the box (0..1
        /// on each axis, after turning by <paramref name="euler"/>) comes to <paramref name="at"/> in the parent.</summary>
        static Transform Prop(B.Palette p, Transform parent, string asset, Vector3 at, Vector3 anchor, Vector3 euler, float scale = 1f, float gloss = 0.3f, bool shadows = true, string part = null)
        {
            var go = PolyModel(p, asset, gloss, shadows);
            if (go == null) return null;
            if (part != null) // only the part of the model whose name ends like this
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                    if (r != null && !r.name.EndsWith(part)) UnityEngine.Object.DestroyImmediate(r.gameObject);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(euler) * go.transform.rotation);
            go.transform.localScale *= scale;
            var b = Bounds(go.transform);
            go.transform.position -= b.min + Vector3.Scale(anchor, b.size);
            var holder = B.Pivot(parent, asset, at);
            go.transform.SetParent(holder, false);
            Debug.Log($"[EventStudyBuilder] {asset}: {b.size.x:0.00} x {b.size.y:0.00} x {b.size.z:0.00} m, {Triangles(go)} triangles");
            return holder;
        }

        static int Triangles(GameObject go)
        {
            int n = 0;
            foreach (var f in go.GetComponentsInChildren<MeshFilter>()) if (f.sharedMesh != null) n += f.sharedMesh.triangles.Length / 3;
            return n;
        }

        /// <summary>A hammer model under the hammer's pivot: the handle along +z, the head hanging down at the -z end,
        /// its lower face centred on <paramref name="face"/> (pivot space). The model's own axes are found from its
        /// shape: the longest axis is the handle, the end that is wider across is the head.</summary>
        static Transform HammerModel(B.Palette p, Transform pivot, string asset, float scale, Vector3 face)
        {
            var go = PolyModel(p, asset, 0.35f, false, true);
            if (go == null) return null;
            go.transform.SetPositionAndRotation(Vector3.zero, go.transform.rotation);
            go.transform.localScale *= scale;
            var pts = new List<Vector3>();
            foreach (var f in go.GetComponentsInChildren<MeshFilter>())
                foreach (var v in f.sharedMesh.vertices) pts.Add(f.transform.TransformPoint(v));
            var b = Bounds(go.transform);
            int a = b.size.x > b.size.y && b.size.x > b.size.z ? 0 : b.size.y > b.size.z ? 1 : 2; // handle axis
            int h = a == 0 ? (b.size.y > b.size.z ? 1 : 2) : a == 1 ? (b.size.x > b.size.z ? 0 : 2) : (b.size.x > b.size.y ? 0 : 1); // head axis
            float lo = float.MaxValue, hi = float.MinValue, loMin = float.MaxValue, loMax = float.MinValue, hiMin = float.MaxValue, hiMax = float.MinValue;
            foreach (var v in pts)
            {
                float t = (v[a] - b.min[a]) / b.size[a];
                if (t < 0.12f) { loMin = Mathf.Min(loMin, v[h]); loMax = Mathf.Max(loMax, v[h]); }
                if (t > 0.88f) { hiMin = Mathf.Min(hiMin, v[h]); hiMax = Mathf.Max(hiMax, v[h]); }
                lo = Mathf.Min(lo, v[a]);
                hi = Mathf.Max(hi, v[a]);
            }
            bool headHigh = hiMax - hiMin > loMax - loMin;
            Vector3 handle = Vector3.zero, head = Vector3.zero;
            handle[a] = headHigh ? 1f : -1f; // points to the head end
            head[h] = 1f;
            // the head end goes to -z, the head's long axis to y
            var turn = Quaternion.LookRotation(Vector3.back, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(handle, head));
            go.transform.rotation = turn * go.transform.rotation;
            b = Bounds(go.transform);
            // the head's thickness along the handle: the extent of the points near the lower face
            float zMin = float.MaxValue, zMax = float.MinValue;
            foreach (var f in go.GetComponentsInChildren<MeshFilter>())
                foreach (var v in f.sharedMesh.vertices)
                {
                    var w = f.transform.TransformPoint(v);
                    if (w.y < b.min.y + 0.1f * b.size.y) { zMin = Mathf.Min(zMin, w.z); zMax = Mathf.Max(zMax, w.z); }
                }
            go.transform.position -= new Vector3(b.center.x, b.min.y, 0.5f * (zMin + zMax));
            var holder = B.Pivot(pivot, "Hammer Model", face);
            go.transform.SetParent(holder, false);
            Debug.Log($"[EventStudyBuilder] {asset}: {b.size.x:0.000} x {b.size.y:0.000} x {b.size.z:0.000} m, head {zMax - zMin:0.000} thick");
            return holder;
        }

        /// <summary>Lets a room surface give off a part of its own colour, as if lit by the ceiling lamps.</summary>
        static Material Glow(Material m, float k)
        {
            if (m.mainTexture != null) m.SetTexture("_EmissionMap", m.mainTexture);
            m.SetColor("_EmissionColor", m.color * k);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(m);
            return m;
        }

        static void NoShadow(GameObject go) => go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        /// <summary>Unlit colour material (lamps and the panel: their colour is set per renderer).</summary>
        static Material LampMat(string name, Color c)
        {
            string path = $"Assets/HapticLens/Demo/Generated/Evt {name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            m = new Material(Shader.Find("Unlit/Color")) { name = "Evt " + name, color = c };
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        static void BenchBlock(Transform parent, string name, Vector3 floorCentre, Vector2 size, Material top, Material cabinet)
        {
            var t = B.Pivot(parent, name, floorCentre);
            B.Part(t, PrimitiveType.Cube, "Top", new Vector3(0f, BenchTop - 0.02f, 0f), new Vector3(size.x, 0.04f, size.y), top, default, false);
            B.Part(t, PrimitiveType.Cube, "Cabinet", new Vector3(0f, (BenchTop - 0.04f) / 2f, 0f), new Vector3(size.x - 0.04f, BenchTop - 0.04f, size.y - 0.04f), cabinet, default, false);
        }

        static void SetLayer(Transform root, int layer)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.gameObject.layer != UiLayer) t.gameObject.layer = layer;
        }
    }

    /// <summary>
    /// Builds the event study scene when it is missing or older than <see cref="EventStudyBuilder.BuildVersion"/>
    /// (marker in Library/), once the editor has loaded the scripts. Never in play mode or batch mode.
    /// </summary>
    [InitializeOnLoad]
    public static class EventStudyAutoBuild
    {
        const string Marker = "Library/HapticLensEventStudy.version";

        static EventStudyAutoBuild()
        {
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += TryBuild;
        }

        static int BuiltVersion()
        {
            try { return File.Exists(Marker) && int.TryParse(File.ReadAllText(Marker).Trim(), out int v) ? v : 0; }
            catch { return 0; }
        }

        public static void MarkBuilt()
        {
            try { File.WriteAllText(Marker, EventStudyBuilder.BuildVersion.ToString()); }
            catch (IOException e) { Debug.LogWarning($"[HapticLens] Could not write {Marker}: {e.Message}"); }
        }

        static void TryBuild()
        {
            if (BuiltVersion() >= EventStudyBuilder.BuildVersion && File.Exists(EventStudyBuilder.ScenePath)) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryBuild;
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.Log("[HapticLens] The event study scene is out of date: run HapticLens > Event Study > Build Scene.");
                MarkBuilt();
                return;
            }
            string open = EditorSceneManager.GetActiveScene().path;
            Debug.Log($"[HapticLens] Building the event study scene (version {EventStudyBuilder.BuildVersion}).");
            EventStudyBuilder.Build();
            if (!string.IsNullOrEmpty(open) && File.Exists(open))
                EditorSceneManager.OpenScene(open, OpenSceneMode.Single);
        }
    }
}
