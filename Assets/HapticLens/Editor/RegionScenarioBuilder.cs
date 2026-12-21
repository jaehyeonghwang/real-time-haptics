using System.Collections.Generic;
using HapticLens.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
#if HAPTICLENS_XRI3
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
#endif
using B = HapticLens.EditorTools.HapticLensDemoBuilder;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Builds the scenes of the region comparison (Eye / Hand / Around / World, see <see cref="RegionCondition"/>).
    /// The scenes are chosen so the conditions give clearly different vibration: each region has strong events of
    /// its own (fast, sharp, large motion: what the 8 Hz phase pipeline sees best):
    /// <list type="bullet">
    /// <item>Railway site: a rotary hammer in the hand; a passenger train in front, a freight train behind, a pile
    /// driver on the left, a jackhammer behind on the right.</item>
    /// <item>Shooting range: a pistol and a submachine gun in the hands (recoil); shooters in the booths left and right;
    /// turning targets and steel gongs in front.</item>
    /// <item>Workshop: drill, angle grinder and sander in the hands (chips, sparks, dust where they touch); table saw
    /// and scroll saw in front; compressor and hammering behind.</item>
    /// </list>
    /// Things in the hand are the user's: grip picks them up, the trigger runs them, and what they do to what they
    /// touch follows (<see cref="RegionContactEffect"/>). Only the background repeats (<see cref="TimedMotion"/>,
    /// <see cref="RegionGun"/> scheduled shooters, trains). Ground truth: <see cref="RegionMotionSource"/>.
    /// </summary>
    public static class RegionScenarioBuilder
    {
        /// <summary>Raise when the scenes must be rebuilt (RegionScenarioAutoBuild rebuilds them on the next editor load).</summary>
        public const int BuildVersion = 17;

        const string SceneDir = "Assets/HapticLens/Scenarios";
        public const string RailwayPath = SceneDir + "/RailwaySite.unity";
        public const string WorkshopPath = SceneDir + "/Workshop.unity";
        public const string RangePath = SceneDir + "/ShootingRange.unity";
        public const string LobbyPath = SceneDir + "/ExperimentLobby.unity";
        public static readonly string[] AllPaths = { RailwayPath, RangePath, WorkshopPath };
        static readonly string[] SceneNames = { "RailwaySite", "ShootingRange", "Workshop" };

        [MenuItem("HapticLens/Region Scenarios/Build All", priority = 40)]
        public static void BuildAll()
        {
            BuildRailway();
            BuildRange();
            BuildWorkshop();
            DropRetiredScenes();
            BuildLobby();
            RegionScenarioAutoBuild.MarkBuilt();
        }

        /// <summary>Scenes of the first scenario set, no longer part of the comparison: out of the build list.</summary>
        static readonly string[] RetiredPaths = { SceneDir + "/Kitchen.unity", SceneDir + "/TrafficDrive.unity" };

        /// <summary>
        /// The experiment's start scene: a plain room with the rig and <see cref="RegionExperiment"/> (the experimenter
        /// sets the participant on the desktop and starts; the participant reads and rates on the board in front).
        /// First in the build list.
        /// </summary>
        [MenuItem("HapticLens/Region Scenarios/Build Experiment Lobby", priority = 46)]
        public static void BuildLobby()
        {
            B.EnsureFolder(SceneDir);
            B.EnsureFolder("Assets/HapticLens/Demo/Generated");
            var pal = new B.Palette();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.9f;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.52f);

            var env = new GameObject("Environment").transform;
            var floorM = pal.Mat("Scn Lobby Floor", new Color(0.42f, 0.43f, 0.45f), "checker", new Vector2(6, 6));
            var wallM = pal.Mat("Scn Lobby Wall", new Color(0.62f, 0.63f, 0.65f), "noise", new Vector2(3, 1));
            Solid(env, PrimitiveType.Cube, "Floor", new Vector3(0f, -0.05f, 0f), new Vector3(6f, 0.1f, 6f), floorM);
            Solid(env, PrimitiveType.Cube, "Wall Front", new Vector3(0f, 1.5f, 3.05f), new Vector3(6f, 3f, 0.1f), wallM);
            Solid(env, PrimitiveType.Cube, "Wall Back", new Vector3(0f, 1.5f, -3.05f), new Vector3(6f, 3f, 0.1f), wallM);
            Solid(env, PrimitiveType.Cube, "Wall Left", new Vector3(-3.05f, 1.5f, 0f), new Vector3(0.1f, 3f, 6f), wallM);
            Solid(env, PrimitiveType.Cube, "Wall Right", new Vector3(3.05f, 1.5f, 0f), new Vector3(0.1f, 3f, 6f), wallM);

            var cam = B.CreateRig();
            var rig = cam.transform.root;
            rig.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            cam.transform.position = new Vector3(0f, 1.6f, 0f);
            cam.transform.rotation = Quaternion.identity;

            var exp = new GameObject("Region Experiment").AddComponent<RegionExperiment>();
            exp.colorMaterial = UiMat("Panel Color", "Unlit/Color");

            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.SaveScene(scene, LobbyPath);
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            scenes.RemoveAll(x => x.path == LobbyPath);
            scenes.Insert(0, new EditorBuildSettingsScene(LobbyPath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log($"[HapticLens] Experiment lobby built: {LobbyPath}");
        }

        static void DropRetiredScenes()
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (scenes.RemoveAll(x => System.Array.IndexOf(RetiredPaths, x.path) >= 0) > 0)
                EditorBuildSettings.scenes = scenes.ToArray();
        }

        // ------------------------------------------------------------------ shared scaffolding

        sealed class Ctx
        {
            public B.Palette P;
            public Transform env;
            public Transform rig;
            public Camera cam;
            public Transform handAnchor;
            public Transform leftAnchor;
            public RegionVRPanel panel;
            public RegionHapticsController controller;
            public RegionLens lens;
            public ScriptedViewer viewer;
            public RegionWorkCue cue;
            public Material M(string name, Color c, string pattern = "noise", float tx = 1f, float ty = 1f) =>
                P.Mat("Scn " + name, c, pattern, new Vector2(tx, ty));
        }

        static Ctx Begin(string scenario, Color ambient, float eyeHeight, float lightPitch = 50f)
        {
            B.EnsureFolder(SceneDir);
            B.EnsureFolder("Assets/HapticLens/Demo/Generated");
            var ctx = new Ctx { P = new B.Palette() };
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(lightPitch, -30f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambient;

            ctx.env = new GameObject("Environment").transform;
            ctx.cam = B.CreateRig();
            ctx.rig = ctx.cam.transform.root;
            if (ctx.rig == ctx.cam.transform)
            {
                var body = new GameObject("Viewer Body").transform;
                ctx.cam.transform.SetParent(body, true);
                ctx.rig = body;
            }
            ctx.rig.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            // A is the starter rig's jump button; here it toggles the panel, and a jump would shake every view.
            foreach (var mb in ctx.rig.GetComponentsInChildren<MonoBehaviour>(true))
                if (mb != null && mb.GetType().Name == "JumpProvider")
                {
                    mb.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(mb);
                }
            ctx.cam.transform.position = new Vector3(0f, eyeHeight, 0f);

            // Invisible static floor under the user: the rig has gravity, and moving scenery (the drive) has no colliders.
            var floor = new GameObject("Rig Floor (collider only)");
            floor.transform.SetParent(ctx.env, false);
            floor.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(6f, 0.1f, 6f);
            floor.isStatic = true;

            // Hands: follow the controllers (VR); hand models on the UI layer (never seen by the lens), shown only
            // when there is a controller to follow. The grip of a picked-up thing sits in the model's hand.
            ctx.handAnchor = new GameObject("Hand Anchor").transform;
            ctx.handAnchor.position = new Vector3(0.25f, eyeHeight - 0.5f, 0.3f);
            var rightDriver = ctx.handAnchor.gameObject.AddComponent<HandAnchorDriver>();
            rightDriver.vrHandName = "Right Controller";
            rightDriver.visual = BuildHand(ctx, ctx.handAnchor, "Right Hand Model", Vector3.zero, Quaternion.identity, 0.02f, false).gameObject;
            ctx.leftAnchor = new GameObject("Left Hand Anchor").transform;
            ctx.leftAnchor.position = new Vector3(-0.25f, eyeHeight - 0.5f, 0.3f);
            var leftDriver = ctx.leftAnchor.gameObject.AddComponent<HandAnchorDriver>();
            leftDriver.vrHandName = "Left Controller";
            leftDriver.visual = BuildHand(ctx, ctx.leftAnchor, "Left Hand Model", Vector3.zero, Quaternion.identity, 0.02f, true).gameObject;
#if HAPTICLENS_XRI3
            // The controller models are hidden: the hand models stand for the hands.
            var hider = ctx.rig.gameObject.AddComponent<XRControllerVisualHider>();
            hider.hideControllers = true;
            hider.showHandMarker = false;
#endif

            var sys = new GameObject("HapticLens Regions");
            var lens = sys.AddComponent<RegionLens>();
            lens.viewCamera = ctx.cam;
            lens.handAnchor = ctx.handAnchor;
            lens.leftHandAnchor = ctx.leftAnchor;
            lens.bodyBasis = ctx.rig;
            var controller = sys.AddComponent<RegionHapticsController>();
            controller.lens = lens;
            controller.scenarioName = scenario;
            controller.fftShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensFFT.compute");
            controller.motionShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensMotion.compute");
            controller.outputs.Clear();
#if HAPTICLENS_XRI3
            controller.outputs.Add(sys.AddComponent<XRIHapticPlayerOutput>());
#else
            controller.outputs.Add(sys.AddComponent<XRControllerHapticOutput>());
#endif
            var audio = sys.AddComponent<AudioActuatorOutput>();
            audio.masterVolume = 0.4f;
            controller.outputs.Add(audio);
            controller.selected = RegionCondition.Hand;
            controller.synthesis.envelopeRangeFloor = 0.1f;
            controller.areaCompensation = 1f;
            ctx.controller = controller;
            ctx.lens = lens;
            ctx.cue = sys.AddComponent<RegionWorkCue>(); // work / rest blocks of the background loop (set per scene)
            ctx.cue.head = ctx.cam;

            ctx.panel = sys.AddComponent<RegionVRPanel>();
            ctx.panel.controller = controller;
            ctx.panel.textureMaterial = UiMat("Panel Texture", "Unlit/Texture");
            ctx.panel.overlayMaterial = UiMat("Panel Overlay", "Sprites/Default");
            ctx.panel.colorMaterial = UiMat("Panel Color", "Unlit/Color");
            sys.AddComponent<RegionSceneCycler>().scenes = (string[])SceneNames.Clone();

            // Desktop only (off with a headset): a fixed view, right mouse button looks around.
            ctx.viewer = sys.AddComponent<ScriptedViewer>();
            ctx.viewer.viewCamera = ctx.cam;
            ctx.viewer.body = ctx.rig;
            ctx.viewer.eyeOffset = new Vector3(0f, eyeHeight, 0f);
            ctx.viewer.swayDeg = 0f;
            ctx.viewer.loopSec = 1000f;
            ctx.viewer.keys = new[] { K(0f, 0f, 15f) };
            return ctx;
        }

        static void End(Ctx ctx, string path, string sign, Vector3 signPos, Quaternion signRot)
        {
            if (!string.IsNullOrEmpty(sign))
            {
                B.AddSign(ctx.env, sign, signPos);
                var s = ctx.env.Find("Sign");
                if (s != null) s.rotation = signRot;
            }
            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.SaveScene(scene, path);
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(x => x.path == path))
            {
                scenes.Add(new EditorBuildSettingsScene(path, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[HapticLens] Region scenario built: {path} ({RegionMotionSourceCount()} ground-truth sources)");
        }

        static Material UiMat(string name, string shader)
        {
            string path = $"Assets/HapticLens/Demo/Generated/Scn {name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            m = new Material(Shader.Find(shader)) { name = "Scn " + name };
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        /// <summary>
        /// A right hand (mirrored for the left) closed around a handle: the handle runs along the hand's local y through
        /// its origin (index finger at +y), the back of the hand faces +x, the fingers wrap from +z round to -x and the
        /// forearm comes from -z. On the UI layer, without shadows or colliders: the lens never sees it.
        /// </summary>
        static Transform BuildHand(Ctx c, Transform parent, string name, Vector3 pos, Quaternion rot, float gripRadius, bool left)
        {
            var skin = c.M("Skin", new Color(0.86f, 0.66f, 0.53f), "plain");
            var sleeve = c.M("Sleeve", new Color(0.2f, 0.24f, 0.32f), "noise", 1, 1);
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            root.localPosition = pos;
            root.localRotation = rot;
            root.localScale = left ? new Vector3(-1f, 1f, 1f) : Vector3.one;

            float rg = gripRadius, px = rg + 0.012f;
            P(root, PrimitiveType.Cube, "Palm", new Vector3(px, 0f, -0.03f), new Vector3(0.024f, 0.085f, 0.085f), skin);
            P(root, PrimitiveType.Sphere, "Thenar", new Vector3(rg + 0.006f, 0.02f, -0.048f), new Vector3(0.03f, 0.045f, 0.05f), skin);
            string[] names = { "Index", "Middle", "Ring", "Little" };
            float[] ys = { 0.028f, 0.009f, -0.010f, -0.028f };
            float[] thick = { 0.018f, 0.019f, 0.017f, 0.015f };
            float[] scale = { 1f, 1.08f, 1f, 0.8f };
            float[] seg = { 0.04f, 0.025f, 0.02f };
            for (int f = 0; f < 4; f++)
            {
                float r0 = rg + thick[f] * 0.5f;
                var a = new Vector3(px, ys[f], 0.006f);
                float r = new Vector2(a.x, a.z).magnitude, ang = Mathf.Atan2(a.z, a.x);
                for (int k = 0; k < 3; k++)
                {
                    float rEnd = k == 0 ? Mathf.Lerp(r, r0, 0.8f) : r0;
                    ang += seg[k] * scale[f] / (0.5f * (r + rEnd));
                    var b = new Vector3(rEnd * Mathf.Cos(ang), ys[f], rEnd * Mathf.Sin(ang));
                    Bone(root, $"{names[f]} {k + 1}", a, b, thick[f] * (1f - 0.06f * k), skin);
                    a = b;
                    r = rEnd;
                }
            }
            Vector3[] thumb =
            {
                new Vector3(rg + 0.008f, 0.03f, -0.05f), new Vector3(rg * 0.2f, 0.045f, -(rg + 0.017f)),
                new Vector3(-(rg + 0.012f), 0.04f, -0.008f), new Vector3(-(rg + 0.011f), 0.034f, 0.012f),
            };
            for (int k = 0; k < 3; k++) Bone(root, $"Thumb {k + 1}", thumb[k], thumb[k + 1], 0.021f - 0.002f * k, skin);
            Bone(root, "Wrist", new Vector3(px - 0.002f, 0f, -0.07f), new Vector3(px - 0.002f, 0f, -0.11f), 0.05f, skin);
            Bone(root, "Sleeve", new Vector3(px, 0f, -0.115f), new Vector3(px, 0f, -0.24f), 0.07f, sleeve);

            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 5; // UI: never rendered by the lens
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = true;
            }
            return root;
        }

        static void Bone(Transform parent, string name, Vector3 a, Vector3 b, float d, Material mat)
        {
            Vector3 ab = b - a;
            P(parent, PrimitiveType.Capsule, name, 0.5f * (a + b), new Vector3(d, 0.5f * (ab.magnitude + d), d), mat,
              Quaternion.FromToRotation(Vector3.up, ab).eulerAngles);
        }

        static int RegionMotionSourceCount() => Object.FindObjectsByType<RegionMotionSource>(FindObjectsInactive.Include).Length;

        const string Controls =
            "Grip: pick up (either hand)   Trigger: use it   B / B key: next region   1-4: Eye, Hand, Around, World\n" +
            "A / H: panel   X / N: next scene";

        static GameObject P(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat, Vector3 euler = default) =>
            B.Part(parent, type, name, pos, scale, mat, euler, false);

        static GameObject Solid(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat, Vector3 euler = default) =>
            B.Part(parent, type, name, pos, scale, mat, euler, true);

        static Transform Pivot(Transform parent, string name, Vector3 pos, Vector3 euler = default) => B.Pivot(parent, name, pos, euler);

        static void Src(Component c, string label) => c.gameObject.AddComponent<RegionMotionSource>().label = label;

        static TimedMotion Sine(Component c, float hz, Vector3 pos, Vector3 rotDeg, float phase = 0f)
        {
            var m = c.gameObject.AddComponent<TimedMotion>();
            m.kind = TimedMotion.Kind.Sine;
            m.frequencyHz = hz; m.positionAmplitude = pos; m.rotationAmplitudeDeg = rotDeg; m.phase = phase;
            return m;
        }

        static TimedMotion Spin(Component c, Vector3 axis, float rev)
        {
            var m = c.gameObject.AddComponent<TimedMotion>();
            m.kind = TimedMotion.Kind.Spin;
            m.spinAxis = axis; m.revPerSec = rev;
            return m;
        }

        static TimedMotion Rattle(Component c, float hz, Vector3 pos, Vector3 rotDeg, float hits, int seed)
        {
            var m = c.gameObject.AddComponent<TimedMotion>();
            m.kind = TimedMotion.Kind.Rattle;
            m.frequencyHz = hz; m.positionAmplitude = pos; m.rotationAmplitudeDeg = rotDeg; m.hitsPerSecond = hits; m.seed = seed;
            return m;
        }

        static TimedMotion Path(Component c, float speed, float cycle, params Vector3[] points)
        {
            var m = c.gameObject.AddComponent<TimedMotion>();
            m.kind = TimedMotion.Kind.Path;
            m.speed = speed; m.cycleSec = cycle; m.waypoints = points;
            return m;
        }

        static TimedMotion Hammer(Component c, float hz, Vector3 pos, Vector3 rotDeg, bool impactOnly = false)
        {
            var m = c.gameObject.AddComponent<TimedMotion>();
            m.kind = TimedMotion.Kind.Hammer;
            m.frequencyHz = hz; m.positionAmplitude = pos; m.rotationAmplitudeDeg = rotDeg; m.impactOnly = impactOnly;
            return m;
        }

        static TimedMotion Flip(Component c, float hz, Vector3 rotDeg, float flipSec = 0.15f)
        {
            var m = c.gameObject.AddComponent<TimedMotion>();
            m.kind = TimedMotion.Kind.Flip;
            m.frequencyHz = hz; m.rotationAmplitudeDeg = rotDeg; m.flipSec = flipSec;
            return m;
        }

        /// <summary>Background event window: on from <paramref name="start"/> to <paramref name="end"/> seconds of each
        /// <paramref name="period"/>.</summary>
        static TimedMotion Window(TimedMotion m, float period, float start, float end)
        {
            m.gatePeriodSec = period; m.gateOnFraction = (end - start) / period; m.gateOffsetSec = -start;
            return m;
        }

        static ScriptedViewer.GazeKey K(float t, float yaw, float pitch) => new ScriptedViewer.GazeKey(t, yaw, pitch);

        static RegionImpulse Impulse(Component c, Vector3 kickPos, Vector3 kickRot, float hz, float damping, float ringHz = 0f, float ring = 0f)
        {
            var i = c.gameObject.AddComponent<RegionImpulse>();
            i.kickPosition = kickPos; i.kickRotationDeg = kickRot; i.frequencyHz = hz; i.damping = damping; i.ringHz = ringHz; i.ringAmount = ring;
            return i;
        }

        // ------------------------------------------------------------------ things to pick up

        /// <summary>HandAnchorDriver's default vrOffset (the hand anchor relative to the controller).</summary>
        static readonly Vector3 HandVrOffset = new Vector3(0f, -0.02f, -0.04f);

        /// <summary>
        /// Makes obj a thing to pick up (<see cref="RegionGrabbable"/>): grip grabs it with its origin in the hand
        /// model's grip (build tools with the handle along local y through the origin, pointing along +z), the trigger
        /// runs it (triggerRuns). A rigid body with gravity: it lies where it is put and falls when let go.
        /// fixedInPlace = held where it is (a steering wheel).
        /// </summary>
        static RegionGrabbable Tool(Transform obj, float mass, bool fixedInPlace = false, bool triggerRuns = true)
        {
            obj.gameObject.AddComponent<RegionActivation>(); // before play: the tool's TimedMotions look it up in Awake
            var g = obj.gameObject.AddComponent<RegionGrabbable>();
            g.fixedInPlace = fixedInPlace;
            g.triggerRuns = triggerRuns;
            FitBox(obj);
#if HAPTICLENS_XRI3
            if (fixedInPlace)
            {
                obj.gameObject.AddComponent<XRSimpleInteractable>();
                return g;
            }
            var rb = obj.gameObject.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.linearDamping = 0.2f;
            rb.angularDamping = 1f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            var grip = new GameObject("Grip Point").transform;
            grip.SetParent(obj, false);
            grip.localPosition = -HandVrOffset;
            var grab = obj.gameObject.AddComponent<XRGrabInteractable>();
            grab.attachTransform = grip;
            grab.useDynamicAttach = false;
            grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
            grab.throwOnDetach = true;
            grab.farAttachMode = UnityEngine.XR.Interaction.Toolkit.Attachment.InteractableFarAttachMode.Near; // ray grab pulls it into the hand
#endif
            return g;
        }

        /// <summary>A plain thing to pick up (no motion of its own: in the hand it adds nothing, carrying is compensated).</summary>
        static RegionGrabbable Prop(Transform obj, float mass = 0.3f) => Tool(obj, mass, false, false);

        /// <summary>A box collider around all renderers of obj, in its own frame.</summary>
        static void FitBox(Transform obj)
        {
            var inv = obj.worldToLocalMatrix;
            Bounds b = default;
            bool any = false;
            foreach (var r in obj.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.layer == 5) continue; // hand models
                var wb = r.bounds;
                for (int k = 0; k < 8; k++)
                {
                    var c = wb.center + Vector3.Scale(wb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    var lc = inv.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(lc, Vector3.zero); any = true; }
                    else b.Encapsulate(lc);
                }
            }
            if (!any) return;
            var box = obj.gameObject.AddComponent<BoxCollider>();
            box.center = b.center;
            box.size = Vector3.Max(b.size, Vector3.one * 0.02f);
        }

        /// <summary>A box zone (a transform whose scale is the box) for <see cref="Contact"/>.</summary>
        static Transform Zone(Transform parent, string name, Vector3 pos, Vector3 size)
        {
            var z = new GameObject(name).transform;
            z.SetParent(parent, false);
            z.localPosition = pos;
            z.localScale = size;
            return z;
        }

        /// <summary>What a tool does where it works: particles (chips, sparks, dust) that fly at the tool's tip while it
        /// runs inside the zone. Seen by the user only: the lens leaves them out (no condition vibrates with them).</summary>
        static Transform Contact(Ctx c, string name, RegionGrabbable tool, Transform tip, Transform zone, Material mat, int count, float size, float spread, float hz, int seed)
        {
            var fx = Pivot(c.env, name, zone.position);
            for (int i = 0; i < count; i++)
            {
                var bit = Pivot(fx, $"{name} {i}", Vector3.zero);
                P(bit, PrimitiveType.Cube, "Bit", Vector3.zero, Vector3.one * size, mat);
                var m = Rattle(bit, hz * (0.8f + 0.1f * (i % 4)), Vector3.one * spread, new Vector3(180f, 180f, 180f), 6f, seed + i);
                m.hitScale = 3f;
            }
            fx.gameObject.AddComponent<RegionActivation>();
            var e = fx.gameObject.AddComponent<RegionContactEffect>();
            e.tool = tool.GetComponent<RegionActivation>();
            e.tip = tip;
            e.zone = zone;
            e.margin = 0.025f;
            e.followTip = true;
            e.hideWhenIdle = true;
            e.hideFromLens = true; // the user sees it, the lens does not (and no ground-truth source)
            return fx;
        }

        static Transform Tip(Transform parent, Vector3 pos)
        {
            var t = new GameObject("Tip").transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            return t;
        }

        // ------------------------------------------------------------------ 1. construction on a railway platform

        /// <summary>
        /// Hand: a rotary hammer (trigger; drilling the work pillar throws dust). Background, 30 s loop, one event at a
        /// time: passenger train in front (about 1-6 s), pile driver on the left (9-13 s), freight train behind (14-20 s),
        /// jackhammer behind on the right (22-27 s).
        /// </summary>
        [MenuItem("HapticLens/Region Scenarios/Build Railway Site", priority = 41)]
        public static void BuildRailway()
        {
            var c = Begin("Railway site", new Color(0.55f, 0.56f, 0.6f), 1.6f, 40f);
            c.cue.loopSec = 30f; c.cue.blocksPerLoop = 4; // 7.5 s blocks: one background event each
            var env = c.env;
            var concrete = c.M("Platform Concrete", new Color(0.62f, 0.62f, 0.6f), "noise", 40, 4);
            var edge = c.M("Platform Edge", new Color(0.95f, 0.85f, 0.1f), "stripes", 80, 1);
            var gravel = c.M("Gravel", new Color(0.45f, 0.42f, 0.38f), "noise", 60, 20);
            var sleepers = c.M("Sleepers", new Color(0.35f, 0.27f, 0.2f), "stripes", 130, 1);
            var rail = c.M("Rail", new Color(0.55f, 0.55f, 0.58f), "plain");
            var roof = c.M("Canopy", new Color(0.7f, 0.72f, 0.75f), "stripes", 20, 1);
            var pillarM = c.M("Pillar", new Color(0.66f, 0.65f, 0.62f), "noise", 1, 3);
            var trainA = c.M("Train Blue", new Color(0.2f, 0.35f, 0.75f), "stripes", 12, 1);
            var freight = c.M("Freight Wagon", new Color(0.55f, 0.25f, 0.15f), "stripes", 14, 2);
            var yellow = c.M("Machine Yellow", new Color(0.95f, 0.75f, 0.1f), "noise", 2, 2);
            var dark = c.M("Machine Dark", new Color(0.15f, 0.15f, 0.16f), "noise", 2, 2);
            var vest = c.M("Hi-Vis Vest", new Color(1f, 0.55f, 0.1f), "stripes", 1, 3);
            var steel = c.M("Tool Steel", new Color(0.6f, 0.62f, 0.66f), "stripes", 2, 1);
            var toolRed = c.M("Tool Red", new Color(0.8f, 0.12f, 0.1f), "noise", 2, 2);
            var dust = c.M("Concrete Dust", new Color(0.75f, 0.74f, 0.7f), "plain");

            // Platform (user on it, facing the near track along +z); track beds 1.1 m below in front and behind
            Solid(env, PrimitiveType.Cube, "Platform", new Vector3(0f, -0.55f, -1.5f), new Vector3(80f, 1.1f, 7f), concrete);
            P(env, PrimitiveType.Cube, "Edge Line", new Vector3(0f, 0.002f, 1.75f), new Vector3(80f, 0.004f, 0.3f), edge);
            P(env, PrimitiveType.Cube, "Edge Line Back", new Vector3(0f, 0.002f, -4.75f), new Vector3(80f, 0.004f, 0.3f), edge);
            Solid(env, PrimitiveType.Cube, "Track Bed", new Vector3(0f, -1.15f, 8f), new Vector3(200f, 0.1f, 12f), gravel);
            Solid(env, PrimitiveType.Cube, "Back Track Bed", new Vector3(0f, -1.15f, -9f), new Vector3(200f, 0.1f, 8f), gravel);
            foreach (float tz in new[] { 3.5f, -7.5f })
            {
                P(env, PrimitiveType.Cube, $"Sleepers {tz}", new Vector3(0f, -1.07f, tz), new Vector3(200f, 0.06f, 2.4f), sleepers);
                P(env, PrimitiveType.Cube, $"Rail A {tz}", new Vector3(0f, -1.0f, tz - 0.72f), new Vector3(200f, 0.08f, 0.07f), rail);
                P(env, PrimitiveType.Cube, $"Rail B {tz}", new Vector3(0f, -1.0f, tz + 0.72f), new Vector3(200f, 0.08f, 0.07f), rail);
            }
            P(env, PrimitiveType.Cube, "Canopy", new Vector3(0f, 4f, -1.5f), new Vector3(80f, 0.15f, 6f), roof);
            for (int i = -4; i <= 4; i++)
                Solid(env, PrimitiveType.Cube, $"Canopy Pillar {i}", new Vector3(i * 8f + 4f, 2f, -3.8f), new Vector3(0.35f, 4f, 0.35f), pillarM);
            // The pillar to drill (in reach, front left)
            var workPillar = Solid(env, PrimitiveType.Cube, "Work Pillar", new Vector3(-0.55f, 2f, 0.75f), new Vector3(0.5f, 4f, 0.5f), pillarM).transform;

            // In front: passenger train on the near track, every 30 s, left to right (passes about 1-6 s)
            var tA = Pivot(env, "Passenger Train", new Vector3(-150f, 0.6f, 3.5f));
            for (int i = 0; i < 4; i++)
            {
                P(tA, PrimitiveType.Cube, $"Car {i}", new Vector3(-i * 19f - 9f, 0f, 0f), new Vector3(18f, 3.2f, 2.9f), trainA);
                P(tA, PrimitiveType.Cube, $"Bogie {i}", new Vector3(-i * 19f - 9f, -1.45f, 0f), new Vector3(15f, 0.3f, 2.2f), dark);
            }
            var mA = Path(tA, 25f, 30f, new Vector3(-150f, 0.6f, 3.5f), new Vector3(150f, 0.6f, 3.5f));
            mA.hideWhileWaiting = true; mA.timeOffsetSec = 4f;
            Src(tA, "passenger train");

            // Behind: freight train on the back track, right to left (passes about 14-20 s)
            var tB = Pivot(env, "Freight Train", new Vector3(150f, 0.6f, -7.5f));
            for (int i = 0; i < 8; i++)
            {
                P(tB, PrimitiveType.Cube, $"Wagon {i}", new Vector3(i * 14f + 7f, 0f, 0f), new Vector3(13f, 3f, 2.8f), freight);
                P(tB, PrimitiveType.Cube, $"Wagon Bogie {i}", new Vector3(i * 14f + 7f, -1.4f, 0f), new Vector3(11f, 0.3f, 2.2f), dark);
            }
            var mB = Path(tB, 22f, 30f, new Vector3(150f, 0.6f, -7.5f), new Vector3(-150f, 0.6f, -7.5f));
            mB.hideWhileWaiting = true; mB.timeOffsetSec = -8f;
            Src(tB, "freight train");

            // Left: pile driver (9-13 s): the weight is lifted and dropped on the pile, which rings
            var pd = Pivot(env, "Pile Driver", new Vector3(-4.2f, 0f, -0.5f)); // close and big: it must stand out in a 64 px view
            P(pd, PrimitiveType.Cube, "Mast L", new Vector3(-0.55f, 3f, 0f), new Vector3(0.25f, 6f, 0.25f), yellow);
            P(pd, PrimitiveType.Cube, "Mast R", new Vector3(0.55f, 3f, 0f), new Vector3(0.25f, 6f, 0.25f), yellow);
            P(pd, PrimitiveType.Cube, "Mast Top", new Vector3(0f, 6f, 0f), new Vector3(1.4f, 0.3f, 0.4f), yellow);
            P(pd, PrimitiveType.Cube, "Base", new Vector3(0f, 0.2f, 0.6f), new Vector3(2f, 0.4f, 1.6f), dark);
            var weight = Pivot(pd, "Drop Weight", new Vector3(0f, 1.9f, 0f));
            P(weight, PrimitiveType.Cube, "Weight", Vector3.zero, new Vector3(1.0f, 1.3f, 1.0f), yellow);
            P(weight, PrimitiveType.Cube, "Weight Band", new Vector3(0f, 0.3f, 0f), new Vector3(1.02f, 0.2f, 1.02f), dark);
            Window(Hammer(weight, 0.8f, new Vector3(0f, 2.2f, 0f), Vector3.zero), 30f, 9f, 13f).gateRampSec = 0.05f;
            var pile = Pivot(pd, "Pile", new Vector3(0f, 0.65f, 0f));
            P(pile, PrimitiveType.Cylinder, "Pile Steel", Vector3.zero, new Vector3(0.45f, 0.65f, 0.45f), steel);
            Window(Hammer(pile, 0.8f, new Vector3(0.01f, -0.06f, 0.01f), new Vector3(1.5f, 0f, 1.5f), true), 30f, 9f, 13f).gateRampSec = 0.05f;
            Src(weight, "pile driver weight"); Src(pile, "pile");

            // Behind on the right: coworker with a jackhammer (22-27 s)
            var worker = Pivot(env, "Coworker", new Vector3(2.2f, 0f, -2.2f), new Vector3(0f, 200f, 0f));
            var wBody = Pivot(worker, "Body", Vector3.zero);
            P(wBody, PrimitiveType.Capsule, "Torso", new Vector3(0f, 1.1f, 0f), new Vector3(0.45f, 0.55f, 0.3f), vest);
            P(wBody, PrimitiveType.Sphere, "Head", new Vector3(0f, 1.75f, 0f), new Vector3(0.22f, 0.24f, 0.22f), yellow);
            Window(Rattle(wBody, 14f, new Vector3(0.01f, 0.015f, 0.01f), new Vector3(2f, 0f, 2f), 0f, 61), 30f, 22f, 27f);
            var jack = Pivot(worker, "Jackhammer", new Vector3(0f, 0.55f, 0.35f));
            P(jack, PrimitiveType.Cube, "Jackhammer Body", new Vector3(0f, 0.1f, 0f), new Vector3(0.2f, 0.5f, 0.2f), toolRed);
            P(jack, PrimitiveType.Cube, "Jackhammer Handles", new Vector3(0f, 0.36f, 0f), new Vector3(0.55f, 0.05f, 0.05f), dark);
            P(jack, PrimitiveType.Cylinder, "Jackhammer Bit", new Vector3(0f, -0.35f, 0f), new Vector3(0.05f, 0.22f, 0.05f), steel);
            Window(Rattle(jack, 22f, new Vector3(0.006f, 0.03f, 0.006f), new Vector3(3f, 0f, 3f), 8f, 62), 30f, 22f, 27f);
            Src(wBody, "coworker"); Src(jack, "coworker jackhammer");

            // Hand: rotary hammer on a tool crate to the right (pick it up; trigger drills; the work pillar throws dust)
            Solid(env, PrimitiveType.Cube, "Tool Crate", new Vector3(0.5f, 0.4f, 0.35f), new Vector3(0.45f, 0.8f, 0.4f), dark);
            var hammer = Pivot(env, "Rotary Hammer", new Vector3(0.5f, 0.86f, 0.35f), new Vector3(0f, -20f, 90f));
            var hBody = Pivot(hammer, "Hammer Body", Vector3.zero);
            P(hBody, PrimitiveType.Cube, "Grip", Vector3.zero, new Vector3(0.04f, 0.12f, 0.05f), dark);
            P(hBody, PrimitiveType.Cube, "Housing", new Vector3(0f, 0.1f, 0.1f), new Vector3(0.08f, 0.1f, 0.28f), toolRed);
            P(hBody, PrimitiveType.Cube, "Side Handle", new Vector3(-0.07f, 0.1f, 0.18f), new Vector3(0.1f, 0.025f, 0.025f), dark);
            var bit = Pivot(hBody, "Bit", new Vector3(0f, 0.1f, 0.24f));
            P(bit, PrimitiveType.Cylinder, "Bit Steel", new Vector3(0f, 0f, 0.1f), new Vector3(0.014f, 0.1f, 0.014f), steel, B.AlongZ);
            var hammerTip = Tip(bit, new Vector3(0f, 0f, 0.2f));
            var hammerTool = Tool(hammer, 3f);
            Rattle(hBody, 18f, new Vector3(0.002f, 0.002f, 0.006f), new Vector3(1.5f, 1.5f, 0f), 10f, 81);
            Spin(bit, Vector3.forward, 6f);
            Src(hBody, "rotary hammer"); Src(bit, "drill bit");
            Contact(c, "Drill Dust", hammerTool, hammerTip, workPillar, dust, 7, 0.015f, 0.03f, 16f, 90);

            c.viewer.keys = new[] { K(0f, 0f, 8f) };
            End(c, RailwayPath, "Railway platform - region comparison\n" + Controls, new Vector3(1.5f, 3.3f, 2.2f), Quaternion.identity);
        }

        // ------------------------------------------------------------------ 2. shooting range

        /// <summary>
        /// Hand: a pistol (one shot per pull) and a submachine gun (automatic) on the bench: recoil of the frame, the
        /// slide / bolt, casings, muzzle flash; hits make the targets react. Front: turning targets (every 5 s) and two
        /// steel gongs that swing and ring when hit. Beside the user, out of view: a shooter on the left (bursts at
        /// 2-7 s of a 20 s loop) and on the right (slow heavy shots at 11-16 s).
        /// </summary>
        [MenuItem("HapticLens/Region Scenarios/Build Shooting Range", priority = 42)]
        public static void BuildRange()
        {
            var c = Begin("Shooting range", new Color(0.45f, 0.45f, 0.48f), 1.6f, 60f);
            c.cue.loopSec = 20f; c.cue.blocksPerLoop = 2; // 10 s blocks: the left bursts (2-7 s) in one, the right shots (11-16 s) in the other
            var env = c.env;
            var floorM = c.M("Range Floor", new Color(0.4f, 0.4f, 0.42f), "noise", 8, 30);
            var wallM = c.M("Range Wall", new Color(0.6f, 0.6f, 0.58f), "checker", 6, 2);
            var baffle = c.M("Baffle", new Color(0.3f, 0.32f, 0.3f), "stripes", 1, 8);
            var benchM = c.M("Range Bench", new Color(0.5f, 0.38f, 0.26f), "stripes", 1, 4);
            var gunM = c.M("Gun Black", new Color(0.1f, 0.1f, 0.11f), "noise", 2, 2);
            var gunGrey = c.M("Gun Grey", new Color(0.32f, 0.33f, 0.35f), "stripes", 1, 3);
            var brass = c.M("Brass", new Color(0.85f, 0.65f, 0.25f), "plain");
            var flashM = c.M("Muzzle Flash", new Color(1f, 0.85f, 0.3f), "plain");
            var paper = c.M("Target Paper", new Color(0.92f, 0.9f, 0.85f), "rings", 1, 1);
            var steelT = c.M("Steel Target", new Color(0.75f, 0.35f, 0.15f), "rings", 1, 1);
            var shirtL = c.M("Shooter Left", new Color(0.25f, 0.4f, 0.6f), "noise", 1, 2);
            var shirtR = c.M("Shooter Right", new Color(0.55f, 0.3f, 0.25f), "noise", 1, 2);
            var skinM = c.M("Skin", new Color(0.86f, 0.66f, 0.53f), "plain");

            // Hall: x -4 .. 4, z -3 .. 14, the lanes run along +z
            Solid(env, PrimitiveType.Cube, "Floor", new Vector3(0f, -0.05f, 5.5f), new Vector3(8f, 0.1f, 17f), floorM);
            Solid(env, PrimitiveType.Cube, "Ceiling", new Vector3(0f, 3.05f, 5.5f), new Vector3(8f, 0.1f, 17f), baffle);
            Solid(env, PrimitiveType.Cube, "Wall Left", new Vector3(-4.05f, 1.5f, 5.5f), new Vector3(0.1f, 3f, 17f), wallM);
            Solid(env, PrimitiveType.Cube, "Wall Right", new Vector3(4.05f, 1.5f, 5.5f), new Vector3(0.1f, 3f, 17f), wallM);
            Solid(env, PrimitiveType.Cube, "Wall Back", new Vector3(0f, 1.5f, -3.05f), new Vector3(8f, 3f, 0.1f), wallM);
            Solid(env, PrimitiveType.Cube, "Backstop", new Vector3(0f, 1.5f, 14.05f), new Vector3(8f, 3f, 0.1f), baffle);
            for (int i = 0; i < 4; i++) // overhead baffles
                P(env, PrimitiveType.Cube, $"Baffle {i}", new Vector3(0f, 2.6f, 2.5f + i * 3f), new Vector3(8f, 0.8f, 0.1f), baffle, new Vector3(-30f, 0f, 0f));

            // Booths: benches at the line (top 0.9 m), low partitions between the lanes (neighbours stay visible to the
            // all-around views, outside the headset's view when looking down the lane)
            foreach (float bx in new[] { -1.8f, 0f, 1.8f })
                Solid(env, PrimitiveType.Cube, $"Bench {bx}", new Vector3(bx, 0.45f, 0.55f), new Vector3(1.3f, 0.9f, 0.45f), benchM);
            foreach (float px in new[] { -0.9f, 0.9f })
                Solid(env, PrimitiveType.Cube, $"Partition {px}", new Vector3(px, 0.55f, 0.3f), new Vector3(0.05f, 1.1f, 1.2f), baffle);

            // Front: turning targets (turn edge-on and back every 5 s) and two steel gongs (react to hits)
            for (int i = 0; i < 4; i++)
            {
                var turner = Pivot(env, $"Turning Target {i}", new Vector3(-1.5f + i * 1f, 1.3f, 4f));
                P(turner, PrimitiveType.Cylinder, "Stand", new Vector3(0f, -0.65f, 0f), new Vector3(0.04f, 0.65f, 0.04f), gunGrey);
                var board = Pivot(turner, "Board", Vector3.zero);
                Solid(board, PrimitiveType.Cube, "Paper", Vector3.zero, new Vector3(0.55f, 0.75f, 0.02f), paper);
                var f = Flip(turner, 0.2f, new Vector3(0f, 85f, 0f), 0.18f);
                f.phase = 0.1f * i;
                var shake = Impulse(board, new Vector3(0f, 0f, 0.03f), new Vector3(8f, 4f, 0f), 7f, 0.25f, 25f, 0.2f);
                board.gameObject.AddComponent<RegionHitReact>().impulses = new[] { shake };
                Src(turner, $"turning target {i}");
            }
            for (int i = 0; i < 2; i++)
            {
                var frame = Pivot(env, $"Gong Frame {i}", new Vector3(i == 0 ? -0.9f : 0.9f, 0f, 7f));
                P(frame, PrimitiveType.Cube, "Beam", new Vector3(0f, 2.2f, 0f), new Vector3(1.4f, 0.08f, 0.08f), gunGrey);
                P(frame, PrimitiveType.Cube, "Leg L", new Vector3(-0.65f, 1.1f, 0f), new Vector3(0.08f, 2.2f, 0.08f), gunGrey);
                P(frame, PrimitiveType.Cube, "Leg R", new Vector3(0.65f, 1.1f, 0f), new Vector3(0.08f, 2.2f, 0.08f), gunGrey);
                var hinge = Pivot(frame, "Gong", new Vector3(0f, 2.15f, 0f));
                Solid(hinge, PrimitiveType.Cube, "Steel Plate", new Vector3(0f, -0.55f, 0f), new Vector3(0.9f, 0.9f, 0.03f), steelT);
                var swing = Impulse(hinge, Vector3.zero, new Vector3(25f, 0f, 4f), 1.6f, 0.08f, 28f, 0.25f);
                hinge.gameObject.AddComponent<RegionHitReact>().impulses = new[] { swing };
                Src(hinge, $"steel gong {i}");
            }

            // Hand: pistol (right of the bench) and submachine gun (left)
            BuildGun(c, "Pistol", new Vector3(0.22f, 0.94f, 0.5f), gunM, gunGrey, brass, flashM, false);
            BuildGun(c, "Submachine Gun", new Vector3(-0.25f, 0.95f, 0.5f), gunM, gunGrey, brass, flashM, true);

            // Beside: shooters in the lanes left (bursts, 2-7 s) and right (heavy single shots, 11-16 s) of a 20 s loop
            Shooter(c, "Shooter Left", new Vector3(-1.8f, 0f, 0.05f), shirtL, skinM, gunM, brass, flashM, 2f, 7f, 0.11f, 0.6f);
            Shooter(c, "Shooter Right", new Vector3(1.8f, 0f, 0.05f), shirtR, skinM, gunM, brass, flashM, 11f, 16f, 0.7f, 1.6f);

            c.viewer.keys = new[] { K(0f, 0f, 5f) };
            End(c, RangePath, "Shooting range - region comparison\n" + Controls, new Vector3(0f, 2.3f, 13.9f), Quaternion.identity);
        }

        /// <summary>A gun lying on the bench: handle along y at the origin, barrel along +z. Recoil parts: the frame
        /// (kick and muzzle rise) and the slide / bolt (cycles back), both children: the Hand region's motion.</summary>
        static RegionGun BuildGun(Ctx c, string name, Vector3 pos, Material black, Material grey, Material brass, Material flashM, bool automatic)
        {
            var root = Pivot(c.env, name, pos, new Vector3(0f, 15f, 90f)); // lying on its side
            var frame = Pivot(root, $"{name} Frame", Vector3.zero);
            Transform muzzle, eject, slide;
            if (!automatic)
            {
                P(frame, PrimitiveType.Cube, "Grip", Vector3.zero, new Vector3(0.03f, 0.1f, 0.045f), black);
                P(frame, PrimitiveType.Cube, "Frame Body", new Vector3(0f, 0.06f, 0.06f), new Vector3(0.028f, 0.025f, 0.16f), black);
                P(frame, PrimitiveType.Cube, "Trigger Guard", new Vector3(0f, 0.035f, 0.035f), new Vector3(0.008f, 0.02f, 0.04f), black);
                slide = Pivot(frame, "Slide", new Vector3(0f, 0.085f, 0.065f));
                P(slide, PrimitiveType.Cube, "Slide Steel", Vector3.zero, new Vector3(0.03f, 0.026f, 0.18f), grey);
                muzzle = Tip(frame, new Vector3(0f, 0.08f, 0.16f));
                eject = Tip(frame, new Vector3(0.02f, 0.095f, 0.06f));
                Impulse(frame, new Vector3(0f, 0.003f, -0.008f), new Vector3(-9f, 0f, 0f), 10f, 0.3f);
                Impulse(slide, new Vector3(0f, 0f, -0.035f), Vector3.zero, 14f, 0.5f);
            }
            else
            {
                P(frame, PrimitiveType.Cube, "Grip", Vector3.zero, new Vector3(0.03f, 0.1f, 0.04f), black);
                P(frame, PrimitiveType.Cube, "Receiver", new Vector3(0f, 0.07f, 0.08f), new Vector3(0.045f, 0.06f, 0.32f), black);
                P(frame, PrimitiveType.Cube, "Magazine", new Vector3(0f, 0.0f, 0.15f), new Vector3(0.025f, 0.12f, 0.03f), grey);
                P(frame, PrimitiveType.Cube, "Stock", new Vector3(0f, 0.06f, -0.13f), new Vector3(0.03f, 0.05f, 0.16f), grey);
                P(frame, PrimitiveType.Cylinder, "Barrel", new Vector3(0f, 0.08f, 0.27f), new Vector3(0.018f, 0.04f, 0.018f), grey, B.AlongZ);
                slide = Pivot(frame, "Bolt", new Vector3(0.024f, 0.085f, 0.07f));
                P(slide, PrimitiveType.Cube, "Bolt Handle", Vector3.zero, new Vector3(0.012f, 0.014f, 0.05f), grey);
                muzzle = Tip(frame, new Vector3(0f, 0.08f, 0.31f));
                eject = Tip(frame, new Vector3(0.025f, 0.09f, 0.1f));
                Impulse(frame, new Vector3(0f, 0.002f, -0.007f), new Vector3(-4f, 1f, 0f), 13f, 0.35f);
                Impulse(slide, new Vector3(0f, 0f, -0.04f), Vector3.zero, 18f, 0.55f);
            }
            var flash = P(frame, PrimitiveType.Sphere, "Muzzle Flash", muzzle.localPosition + new Vector3(0f, 0f, 0.03f), new Vector3(0.05f, 0.05f, 0.08f), flashM);
            var grab = Tool(root, automatic ? 2.5f : 0.9f);
            var gun = root.gameObject.AddComponent<RegionGun>();
            gun.grab = grab;
            gun.recoil = new[] { frame.GetComponent<RegionImpulse>(), slide.GetComponent<RegionImpulse>() };
            gun.muzzle = muzzle;
            gun.ejectPort = eject;
            gun.flash = flash;
            gun.automatic = automatic;
            gun.roundsPerSec = 12f;
            gun.casingMaterial = brass;
            Src(frame, name.ToLowerInvariant() + " frame");
            Src(slide, name.ToLowerInvariant() + " slide");
            return gun;
        }

        /// <summary>A shooter in the next lane, firing in a time window of every 20 s (background).</summary>
        static void Shooter(Ctx c, string name, Vector3 pos, Material shirt, Material skin, Material gunM, Material brass, Material flashM,
                            float start, float end, float interval, float kick)
        {
            var root = Pivot(c.env, name, pos);
            var torso = Pivot(root, "Torso", new Vector3(0f, 1.15f, 0f));
            P(torso, PrimitiveType.Capsule, "Body", Vector3.zero, new Vector3(0.45f, 0.5f, 0.3f), shirt);
            P(torso, PrimitiveType.Sphere, "Head", new Vector3(0f, 0.55f, 0.02f), new Vector3(0.22f, 0.25f, 0.22f), skin);
            P(torso, PrimitiveType.Cube, "Arms", new Vector3(0f, 0.15f, 0.22f), new Vector3(0.35f, 0.07f, 0.35f), shirt);
            var gunBody = Pivot(torso, "Rifle", new Vector3(0.05f, 0.22f, 0.45f));
            P(gunBody, PrimitiveType.Cube, "Rifle Body", Vector3.zero, new Vector3(0.05f, 0.08f, 0.55f), gunM);
            P(gunBody, PrimitiveType.Cube, "Rifle Mag", new Vector3(0f, -0.08f, 0.05f), new Vector3(0.03f, 0.12f, 0.05f), gunM);
            var muzzle = Tip(gunBody, new Vector3(0f, 0.02f, 0.3f));
            var eject = Tip(gunBody, new Vector3(0.03f, 0.02f, 0.02f));
            var flash = P(gunBody, PrimitiveType.Sphere, "Muzzle Flash", new Vector3(0f, 0.02f, 0.34f), new Vector3(0.07f, 0.07f, 0.12f), flashM);
            var gunKick = Impulse(gunBody, new Vector3(0f, 0.01f, -0.04f) * kick, new Vector3(-7f, 0f, 0f) * kick, 9f, 0.3f);
            var bodyKick = Impulse(torso, new Vector3(0f, 0f, -0.012f) * kick, new Vector3(-2f, 0f, 0f) * kick, 5f, 0.35f);
            var gun = root.gameObject.AddComponent<RegionGun>();
            gun.recoil = new[] { gunKick, bodyKick };
            gun.muzzle = muzzle;
            gun.ejectPort = eject;
            gun.flash = flash;
            gun.scheduled = true;
            gun.schedulePeriod = 20f;
            gun.scheduleStart = start;
            gun.scheduleEnd = end;
            gun.shotInterval = interval;
            gun.casingMaterial = brass;
            Src(gunBody, name.ToLowerInvariant() + " gun");
            Src(torso, name.ToLowerInvariant());
        }

        // ------------------------------------------------------------------ 3. workshop

        /// <summary>
        /// Hand: cordless drill, angle grinder and orbital sander on the bench (trigger runs them; drilling or sanding
        /// the board throws chips / dust, grinding the steel bar throws sparks). Background, 30 s loop: table saw in
        /// front (2-8 s), scroll saw on the bench (10-14 s), compressor behind on the right (16-21 s), a coworker
        /// hammering behind on the left (23-29 s).
        /// </summary>
        [MenuItem("HapticLens/Region Scenarios/Build Workshop", priority = 43)]
        public static void BuildWorkshop()
        {
            var c = Begin("Workshop", new Color(0.5f, 0.5f, 0.52f), 1.6f, 55f);
            c.cue.loopSec = 30f; c.cue.blocksPerLoop = 4; // 7.5 s blocks: one background event each
            var env = c.env;
            var floorM = c.M("Workshop Floor", new Color(0.5f, 0.5f, 0.48f), "noise", 10, 10);
            var wallM = c.M("Workshop Wall", new Color(0.8f, 0.78f, 0.72f), "noise", 4, 2);
            var peg = c.M("Pegboard", new Color(0.72f, 0.58f, 0.4f), "checker", 24, 8);
            var wood = c.M("Bench Wood", new Color(0.62f, 0.46f, 0.3f), "stripes", 1, 6);
            var ply = c.M("Plywood", new Color(0.85f, 0.75f, 0.55f), "noise", 2, 2);
            var green = c.M("Machine Green", new Color(0.25f, 0.5f, 0.35f), "noise", 2, 2);
            var grey = c.M("Machine Grey", new Color(0.45f, 0.47f, 0.5f), "noise", 2, 2);
            var red = c.M("Compressor Red", new Color(0.8f, 0.15f, 0.12f), "noise", 2, 2);
            var dark = c.M("Tool Black", new Color(0.12f, 0.12f, 0.13f), "noise", 2, 2);
            var steel = c.M("Blade Steel", new Color(0.75f, 0.76f, 0.8f), "rings", 1, 1);
            var drillM = c.M("Drill Yellow", new Color(0.95f, 0.72f, 0.1f), "noise", 2, 2);
            var grinderM = c.M("Grinder Teal", new Color(0.1f, 0.55f, 0.55f), "noise", 2, 2);
            var sanderM = c.M("Sander Blue", new Color(0.15f, 0.4f, 0.8f), "noise", 2, 2);
            var paper = c.M("Sandpaper", new Color(0.55f, 0.4f, 0.25f), "noise", 4, 4);
            var spark = c.M("Spark", new Color(1f, 0.6f, 0.15f), "plain");
            var sawdust = c.M("Sawdust", new Color(0.9f, 0.8f, 0.6f), "plain");
            var shirt = c.M("Coworker Shirt", new Color(0.3f, 0.35f, 0.5f), "noise", 1, 2);

            // Room: x -3.5 .. 3.5, z -3.5 .. 2.8, ceiling 3
            Solid(env, PrimitiveType.Cube, "Floor", new Vector3(0f, -0.05f, -0.35f), new Vector3(7f, 0.1f, 6.3f), floorM);
            Solid(env, PrimitiveType.Cube, "Ceiling", new Vector3(0f, 3.05f, -0.35f), new Vector3(7f, 0.1f, 6.3f), wallM);
            Solid(env, PrimitiveType.Cube, "Wall Front", new Vector3(0f, 1.5f, 2.85f), new Vector3(7f, 3f, 0.1f), wallM);
            Solid(env, PrimitiveType.Cube, "Wall Back", new Vector3(0f, 1.5f, -3.55f), new Vector3(7f, 3f, 0.1f), wallM);
            Solid(env, PrimitiveType.Cube, "Wall Left", new Vector3(-3.55f, 1.5f, -0.35f), new Vector3(0.1f, 3f, 6.3f), wallM);
            Solid(env, PrimitiveType.Cube, "Wall Right", new Vector3(3.55f, 1.5f, -0.35f), new Vector3(0.1f, 3f, 6.3f), wallM);
            P(env, PrimitiveType.Cube, "Pegboard", new Vector3(0f, 1.6f, 2.79f), new Vector3(2.6f, 1f, 0.02f), peg);

            // Bench in front (top at 0.9 m), a board and a steel bar in a vise to work on
            Solid(env, PrimitiveType.Cube, "Workbench", new Vector3(0f, 0.45f, 0.8f), new Vector3(2f, 0.9f, 0.75f), wood);
            var board = Solid(env, PrimitiveType.Cube, "Board", new Vector3(-0.1f, 0.915f, 0.75f), new Vector3(0.6f, 0.03f, 0.35f), ply).transform;
            Solid(env, PrimitiveType.Cube, "Vise", new Vector3(0.55f, 0.95f, 0.95f), new Vector3(0.14f, 0.1f, 0.12f), grey);
            var bar = Solid(env, PrimitiveType.Cube, "Steel Bar", new Vector3(0.55f, 1.02f, 0.85f), new Vector3(0.03f, 0.03f, 0.35f), steel).transform;

            // Front: table saw beyond the bench (2-8 s)
            var table = Pivot(env, "Table Saw", new Vector3(-0.9f, 0f, 2.0f), new Vector3(0f, 90f, 0f)); // blade face toward the user
            var tBody = Pivot(table, "Table Saw Body", Vector3.zero);
            P(tBody, PrimitiveType.Cube, "Cabinet", new Vector3(0f, 0.4f, 0f), new Vector3(0.7f, 0.8f, 0.7f), grey);
            P(tBody, PrimitiveType.Cube, "Saw Table Top", new Vector3(0f, 0.82f, 0f), new Vector3(1f, 0.04f, 0.8f), steel);
            var tBlade = Pivot(tBody, "Table Saw Blade", new Vector3(0f, 0.84f, 0f));
            P(tBlade, PrimitiveType.Cylinder, "Disc", Vector3.zero, new Vector3(0.36f, 0.004f, 0.36f), steel, new Vector3(0f, 0f, 90f));
            for (int k = 0; k < 4; k++)
                P(tBlade, PrimitiveType.Cube, $"Tooth {k}", Quaternion.Euler(k * 90f, 0f, 0f) * new Vector3(0f, 0.17f, 0f), new Vector3(0.008f, 0.05f, 0.05f), dark);
            var plank = Pivot(tBody, "Plank", new Vector3(0f, 0.87f, 0.3f));
            P(plank, PrimitiveType.Cube, "Plank Wood", Vector3.zero, new Vector3(0.3f, 0.04f, 0.8f), ply);
            Window(Spin(tBlade, Vector3.right, 6f), 30f, 2f, 8f);
            Window(Rattle(tBody, 20f, new Vector3(0.008f, 0.012f, 0.008f), new Vector3(1.5f, 0.6f, 1.5f), 6f, 111), 30f, 2f, 8f);
            var plankFeed = Sine(plank, 1f / 6f, new Vector3(0f, 0f, 0.3f), Vector3.zero, 0.75f);
            Window(plankFeed, 30f, 2f, 8f);
            var chatter = Pivot(plank, "Plank Chatter", Vector3.zero);
            plank.GetChild(0).SetParent(chatter, true);
            Window(Rattle(chatter, 15f, new Vector3(0.004f, 0.01f, 0.004f), new Vector3(2f, 0f, 2f), 8f, 112), 30f, 2f, 8f);
            Src(tBlade, "table saw blade"); Src(tBody, "table saw"); Src(plank, "plank");

            // Front: scroll saw on the bench, right (10-14 s)
            var saw = Pivot(env, "Scroll Saw", new Vector3(0.75f, 0.9f, 1.0f));
            P(saw, PrimitiveType.Cube, "Saw Base", new Vector3(0f, 0.05f, 0f), new Vector3(0.3f, 0.1f, 0.4f), green);
            P(saw, PrimitiveType.Cube, "Saw Table", new Vector3(0f, 0.12f, -0.05f), new Vector3(0.34f, 0.02f, 0.3f), grey);
            P(saw, PrimitiveType.Cube, "Saw Arm", new Vector3(0f, 0.3f, 0.1f), new Vector3(0.06f, 0.06f, 0.34f), green);
            P(saw, PrimitiveType.Cube, "Saw Post", new Vector3(0f, 0.2f, 0.25f), new Vector3(0.06f, 0.2f, 0.06f), green);
            var sawBlade = Pivot(saw, "Saw Blade", new Vector3(0f, 0.2f, -0.06f));
            P(sawBlade, PrimitiveType.Cube, "Blade", Vector3.zero, new Vector3(0.006f, 0.18f, 0.01f), steel);
            P(sawBlade, PrimitiveType.Cube, "Clamp", new Vector3(0f, 0.09f, 0f), new Vector3(0.04f, 0.03f, 0.04f), dark);
            Window(Sine(sawBlade, 12f, new Vector3(0f, 0.015f, 0f), Vector3.zero), 30f, 10f, 14f);
            Src(sawBlade, "scroll saw blade");

            // Behind on the right: air compressor (16-21 s)
            var comp = Pivot(env, "Air Compressor", new Vector3(1.6f, 0f, -1.5f));
            var cBody = Pivot(comp, "Compressor Body", Vector3.zero);
            P(cBody, PrimitiveType.Cylinder, "Tank", new Vector3(0f, 0.3f, 0f), new Vector3(0.4f, 0.35f, 0.4f), red, new Vector3(90f, 0f, 0f));
            P(cBody, PrimitiveType.Cube, "Pump", new Vector3(0f, 0.6f, 0f), new Vector3(0.3f, 0.25f, 0.35f), dark);
            var fly = Pivot(cBody, "Flywheel", new Vector3(0.18f, 0.6f, 0f));
            P(fly, PrimitiveType.Cylinder, "Wheel", Vector3.zero, new Vector3(0.28f, 0.015f, 0.28f), grey, new Vector3(0f, 0f, 90f));
            P(fly, PrimitiveType.Cube, "Spoke", Vector3.zero, new Vector3(0.02f, 0.26f, 0.04f), dark);
            Window(Rattle(cBody, 24f, new Vector3(0.006f, 0.008f, 0.006f), new Vector3(1.5f, 0.6f, 1.5f), 6f, 121), 30f, 16f, 21f);
            Window(Spin(fly, Vector3.right, 6f), 30f, 16f, 21f);
            Src(cBody, "compressor"); Src(fly, "compressor flywheel");

            // Behind on the left: coworker hammering on an anvil (23-29 s)
            var smith = Pivot(env, "Coworker", new Vector3(-1.4f, 0f, -1.3f), new Vector3(0f, 160f, 0f));
            P(smith, PrimitiveType.Capsule, "Torso", new Vector3(0f, 1.1f, 0f), new Vector3(0.45f, 0.55f, 0.3f), shirt);
            P(smith, PrimitiveType.Sphere, "Head", new Vector3(0f, 1.72f, 0f), new Vector3(0.22f, 0.24f, 0.22f), c.M("Skin", new Color(0.86f, 0.66f, 0.53f), "plain"));
            var anvil = Pivot(smith, "Anvil", new Vector3(0f, 0.4f, 0.6f));
            P(anvil, PrimitiveType.Cube, "Anvil Block", Vector3.zero, new Vector3(0.25f, 0.8f, 0.3f), dark);
            P(anvil, PrimitiveType.Cube, "Work Steel", new Vector3(0f, 0.42f, 0f), new Vector3(0.05f, 0.04f, 0.3f), red);
            var arm = Pivot(smith, "Hammer Arm", new Vector3(0.22f, 1.4f, 0.05f), new Vector3(35f, 0f, 0f)); // resting on the anvil
            P(arm, PrimitiveType.Cube, "Arm", new Vector3(0f, 0f, 0.25f), new Vector3(0.12f, 0.12f, 0.5f), shirt);
            P(arm, PrimitiveType.Cube, "Hammer Head", new Vector3(0f, -0.1f, 0.54f), new Vector3(0.12f, 0.22f, 0.15f), steel);
            Window(Hammer(arm, 1.5f, Vector3.zero, new Vector3(-80f, 0f, 0f)), 30f, 23f, 29f).gateRampSec = 0.05f;
            Window(Hammer(anvil, 1.5f, new Vector3(0f, -0.01f, 0f), new Vector3(1f, 0f, 1f), true), 30f, 23f, 29f).gateRampSec = 0.05f;
            Src(arm, "hammering arm"); Src(anvil, "anvil");

            // Hand: cordless drill (lying on the bench, left)
            var drill = Pivot(env, "Cordless Drill", new Vector3(-0.6f, 0.95f, 0.6f), new Vector3(0f, 20f, 90f));
            var dBody = Pivot(drill, "Drill Body", Vector3.zero);
            P(dBody, PrimitiveType.Cube, "Drill Grip", Vector3.zero, new Vector3(0.035f, 0.12f, 0.045f), dark);
            P(dBody, PrimitiveType.Cube, "Drill Battery", new Vector3(0f, -0.075f, 0.01f), new Vector3(0.065f, 0.045f, 0.09f), dark);
            P(dBody, PrimitiveType.Cube, "Drill Housing", new Vector3(0f, 0.095f, 0.07f), new Vector3(0.065f, 0.075f, 0.2f), drillM);
            var chuck = Pivot(dBody, "Chuck", new Vector3(0f, 0.095f, 0.18f));
            P(chuck, PrimitiveType.Cylinder, "Chuck Body", new Vector3(0f, 0f, 0.015f), new Vector3(0.035f, 0.015f, 0.035f), dark, B.AlongZ);
            P(chuck, PrimitiveType.Cube, "Chuck Jaw", new Vector3(0.012f, 0f, 0.02f), new Vector3(0.008f, 0.008f, 0.03f), steel);
            P(chuck, PrimitiveType.Cylinder, "Drill Bit", new Vector3(0f, 0f, 0.075f), new Vector3(0.008f, 0.045f, 0.008f), steel, B.AlongZ);
            var drillTip = Tip(chuck, new Vector3(0f, 0f, 0.12f));
            var drillTool = Tool(drill, 1.5f);
            Rattle(dBody, 20f, new Vector3(0.0015f, 0.0015f, 0.002f), new Vector3(0.8f, 0.8f, 0.4f), 5f, 131);
            Spin(chuck, Vector3.forward, 8f);
            Src(dBody, "drill"); Src(chuck, "drill chuck");
            Contact(c, "Wood Chips", drillTool, drillTip, board, sawdust, 8, 0.012f, 0.03f, 15f, 140);

            // Hand: angle grinder (lying on the bench, middle): handle along y, the disc in front of it
            var grinder = Pivot(env, "Angle Grinder", new Vector3(0.05f, 0.95f, 0.5f), new Vector3(0f, -10f, 90f));
            var gBody = Pivot(grinder, "Grinder Body", Vector3.zero);
            P(gBody, PrimitiveType.Cylinder, "Grinder Handle", Vector3.zero, new Vector3(0.05f, 0.08f, 0.05f), grinderM);
            P(gBody, PrimitiveType.Cube, "Gear Head", new Vector3(0f, 0.11f, 0.04f), new Vector3(0.06f, 0.06f, 0.1f), grey);
            P(gBody, PrimitiveType.Cube, "Guard", new Vector3(0f, 0.15f, 0.09f), new Vector3(0.02f, 0.06f, 0.12f), dark);
            var disc = Pivot(gBody, "Grinding Disc", new Vector3(0f, 0.11f, 0.11f));
            P(disc, PrimitiveType.Cylinder, "Disc", Vector3.zero, new Vector3(0.12f, 0.003f, 0.12f), steel, new Vector3(0f, 0f, 90f));
            P(disc, PrimitiveType.Cube, "Disc Mark", new Vector3(0.003f, 0.045f, 0f), new Vector3(0.004f, 0.02f, 0.012f), red);
            var discTip = Tip(disc, new Vector3(0f, -0.06f, 0.01f));
            var grinderTool = Tool(grinder, 2f);
            Rattle(gBody, 26f, new Vector3(0.002f, 0.002f, 0.002f), new Vector3(1f, 1f, 1f), 8f, 151);
            Spin(disc, Vector3.right, 10f);
            Src(gBody, "grinder"); Src(disc, "grinding disc");
            Contact(c, "Sparks", grinderTool, discTip, bar, spark, 12, 0.008f, 0.08f, 22f, 160);

            // Hand: orbital sander (standing on its pad, right): knob along y at the origin
            var sander = Pivot(env, "Orbital Sander", new Vector3(0.35f, 1.04f, 0.6f));
            P(sander, PrimitiveType.Cylinder, "Sander Knob", Vector3.zero, new Vector3(0.04f, 0.05f, 0.04f), dark);
            P(sander, PrimitiveType.Cylinder, "Sander Motor", new Vector3(0f, -0.07f, 0f), new Vector3(0.1f, 0.03f, 0.1f), sanderM);
            var pad = Pivot(sander, "Sander Pad", new Vector3(0f, -0.11f, 0f));
            P(pad, PrimitiveType.Cylinder, "Pad", Vector3.zero, new Vector3(0.13f, 0.01f, 0.13f), dark);
            P(pad, PrimitiveType.Cylinder, "Paper", new Vector3(0f, -0.011f, 0f), new Vector3(0.128f, 0.002f, 0.128f), paper);
            P(pad, PrimitiveType.Cube, "Pad Mark", new Vector3(0.05f, 0.006f, 0f), new Vector3(0.02f, 0.004f, 0.01f), red);
            var padTip = Tip(pad, new Vector3(0f, -0.015f, 0f));
            var sanderTool = Tool(sander, 1.2f);
            Rattle(pad, 16f, new Vector3(0.004f, 0.0005f, 0.004f), new Vector3(0f, 8f, 0f), 0f, 141);
            Src(pad, "sander pad");
            Contact(c, "Sanding Dust", sanderTool, padTip, board, sawdust, 8, 0.01f, 0.05f, 12f, 170);

            c.viewer.keys = new[] { K(0f, 0f, 25f) };
            End(c, WorkshopPath, "Workshop - region comparison\n" + Controls, new Vector3(0f, 2.4f, 2.78f), Quaternion.identity);
        }
    }
}
