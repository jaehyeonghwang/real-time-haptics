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
        public const int BuildVersion = 9;
        public const string ScenePath = "Assets/HapticLens/Scenarios/EventStudy.unity";
        const int HandLayer = 30, EventLayer = 29, UiLayer = 5;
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
            sun.cullingMask = ~(1 << EventLayer); // the rig has its own light (it moves with the rig)
            sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.46f, 0.47f, 0.5f);

            var env = new GameObject("Environment").transform;
            var floorM = M(p, "Floor", new Color(0.4f, 0.41f, 0.43f), "checker", 8, 8);
            var wallM = M(p, "Wall", new Color(0.66f, 0.67f, 0.69f), "noise", 3, 1);
            var topM = M(p, "Bench Top", new Color(0.6f, 0.47f, 0.33f), "noise", 3, 1);
            var cabM = M(p, "Bench Cabinet", new Color(0.33f, 0.36f, 0.4f), "noise", 2, 1);
            var standM = M(p, "Pedestal", new Color(0.24f, 0.27f, 0.3f), "noise", 1, 3);
            B.Part(env, PrimitiveType.Cube, "Floor", new Vector3(0f, -0.05f, 0f), new Vector3(6f, 0.1f, 6f), floorM);
            B.Part(env, PrimitiveType.Cube, "Wall Front", new Vector3(0f, 1.5f, 3f), new Vector3(6f, 3f, 0.1f), wallM, default, false);
            B.Part(env, PrimitiveType.Cube, "Wall Back", new Vector3(0f, 1.5f, -3f), new Vector3(6f, 3f, 0.1f), wallM, default, false);
            B.Part(env, PrimitiveType.Cube, "Wall Left", new Vector3(-3f, 1.5f, 0f), new Vector3(0.1f, 3f, 6f), wallM, default, false);
            B.Part(env, PrimitiveType.Cube, "Wall Right", new Vector3(3f, 1.5f, 0f), new Vector3(0.1f, 3f, 6f), wallM, default, false);

            // ---------------------------------------------------------------- bench ring with a gap in front and behind
            var bench = B.Pivot(env, "Bench", Vector3.zero);
            const float zRow = 0.75f, depth = 0.3f, gap = 0.2f, outer = 0.65f, side = 0.5f;
            foreach (float zs in new[] { 1f, -1f })
            {
                string row = zs > 0 ? "Front" : "Rear";
                foreach (float xs in new[] { -1f, 1f })
                    BenchBlock(bench, $"{row} {(xs < 0 ? "Left" : "Right")}", new Vector3(xs * (gap + outer) / 2f, 0f, zs * zRow),
                        new Vector2(outer - gap, depth), topM, cabM);
            }
            foreach (float xs in new[] { -1f, 1f })
                BenchBlock(bench, xs < 0 ? "Left" : "Right", new Vector3(xs * side, 0f, 0f), new Vector2(depth, 2f * zRow - depth), topM, cabM);

            // the gap is closed by a bridge (connected) or holds a free-standing pedestal (disconnected)
            var bridges = new GameObject[2];
            var stands = new GameObject[2];
            var mounts = new Transform[2];
            for (int k = 0; k < 2; k++)
            {
                float zs = k == 0 ? 1f : -1f;
                string row = k == 0 ? "Front" : "Rear";
                var bridge = B.Pivot(bench, $"{row} Bridge", new Vector3(0f, 0f, zs * zRow));
                B.Part(bridge, PrimitiveType.Cube, "Top", new Vector3(0f, BenchTop - 0.02f, 0f), new Vector3(2f * gap + 0.02f, 0.04f, depth), topM, default, false);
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

            // fixation target behind the front gap: looking at it keeps the front rig in view
            var fixBoard = B.Pivot(env, "Fixation Board", new Vector3(0f, 0f, zRow + 0.2f));
            B.Part(fixBoard, PrimitiveType.Cube, "Post", new Vector3(0f, BenchTop + 0.1f, 0f), new Vector3(0.03f, 0.2f, 0.03f), cabM, default, false);
            B.Part(fixBoard, PrimitiveType.Cube, "Board", new Vector3(0f, BenchTop + 0.24f, 0f), new Vector3(0.16f, 0.12f, 0.012f), M(p, "Fixation Board", new Color(0.92f, 0.92f, 0.9f), "plain"), default, false);
            var fixation = B.Part(fixBoard, PrimitiveType.Cylinder, "Fixation", new Vector3(0f, BenchTop + 0.24f, -0.008f), new Vector3(0.035f, 0.002f, 0.035f),
                LampMat("Fixation", new Color(0.95f, 0.3f, 0.2f)), B.AlongZ, false).transform;
            // cue lamp used when the drop button is hidden: on the board right of the marker, in view while looking at it
            var markerCue = B.Part(fixBoard, PrimitiveType.Sphere, "Marker Cue Lamp", new Vector3(0.055f, BenchTop + 0.24f, -0.012f), Vector3.one * 0.025f,
                LampMat("Lamp", Color.gray), default, false).GetComponent<Renderer>();
            markerCue.gameObject.SetActive(false);

            // experiment 2: a monitor just in front of the fixation board (it covers the board): source icon and countdown
            var monitorRoot = B.Pivot(env, "Front Monitor", new Vector3(0f, BenchTop + 0.26f, zRow + 0.2f - 0.03f));
            B.Part(monitorRoot, PrimitiveType.Cube, "Bezel", Vector3.zero, new Vector3(0.30f, 0.22f, 0.015f), M(p, "Monitor Bezel", new Color(0.12f, 0.12f, 0.13f), "plain"), default, false);
            B.Part(monitorRoot, PrimitiveType.Quad, "Screen", new Vector3(0f, 0f, -0.0085f), new Vector3(0.27f, 0.19f, 1f), LampMat("Monitor Screen", new Color(0.05f, 0.06f, 0.08f)), default, false);
            var iconMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/HapticLens/Demo/Generated/Evt Monitor Icon.mat");
            if (iconMat == null)
            {
                iconMat = new Material(Shader.Find("Unlit/Transparent")) { name = "Evt Monitor Icon" };
                AssetDatabase.CreateAsset(iconMat, "Assets/HapticLens/Demo/Generated/Evt Monitor Icon.mat");
            }
            var iconQuad = B.Part(monitorRoot, PrimitiveType.Quad, "Icon", new Vector3(0f, 0.025f, -0.0095f), new Vector3(0.11f, 0.11f, 1f), iconMat, default, false).GetComponent<Renderer>();
            var countAnchor = B.Pivot(monitorRoot, "Countdown Anchor", new Vector3(0f, -0.062f, -0.0095f));
            var monitor = monitorRoot.gameObject.AddComponent<EventStudyMonitor>();
            monitor.icon = iconQuad;
            monitor.countAnchor = countAnchor;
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

            // motor-driven hammer (repeated impact): a cam motor on a post lifts the arm and lets the head drop onto the
            // centre of the plate; the head rests on the plate between events
            var hammerAsm = B.Pivot(rigRoot, "Hammer Assembly", Vector3.zero);
            B.Part(hammerAsm, PrimitiveType.Cube, "Hammer Post", new Vector3(0f, 0.065f, 0.135f), new Vector3(0.022f, 0.09f, 0.022f), steel, default, false);
            B.Part(hammerAsm, PrimitiveType.Cube, "Cam Motor", new Vector3(0f, 0.11f, 0.152f), new Vector3(0.045f, 0.045f, 0.03f), dark, default, false);
            var hammer = B.Pivot(hammerAsm, "Hammer", new Vector3(0f, 0.11f, 0.135f));
            B.Part(hammer, PrimitiveType.Cube, "Arm", new Vector3(0f, 0f, -0.0675f), new Vector3(0.012f, 0.012f, 0.135f), steel, default, false);
            B.Part(hammer, PrimitiveType.Cube, "Head", new Vector3(0f, -0.039f, -0.135f), new Vector3(0.035f, 0.07f, 0.035f),
                M(p, "Hammer Head", new Color(0.6f, 0.22f, 0.16f), "checker", 2, 3), default, false);
            hammerAsm.gameObject.SetActive(false);

            // machine on the plate (continuous vibration): a box with an eccentric rotor on top
            var machAsm = B.Pivot(rigRoot, "Machine Assembly", Vector3.zero);
            var machine = B.Pivot(machAsm, "Machine", new Vector3(0f, 0.036f, 0f));
            B.Part(machine, PrimitiveType.Cube, "Feet", new Vector3(0f, 0.003f, 0f), new Vector3(0.1f, 0.006f, 0.08f), rubber, default, false);
            B.Part(machine, PrimitiveType.Cube, "Body", new Vector3(0f, 0.025f, 0f), new Vector3(0.09f, 0.05f, 0.07f),
                M(p, "Machine Body", new Color(0.9f, 0.55f, 0.12f), "checker", 3, 2), default, false);
            B.Part(machine, PrimitiveType.Cylinder, "Shaft", new Vector3(0f, 0.056f, 0f), new Vector3(0.012f, 0.006f, 0.012f), dark, default, false);
            var rotor = B.Pivot(machine, "Rotor", new Vector3(0f, 0.062f, 0f));
            B.Part(rotor, PrimitiveType.Cylinder, "Disc", Vector3.zero, new Vector3(0.055f, 0.004f, 0.055f), M(p, "Rotor Disc", new Color(0.75f, 0.76f, 0.78f), "checker", 4, 4), default, false);
            B.Part(rotor, PrimitiveType.Cube, "Weight", new Vector3(0.018f, 0.008f, 0f), new Vector3(0.016f, 0.012f, 0.012f), M(p, "Rotor Weight", new Color(0.85f, 0.15f, 0.1f), "plain"), default, false);
            machAsm.gameObject.SetActive(false);

            var rigLight = new GameObject("Rig Light").AddComponent<Light>();
            rigLight.transform.SetParent(rigRoot, false);
            rigLight.transform.localPosition = new Vector3(0.25f, 0.7f, 0.35f);
            rigLight.type = LightType.Point;
            rigLight.range = 2f;
            rigLight.intensity = 1.6f;
            rigLight.shadows = LightShadows.None;
            rigLight.cullingMask = 1 << EventLayer;
            var eventView = B.Pivot(rigRoot, "Event View", new Vector3(0.38f, 0.1f, 0f));
            eventView.rotation = Quaternion.LookRotation(rigRoot.TransformPoint(new Vector3(0f, 0.045f, 0f)) - eventView.position, rigRoot.up);
            SetLayer(rigRoot, EventLayer);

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
            B.Part(device, PrimitiveType.Cube, "Housing", new Vector3(0f, 0.025f, 0f), new Vector3(0.13f, 0.05f, 0.11f), M(p, "Button Housing", new Color(0.95f, 0.75f, 0.15f), "noise"), default, false);
            var cap = B.Part(device, PrimitiveType.Cylinder, "Button Cap", new Vector3(0f, 0.06f, -0.012f), new Vector3(0.055f, 0.012f, 0.055f), M(p, "Button Cap", new Color(0.8f, 0.12f, 0.1f), "plain"), default, false).transform;
            var cueLamp = B.Part(device, PrimitiveType.Sphere, "Cue Lamp", new Vector3(0f, 0.06f, 0.04f), Vector3.one * 0.026f, LampMat("Lamp", Color.gray), default, false).GetComponent<Renderer>();
            var leftTarget = B.Pivot(env, "Left Hand Target", device.position + new Vector3(0f, 0.1f, 0f));
            var statusAnchor = B.Pivot(env, "Status Anchor", device.position + new Vector3(0.05f, 0.3f, 0.12f));
            statusAnchor.rotation = Quaternion.LookRotation(statusAnchor.position - new Vector3(0f, EyeHeight, 0f));

            // right bench: tool rest (the hand holds the tool above it)
            var rest = B.Pivot(env, "Tool Rest", new Vector3(side, BenchTop, 0.22f));
            B.Part(rest, PrimitiveType.Cube, "Cradle", new Vector3(0f, 0.02f, 0f), new Vector3(0.12f, 0.04f, 0.18f), M(p, "Rubber Mat", new Color(0.12f, 0.13f, 0.14f), "noise"), default, false);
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

            var exp = sys.AddComponent<EventStudyExperiment>();
            exp.rig = rig;
            exp.haptics = haptics;
            exp.colorMaterial = LampMat("Panel Color", Color.white);
            exp.monitor = monitor;
            exp.mode = EventStudyExperiment.Mode.Exp2;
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
