using System;
using System.Collections.Generic;
using System.IO;
using HapticLens.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
#if HAPTICLENS_XRI3
using UnityEngine.XR.Interaction.Toolkit.Interactables;
#endif

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Builds the demo: generated textures and materials, 12 example objects (prefabs) with their affordances,
    /// a table scene with an XR rig (if the XRI Starter Assets are imported) and the HapticLens system.
    /// </summary>
    public static class HapticLensDemoBuilder
    {
        const string DemoDir = "Assets/HapticLens/Demo";
        const string GenDir = DemoDir + "/Generated";
        const string PrefabDir = DemoDir + "/Prefabs";
        public const string ScenePath = DemoDir + "/HapticLensDemo.unity";
        const float TableTop = 0.74f;

        // ------------------------------------------------------------------ menus

        [MenuItem("HapticLens/Build Demo Scene", priority = 0)]
        public static void BuildDemoSceneMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildDemoScene();
        }

        [MenuItem("HapticLens/Add HapticLens System To Open Scene", priority = 20)]
        public static void AddSystemMenu()
        {
            var cam = Camera.main != null ? Camera.main : Object.FindAnyObjectByType<Camera>();
            var sys = CreateSystem(cam);
            Selection.activeGameObject = sys;
            EditorSceneManager.MarkSceneDirty(sys.scene);
        }

        [MenuItem("HapticLens/Make Selected Objects Trackable", priority = 21)]
        public static void MakeSelectedTrackable()
        {
            foreach (var go in Selection.gameObjects)
            {
                Undo.RegisterFullObjectHierarchyUndo(go, "Make HapticLens target");
                var t = go.GetComponent<HapticLensTarget>() ?? Undo.AddComponent<HapticLensTarget>(go);
                t.displayName = go.name;
                if (go.GetComponent<Rigidbody>() == null) Undo.AddComponent<Rigidbody>(go);
                if (go.GetComponentInChildren<Collider>() == null) Undo.AddComponent<BoxCollider>(go);
#if HAPTICLENS_XRI3
                if (go.GetComponent<XRGrabInteractable>() == null) Undo.AddComponent<XRGrabInteractable>(go);
                if (go.GetComponent<XRIGrabBridge>() == null) Undo.AddComponent<XRIGrabBridge>(go);
#endif
            }
        }

        [MenuItem("HapticLens/Make Selected Objects Trackable", true)]
        static bool MakeSelectedTrackableValidate() => Selection.gameObjects.Length > 0;

        // ------------------------------------------------------------------ scene

        public static void BuildDemoScene()
        {
            EnsureFolder(GenDir);
            EnsureFolder(PrefabDir);
            var palette = new Palette();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Light and environment
            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.47f, 0.5f);

            var env = new GameObject("Environment").transform;
            Part(env, PrimitiveType.Plane, "Floor", Vector3.zero, new Vector3(4f, 1f, 4f), palette.Mat("Floor", new Color(0.55f, 0.57f, 0.6f), "checker", new Vector2(20, 20)));
            Part(env, PrimitiveType.Cube, "Table", new Vector3(0f, TableTop / 2f, 0.7f), new Vector3(1.9f, TableTop, 0.62f), palette.Mat("Table", new Color(0.62f, 0.5f, 0.38f), "noise", new Vector2(4, 2)));

            // XR rig (or a plain camera)
            Camera view = CreateRig();

            // HapticLens system
            CreateSystem(view);

            // Example objects
            var objects = new List<(Func<Palette, GameObject> build, Quaternion rot)>
            {
                (BuildDrill, Quaternion.identity),
                (BuildToothbrush, Quaternion.Euler(0f, -20f, 0f)),
                (BuildMixer, Quaternion.identity),
                (BuildSprayCan, Quaternion.identity),
                (BuildFan, Quaternion.identity),
                (BuildGrinder, Quaternion.identity),
                (BuildHammer, Quaternion.Euler(0f, 15f, 0f)),
                (BuildRattle, Quaternion.Euler(0f, -15f, 0f)),
                (BuildBottle, Quaternion.identity),
                (BuildPhone, Quaternion.Euler(70f, 0f, 0f)),
                (BuildHeart, Quaternion.identity),
                (BuildBlock, Quaternion.Euler(0f, 30f, 0f)),
            };

            var objRoot = new GameObject("Example Objects").transform;
            var labelRoot = new GameObject("Labels").transform;
            for (int i = 0; i < objects.Count; i++)
            {
                int row = i / 6, col = i % 6;
                var pos = new Vector3(-0.75f + col * 0.3f, 0f, row == 0 ? 0.56f : 0.84f);
                var go = objects[i].build(palette);
                string prefabPath = $"{PrefabDir}/{go.name}.prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
                Object.DestroyImmediate(go);
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                inst.transform.SetParent(objRoot, false);
                inst.transform.SetPositionAndRotation(pos, objects[i].rot);
                PlaceOnTable(inst);

                var t = inst.GetComponent<HapticLensTarget>();
                AddLabel(labelRoot, $"{i + 1}. {t.displayName}\n{Pretty(t.grasp)} / {t.activation}",
                    new Vector3(pos.x, TableTop + 0.003f, row == 0 ? 0.44f : 0.70f));
            }

            AddSign(labelRoot,
                "HapticLens real-time demo\n" +
                "VR: grab with grip, use with trigger.  Desktop: click = grab/release, Space = trigger, X = shake, C = strike\n" +
                "F1 = HUD   Backspace = reset objects",
                new Vector3(0f, 1.32f, 1.12f));

            EditorSceneManager.SaveScene(scene, ScenePath);
            AddSceneToBuild(ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[HapticLens] Demo scene built: {ScenePath} ({objects.Count} objects)");
        }

        static string Pretty(GraspType g)
        {
            switch (g)
            {
                case GraspType.PowerGrip: return "Power grip";
                case GraspType.CylindricalGrip: return "Cylindrical grip";
                case GraspType.PrecisionGrip: return "Precision grip";
                case GraspType.SphericalGrip: return "Spherical grip";
                case GraspType.HookGrip: return "Hook grip";
                default: return "Pinch grip";
            }
        }

        static Camera CreateRig()
        {
            string rigPath = FindPrefab("XR Origin (XR Rig)");
            if (rigPath != null)
            {
                var rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(rigPath);
                var rig = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab);
                rig.transform.SetPositionAndRotation(new Vector3(0f, 0f, -0.2f), Quaternion.identity);
                var cam = rig.GetComponentInChildren<Camera>(true);
                if (cam != null) cam.transform.localRotation = Quaternion.Euler(25f, 0f, 0f); // desktop preview; HMD overrides
                Debug.Log($"[HapticLens] Using XR rig {rigPath}");
                return cam;
            }

            Debug.LogWarning("[HapticLens] XRI Starter Assets not found - using a plain camera (desktop simulator only). " +
                             "Run HapticLens/Setup/Import XRI Starter Assets and rebuild the scene for VR.");
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            var c = go.AddComponent<Camera>();
            c.nearClipPlane = 0.02f;
            go.AddComponent<AudioListener>();
            go.transform.SetPositionAndRotation(new Vector3(0f, 1.35f, 0.05f), Quaternion.Euler(32f, 0f, 0f));
            return c;
        }

        static string FindPrefab(string name)
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab XR Origin"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(p) == name) return p;
            }
            return null;
        }

        /// <summary>Creates the HapticLens system GameObject (controller, tracker, lens, outputs, tools).</summary>
        public static GameObject CreateSystem(Camera view)
        {
            var go = new GameObject("HapticLens");
            var tracker = go.AddComponent<HeldObjectTracker>();
            var lens = go.AddComponent<HapticLensLens>();
            lens.viewCamera = view;
            var controller = go.AddComponent<HapticLensController>();
            controller.tracker = tracker;
            controller.lens = lens;
            controller.fftShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensFFT.compute");
            controller.motionShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/HapticLens/Runtime/Resources/HapticLensMotion.compute");

            controller.outputs.Clear();
#if HAPTICLENS_XRI3
            controller.outputs.Add(go.AddComponent<XRIHapticPlayerOutput>());
            var core = go.AddComponent<XRControllerHapticOutput>();
            core.enabled = false; // the XRI output already drives the controllers
            controller.outputs.Add(core);
#else
            controller.outputs.Add(go.AddComponent<XRControllerHapticOutput>());
#endif
            var audio = go.AddComponent<AudioActuatorOutput>();
            audio.masterVolume = 0.4f;
            controller.outputs.Add(audio);

            var recorder = go.AddComponent<HapticLensRecorder>();
            recorder.recordOnStart = false;
            controller.recorder = recorder;

            go.AddComponent<HapticLensDebugHUD>().controller = controller;
            go.AddComponent<HapticLensVRPanel>().controller = controller;
            go.AddComponent<PipelinePresetSwitcher>().controller = controller;
            var hybrid = go.AddComponent<HapticHybridSynth>();
            hybrid.controller = controller;
            hybrid.autoAddHooks = true; // hooks are also added to each object by Finish()
#if HAPTICLENS_XRI3
            go.AddComponent<XRControllerVisualHider>();
            go.AddComponent<XRInputLayout>();
#endif
            go.AddComponent<DesktopHoldSimulator>().viewCamera = view;
            return go;
        }

        static void PlaceOnTable(GameObject go)
        {
            var rends = go.GetComponentsInChildren<Renderer>();
            if (rends.Length == 0) return;
            Bounds b = rends[0].bounds;
            foreach (var r in rends) if (!(r is ParticleSystemRenderer)) b.Encapsulate(r.bounds);
            go.transform.position += Vector3.up * (TableTop + 0.004f - b.min.y);
        }

        static void AddLabel(Transform parent, string text, Vector3 pos)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(70f, 0f, 0f));
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.fontSize = 64;
            tm.characterSize = 0.0032f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.08f, 0.08f, 0.1f);
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            tm.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        }

        static void AddSign(Transform parent, string text, Vector3 pos)
        {
            var go = new GameObject("Sign");
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.fontSize = 64;
            tm.characterSize = 0.004f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = Color.white;
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            tm.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        }

        static void AddSceneToBuild(string path)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (scenes.Exists(s => s.path == path)) return;
            scenes.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // ------------------------------------------------------------------ object helpers

        static GameObject NewObject(string name, GraspType grasp, ActivationType activation, string note, float mass, out HapticLensTarget target)
        {
            var root = new GameObject(name);
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.linearDamping = 0.1f;
            rb.angularDamping = 1.5f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            target = root.AddComponent<HapticLensTarget>();
            target.displayName = name;
            target.grasp = grasp;
            target.activation = activation;
            target.affordanceNote = note;
            var grip = new GameObject("Grip Point").transform;
            grip.SetParent(root.transform, false);
            target.gripPoint = grip;
            root.AddComponent<RespawnOnFall>();
            return root;
        }

        static GameObject Finish(GameObject root, HapticLensTarget target)
        {
#if HAPTICLENS_XRI3
            var grab = root.AddComponent<XRGrabInteractable>();
            grab.attachTransform = target.gripPoint;
            grab.useDynamicAttach = false;
            grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
            grab.throwOnDetach = true;
            grab.farAttachMode = UnityEngine.XR.Interaction.Toolkit.Attachment.InteractableFarAttachMode.Near; // ray grab pulls it into the hand
            root.AddComponent<XRIGrabBridge>();
#endif
            // Engine hooks of the GatedHybrid pipeline.
            root.AddComponent<ContactHook>();
            if (root.GetComponentInChildren<ParticleSystem>(true) != null) root.AddComponent<ParticleHook>();
            if (target.activation != ActivationType.None) root.AddComponent<ActivationHook>();
            return root;
        }

        static GameObject Part(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat,
            Vector3 euler = default, bool collider = true)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        static Transform Pivot(Transform parent, string name, Vector3 pos, Vector3 euler = default)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            t.localRotation = Quaternion.Euler(euler);
            return t;
        }

        static readonly Vector3 AlongZ = new Vector3(90f, 0f, 0f); // cylinder / capsule axis along +Z

        // ------------------------------------------------------------------ the example objects

        static GameObject BuildDrill(Palette p)
        {
            var root = NewObject("Power Drill", GraspType.PowerGrip, ActivationType.Trigger,
                "Pistol grip invites a power grasp with the index finger on the trigger. Squeeze to spin the chuck; the motor housing buzzes.", 1.2f, out var t);
            var tr = root.transform;
            Part(tr, PrimitiveType.Cube, "Handle", Vector3.zero, new Vector3(0.035f, 0.11f, 0.045f), p.Mat("Drill Grip", new Color(0.15f, 0.15f, 0.17f), "checker", new Vector2(2, 4)), new Vector3(12f, 0f, 0f));
            Part(tr, PrimitiveType.Cube, "Battery", new Vector3(0f, -0.066f, -0.012f), new Vector3(0.065f, 0.032f, 0.085f), p.Mat("Drill Battery", new Color(0.2f, 0.2f, 0.22f), "stripes", new Vector2(3, 1)));
            var motor = Pivot(tr, "Motor", new Vector3(0f, 0.072f, 0.03f));
            var buzz = motor.gameObject.AddComponent<OscillateOnActivate>();
            buzz.frequencyHz = 9f; buzz.rotationAmplitudeDeg = new Vector3(0.8f, 0f, 0.8f);
            Part(motor, PrimitiveType.Cylinder, "Housing", Vector3.zero, new Vector3(0.062f, 0.085f, 0.062f), p.Mat("Drill Body", new Color(1f, 0.55f, 0.1f), "checker", new Vector2(4, 4)), AlongZ);
            var chuck = Pivot(motor, "Chuck", new Vector3(0f, 0f, 0.1f));
            var spin = chuck.gameObject.AddComponent<SpinOnActivate>();
            spin.localAxis = Vector3.forward; spin.maxRevPerSec = 3f;
            Part(chuck, PrimitiveType.Cylinder, "Chuck Body", Vector3.zero, new Vector3(0.034f, 0.018f, 0.034f), p.Mat("Metal Stripes", new Color(0.75f, 0.76f, 0.8f), "stripes", new Vector2(1, 1)), AlongZ, false);
            Part(chuck, PrimitiveType.Cylinder, "Bit", new Vector3(0f, 0f, 0.045f), new Vector3(0.007f, 0.03f, 0.007f), p.Mat("Bit", new Color(0.35f, 0.35f, 0.4f), "stripes", new Vector2(1, 3)), AlongZ, false);
            var trig = Part(tr, PrimitiveType.Cube, "Trigger", new Vector3(0f, 0.035f, 0.032f), new Vector3(0.012f, 0.026f, 0.014f), p.Mat("Red Plastic", new Color(0.85f, 0.12f, 0.1f), "plain", Vector2.one), default, false);
            trig.AddComponent<PressOnActivate>().pressedOffset = new Vector3(0f, 0f, -0.009f);
            t.focusRegion = chuck; t.focusRadius = 0.04f;
            return Finish(root, t);
        }

        static GameObject BuildToothbrush(Palette p)
        {
            var root = NewObject("Electric Toothbrush", GraspType.PrecisionGrip, ActivationType.Trigger,
                "Slim handle held in a light precision grip with the thumb on the button. Press to make the brush head oscillate (slowed down to stay visible).", 0.15f, out var t);
            var tr = root.transform;
            var white = p.Mat("White Plastic", new Color(0.95f, 0.95f, 0.97f), "checker", new Vector2(2, 6));
            Part(tr, PrimitiveType.Cylinder, "Handle", Vector3.zero, new Vector3(0.028f, 0.07f, 0.028f), white, AlongZ);
            var btn = Part(tr, PrimitiveType.Cube, "Button", new Vector3(0f, 0.0145f, 0.025f), new Vector3(0.01f, 0.004f, 0.016f), p.Mat("Blue Plastic", new Color(0.15f, 0.4f, 0.95f), "plain", Vector2.one), default, false);
            btn.AddComponent<PressOnActivate>().pressedOffset = new Vector3(0f, -0.003f, 0f);
            Part(tr, PrimitiveType.Cylinder, "Neck", new Vector3(0f, 0f, 0.1f), new Vector3(0.011f, 0.035f, 0.011f), white, AlongZ);
            var head = Pivot(tr, "Head", new Vector3(0f, 0f, 0.15f));
            var osc = head.gameObject.AddComponent<OscillateOnActivate>();
            osc.frequencyHz = 11f; osc.rotationAmplitudeDeg = new Vector3(0f, 0f, 22f);
            Part(head, PrimitiveType.Cube, "Head Base", new Vector3(0f, 0.004f, 0f), new Vector3(0.014f, 0.009f, 0.026f), white, default, false);
            Part(head, PrimitiveType.Cube, "Bristles", new Vector3(0f, 0.015f, 0f), new Vector3(0.012f, 0.014f, 0.022f), p.Mat("Bristles", new Color(0.3f, 0.75f, 1f), "stripes", new Vector2(3, 1)), default, false);
            t.focusRegion = head; t.focusRadius = 0.025f;
            return Finish(root, t);
        }

        static GameObject BuildMixer(Palette p)
        {
            var root = NewObject("Hand Mixer", GraspType.HookGrip, ActivationType.Trigger,
                "Handle on top invites a hook grasp from above with the thumb on the switch. Press to spin the counter-rotating beaters.", 0.9f, out var t);
            var tr = root.transform;
            var mint = p.Mat("Mint Plastic", new Color(0.55f, 0.9f, 0.78f), "checker", new Vector2(3, 3));
            Part(tr, PrimitiveType.Cube, "Handle", Vector3.zero, new Vector3(0.03f, 0.026f, 0.12f), mint);
            Part(tr, PrimitiveType.Cube, "Post Front", new Vector3(0f, -0.025f, 0.05f), new Vector3(0.026f, 0.04f, 0.02f), mint);
            Part(tr, PrimitiveType.Cube, "Post Back", new Vector3(0f, -0.025f, -0.05f), new Vector3(0.026f, 0.04f, 0.02f), mint);
            var btn = Part(tr, PrimitiveType.Cube, "Switch", new Vector3(0f, 0.016f, 0.035f), new Vector3(0.012f, 0.006f, 0.016f), p.Mat("Red Plastic", new Color(0.85f, 0.12f, 0.1f), "plain", Vector2.one), default, false);
            btn.AddComponent<PressOnActivate>().pressedOffset = new Vector3(0f, -0.004f, 0f);
            var body = Pivot(tr, "Body", new Vector3(0f, -0.075f, 0.01f));
            var buzz = body.gameObject.AddComponent<OscillateOnActivate>();
            buzz.frequencyHz = 8f; buzz.rotationAmplitudeDeg = new Vector3(0.6f, 0f, 0.6f);
            Part(body, PrimitiveType.Cube, "Housing", Vector3.zero, new Vector3(0.075f, 0.065f, 0.19f), mint);
            var metal = p.Mat("Whisk Metal", new Color(0.85f, 0.85f, 0.9f), "stripes", new Vector2(2, 1));
            foreach (int side in new[] { -1, 1 })
            {
                var beater = Pivot(body, side < 0 ? "Beater L" : "Beater R", new Vector3(side * 0.02f, -0.035f, 0.04f));
                var spin = beater.gameObject.AddComponent<SpinOnActivate>();
                spin.localAxis = Vector3.up; spin.maxRevPerSec = 3.5f * side;
                Part(beater, PrimitiveType.Cylinder, "Shaft", new Vector3(0f, -0.04f, 0f), new Vector3(0.006f, 0.04f, 0.006f), metal, default, false);
                Part(beater, PrimitiveType.Cube, "Whisk A", new Vector3(0f, -0.095f, 0f), new Vector3(0.03f, 0.04f, 0.003f), metal, default, false);
                Part(beater, PrimitiveType.Cube, "Whisk B", new Vector3(0f, -0.095f, 0f), new Vector3(0.003f, 0.04f, 0.03f), metal, default, false);
            }
            t.focusRegion = Pivot(body, "Beater Focus", new Vector3(0f, -0.13f, 0.04f));
            t.focusRadius = 0.045f;
            return Finish(root, t);
        }

        static GameObject BuildSprayCan(Palette p)
        {
            var root = NewObject("Spray Can", GraspType.CylindricalGrip, ActivationType.Trigger,
                "Cylinder invites a wrap grasp; the index finger reaches the nozzle on top. Press to spray a mist forward.", 0.35f, out var t);
            var tr = root.transform;
            var red = p.Mat("Can Red", new Color(0.9f, 0.2f, 0.15f), "stripes", new Vector2(4, 1));
            Part(tr, PrimitiveType.Cylinder, "Can", Vector3.zero, new Vector3(0.055f, 0.08f, 0.055f), red);
            Part(tr, PrimitiveType.Sphere, "Shoulder", new Vector3(0f, 0.08f, 0f), new Vector3(0.055f, 0.03f, 0.055f), red, default, false);
            Part(tr, PrimitiveType.Cylinder, "Valve", new Vector3(0f, 0.097f, 0f), new Vector3(0.012f, 0.006f, 0.012f), p.Mat("Metal Stripes", new Color(0.75f, 0.76f, 0.8f), "stripes", Vector2.one), default, false);
            var nozzle = Part(tr, PrimitiveType.Cube, "Nozzle", new Vector3(0f, 0.106f, 0.004f), new Vector3(0.014f, 0.012f, 0.016f), p.Mat("White Plastic", new Color(0.95f, 0.95f, 0.97f), "checker", new Vector2(2, 6)), default, false);
            nozzle.AddComponent<PressOnActivate>().pressedOffset = new Vector3(0f, -0.005f, 0f);
            var mist = Pivot(tr, "Mist", new Vector3(0f, 0.106f, 0.014f));
            var ps = mist.gameObject.AddComponent<ParticleSystem>();
            ConfigureParticles(ps, p, new Color(1f, 1f, 1f, 0.55f), 0.6f, 1.3f, 0.012f, 0.035f, 8f, 300);
            mist.gameObject.AddComponent<SprayOnActivate>();
            t.focusRegion = Pivot(tr, "Spray Focus", new Vector3(0f, 0.106f, 0.05f));
            t.focusRadius = 0.05f;
            return Finish(root, t);
        }

        static GameObject BuildFan(Palette p)
        {
            var root = NewObject("Handheld Fan", GraspType.PowerGrip, ActivationType.Trigger,
                "Vertical handle invites a power grasp with the fan pointed at your face; the thumb switch spins the blades.", 0.2f, out var t);
            var tr = root.transform;
            var lilac = p.Mat("Lilac Plastic", new Color(0.75f, 0.65f, 0.95f), "checker", new Vector2(2, 4));
            Part(tr, PrimitiveType.Cylinder, "Handle", Vector3.zero, new Vector3(0.03f, 0.06f, 0.03f), lilac);
            var sw = Part(tr, PrimitiveType.Cube, "Switch", new Vector3(0f, 0.03f, -0.016f), new Vector3(0.01f, 0.014f, 0.006f), p.Mat("Red Plastic", new Color(0.85f, 0.12f, 0.1f), "plain", Vector2.one), default, false);
            sw.AddComponent<PressOnActivate>().pressedOffset = new Vector3(0f, 0f, 0.003f);
            var head = Pivot(tr, "Head", new Vector3(0f, 0.11f, 0f), new Vector3(0f, 180f, 0f)); // blades face the user
            var wobble = head.gameObject.AddComponent<OscillateOnActivate>(); // rotor imbalance: wobble at the rotation rate
            wobble.frequencyHz = 3f; wobble.rotationAmplitudeDeg = new Vector3(0.7f, 0.7f, 0f); wobble.rampTime = 0.3f;
            Part(head, PrimitiveType.Cylinder, "Back Housing", new Vector3(0f, 0f, -0.008f), new Vector3(0.1f, 0.006f, 0.1f), lilac, AlongZ);
            var blades = Pivot(head, "Blades", new Vector3(0f, 0f, 0.004f));
            var spin = blades.gameObject.AddComponent<SpinOnActivate>();
            spin.localAxis = Vector3.forward; spin.maxRevPerSec = 3f;
            var bladeMat = p.Mat("Fan Blade", new Color(1f, 0.85f, 0.3f), "stripes", new Vector2(2, 1));
            for (int k = 0; k < 4; k++)
            {
                var rot = Quaternion.Euler(0f, 0f, k * 90f);
                Part(blades, PrimitiveType.Cube, "Blade", rot * new Vector3(0f, 0.024f, 0f), new Vector3(0.02f, 0.04f, 0.002f), bladeMat, new Vector3(0f, 0f, k * 90f), false);
            }
            Part(blades, PrimitiveType.Sphere, "Hub", new Vector3(0f, 0f, 0.004f), new Vector3(0.018f, 0.018f, 0.012f), p.Mat("White Plastic", new Color(0.95f, 0.95f, 0.97f), "checker", new Vector2(2, 6)), default, false);
            t.focusRegion = blades; t.focusRadius = 0.05f;
            return Finish(root, t);
        }

        static GameObject BuildGrinder(Palette p)
        {
            var root = NewObject("Crank Grinder", GraspType.PowerGrip, ActivationType.Crank,
                "Boxy body is held in one hand while the crank on top invites a turning motion (hold the trigger to turn it).", 0.7f, out var t);
            var tr = root.transform;
            var body = Part(tr, PrimitiveType.Cube, "Body", Vector3.zero, new Vector3(0.08f, 0.1f, 0.08f), p.Mat("Light Wood", new Color(0.85f, 0.68f, 0.45f), "noise", new Vector2(1, 1)));
            var jitter = body.AddComponent<OscillateOnActivate>();
            jitter.frequencyHz = 7f; jitter.rotationAmplitudeDeg = new Vector3(0.4f, 0f, 0.4f);
            var metal = p.Mat("Metal Stripes", new Color(0.75f, 0.76f, 0.8f), "stripes", Vector2.one);
            Part(tr, PrimitiveType.Cylinder, "Lid", new Vector3(0f, 0.055f, 0f), new Vector3(0.062f, 0.008f, 0.062f), metal, default, false);
            var crank = Pivot(tr, "Crank", new Vector3(0f, 0.066f, 0f));
            var spin = crank.gameObject.AddComponent<SpinOnActivate>();
            spin.localAxis = Vector3.up; spin.maxRevPerSec = 1.2f; spin.spinUpTime = 0.15f; spin.spinDownTime = 0.15f;
            Part(crank, PrimitiveType.Cylinder, "Spindle", new Vector3(0f, 0.006f, 0f), new Vector3(0.012f, 0.008f, 0.012f), metal, default, false);
            Part(crank, PrimitiveType.Cube, "Arm", new Vector3(0.035f, 0.012f, 0f), new Vector3(0.075f, 0.007f, 0.014f), metal, default, false);
            Part(crank, PrimitiveType.Cylinder, "Knob", new Vector3(0.07f, 0.028f, 0f), new Vector3(0.016f, 0.016f, 0.016f), p.Mat("Dark Wood", new Color(0.35f, 0.22f, 0.12f), "noise", Vector2.one), default, false);
            t.focusRegion = crank; t.focusRadius = 0.08f;
            return Finish(root, t);
        }

        static GameObject BuildHammer(Palette p)
        {
            var root = NewObject("Hammer", GraspType.PowerGrip, ActivationType.Strike,
                "Long handle invites a power grasp near its end for leverage. Strike the table (or swing and stop) to make the head ring.", 0.6f, out var t);
            var tr = root.transform;
            Part(tr, PrimitiveType.Cylinder, "Handle", new Vector3(0f, 0f, 0.07f), new Vector3(0.028f, 0.15f, 0.028f), p.Mat("Wood Stripes", new Color(0.72f, 0.5f, 0.3f), "stripes", new Vector2(2, 1)), AlongZ);
            var head = Pivot(tr, "Head", new Vector3(0f, 0f, 0.21f));
            Part(head, PrimitiveType.Cube, "Head Block", Vector3.zero, new Vector3(0.032f, 0.11f, 0.034f), p.Mat("Steel", new Color(0.55f, 0.57f, 0.62f), "checker", new Vector2(1, 3)));
            Part(head, PrimitiveType.Cylinder, "Face", new Vector3(0f, -0.06f, 0f), new Vector3(0.036f, 0.008f, 0.036f), p.Mat("Metal Stripes", new Color(0.75f, 0.76f, 0.8f), "stripes", Vector2.one), default, false);
            var strike = Pivot(head, "Strike Point", new Vector3(0f, -0.068f, 0f));
            var dust = Pivot(strike, "Impact Dust", Vector3.zero, new Vector3(90f, 0f, 0f));
            var ps = dust.gameObject.AddComponent<ParticleSystem>();
            ConfigureParticles(ps, p, new Color(0.8f, 0.75f, 0.65f, 0.8f), 0.35f, 0.6f, 0.006f, 0.016f, 60f, 120);
            var wob = head.gameObject.AddComponent<StrikeWobble>();
            wob.strikePoint = strike; wob.wobblePart = head; wob.impactParticles = ps;
            t.focusRegion = head; t.focusRadius = 0.065f;
            return Finish(root, t);
        }

        static GameObject BuildRattle(Palette p)
        {
            var root = NewObject("Clear Rattle", GraspType.PowerGrip, ActivationType.Shake,
                "Stick handle invites a power grasp; the clear chamber shows beads that rattle when the object is shaken.", 0.12f, out var t);
            var tr = root.transform;
            Part(tr, PrimitiveType.Cylinder, "Handle", Vector3.zero, new Vector3(0.024f, 0.06f, 0.024f), p.Mat("Wood Stripes", new Color(0.72f, 0.5f, 0.3f), "stripes", new Vector2(2, 1)), AlongZ);
            var chamber = Part(tr, PrimitiveType.Sphere, "Chamber", new Vector3(0f, 0f, 0.11f), Vector3.one * 0.09f, p.Mat("Glass", new Color(0.75f, 0.9f, 1f, 0.22f), "plain", Vector2.one, transparent: true));
            var beadMats = new[]
            {
                p.Mat("Bead Yellow", new Color(1f, 0.85f, 0.1f), "checker", new Vector2(2, 2)),
                p.Mat("Bead Magenta", new Color(0.95f, 0.2f, 0.6f), "checker", new Vector2(2, 2)),
                p.Mat("Bead Cyan", new Color(0.1f, 0.8f, 0.9f), "checker", new Vector2(2, 2)),
            };
            var rng = new System.Random(3);
            for (int i = 0; i < 6; i++)
            {
                var lp = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 0.4f;
                var bead = Part(chamber.transform, PrimitiveType.Sphere, "Bead", lp, Vector3.one * 0.17f, beadMats[i % 3], default, false);
                var rb = bead.AddComponent<RattleBody>();
                rb.freeRadius = 0.5f - 0.085f;
                rb.restitution = 0.45f + 0.05f * i;
            }
            t.focusRegion = chamber.transform; t.focusRadius = 0.05f;
            return Finish(root, t);
        }

        static GameObject BuildBottle(Palette p)
        {
            var root = NewObject("Water Bottle", GraspType.CylindricalGrip, ActivationType.Shake,
                "Cylindrical body invites a wrap grasp. Tilting or shaking it makes the water slosh behind the clear wall.", 0.6f, out var t);
            var tr = root.transform;
            var glass = p.Mat("Glass", new Color(0.75f, 0.9f, 1f, 0.22f), "plain", Vector2.one, transparent: true);
            Part(tr, PrimitiveType.Cylinder, "Bottle", Vector3.zero, new Vector3(0.068f, 0.11f, 0.068f), glass);
            Part(tr, PrimitiveType.Cylinder, "Neck", new Vector3(0f, 0.12f, 0f), new Vector3(0.03f, 0.012f, 0.03f), glass, default, false);
            Part(tr, PrimitiveType.Cylinder, "Cap", new Vector3(0f, 0.137f, 0f), new Vector3(0.032f, 0.008f, 0.032f), p.Mat("Blue Plastic", new Color(0.15f, 0.4f, 0.95f), "plain", Vector2.one), default, false);
            var water = Part(tr, PrimitiveType.Cylinder, "Water", new Vector3(0f, -0.03f, 0f), new Vector3(0.062f, 0.075f, 0.062f), p.Mat("Water", new Color(0.2f, 0.55f, 1f), "rings", new Vector2(1, 3)), default, false);
            water.AddComponent<LiquidSlosh>().container = tr;
            t.focusRegion = Pivot(tr, "Surface", new Vector3(0f, 0.04f, 0f));
            t.focusRadius = 0.045f;
            return Finish(root, t);
        }

        static GameObject BuildPhone(Palette p)
        {
            var root = NewObject("Smartphone", GraspType.PrecisionGrip, ActivationType.Autonomous,
                "Thin slab invites a precision grip with the screen toward you. It plays a clip by itself (HapticLens' original video case); the trigger pauses / resumes.", 0.18f, out var t);
            var tr = root.transform;
            var phone = Pivot(tr, "Phone", new Vector3(0f, 0.05f, 0f), new Vector3(20f, 0f, 0f));
            Part(phone, PrimitiveType.Cube, "Body", Vector3.zero, new Vector3(0.075f, 0.155f, 0.009f), p.Mat("Dark Plastic", new Color(0.12f, 0.12f, 0.14f), "plain", Vector2.one));
            var screen = Part(phone, PrimitiveType.Quad, "Screen", new Vector3(0f, 0f, -0.0047f), new Vector3(0.068f, 0.145f, 1f), p.Mat("Screen", Color.white, "plain", Vector2.one, unlit: true), default, false);
            screen.AddComponent<ScreenPlayback>();
            t.focusRegion = screen.transform; t.focusRadius = 0.06f;
            return Finish(root, t);
        }

        static GameObject BuildHeart(Palette p)
        {
            var root = NewObject("Squishy Heart", GraspType.SphericalGrip, ActivationType.Autonomous,
                "Soft round shape invites a whole-hand spherical grasp. It beats on its own; squeeze (trigger) to raise the heart rate.", 0.1f, out var t);
            var tr = root.transform;
            var col = root.AddComponent<SphereCollider>();
            col.radius = 0.045f;
            var heart = Pivot(tr, "Heart", Vector3.zero);
            heart.gameObject.AddComponent<HeartbeatPulse>();
            var red = p.Mat("Heart Red", new Color(0.9f, 0.15f, 0.25f), "checker", new Vector2(3, 3));
            Part(heart, PrimitiveType.Sphere, "Lobe L", new Vector3(-0.022f, 0.015f, 0f), Vector3.one * 0.055f, red, default, false);
            Part(heart, PrimitiveType.Sphere, "Lobe R", new Vector3(0.022f, 0.015f, 0f), Vector3.one * 0.055f, red, default, false);
            Part(heart, PrimitiveType.Cube, "Tip", new Vector3(0f, -0.012f, 0f), new Vector3(0.05f, 0.05f, 0.045f), red, new Vector3(0f, 0f, 45f), false);
            return Finish(root, t);
        }

        static GameObject BuildBlock(Palette p)
        {
            var root = NewObject("Wooden Block", GraspType.PowerGrip, ActivationType.None,
                "No moving parts: control condition. Any vibration comes only from how the block moves in the hand (most visible in Head View lens mode).", 0.3f, out var t);
            Part(root.transform, PrimitiveType.Cube, "Block", Vector3.zero, new Vector3(0.06f, 0.06f, 0.12f), p.Mat("Light Wood", new Color(0.85f, 0.68f, 0.45f), "noise", new Vector2(1, 1)));
            return Finish(root, t);
        }

        static void ConfigureParticles(ParticleSystem ps, Palette p, Color color, float lifetime, float speed, float sizeMin, float sizeMax, float coneAngle, int maxParticles)
        {
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.startLifetime = lifetime;
            main.startSpeed = speed;
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.gravityModifier = 0.05f;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneAngle;
            shape.radius = 0.002f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 2f));
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = p.ParticleMaterial();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // ------------------------------------------------------------------ generated assets

        /// <summary>Procedural textures and materials. Textured surfaces matter: phase-based motion needs visible texture.</summary>
        class Palette
        {
            readonly Dictionary<string, Texture2D> _tex = new Dictionary<string, Texture2D>();
            readonly Dictionary<string, Material> _mats = new Dictionary<string, Material>();
            readonly bool _urp = GraphicsSettings.currentRenderPipeline != null;
            Material _particle;

            public Material Mat(string name, Color color, string pattern, Vector2 tiling, bool transparent = false, bool unlit = false)
            {
                if (_mats.TryGetValue(name, out var cached)) return cached;
                string path = $"{GenDir}/{name}.mat";
                AssetDatabase.DeleteAsset(path);
                Shader shader = unlit
                    ? Shader.Find(_urp ? "Universal Render Pipeline/Unlit" : "Unlit/Texture")
                    : Shader.Find(_urp ? "Universal Render Pipeline/Lit" : "Standard");
                var m = new Material(shader) { name = name };
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
                if (m.HasProperty("_Color")) m.SetColor("_Color", color);
                if (pattern != "plain" || unlit)
                {
                    m.mainTexture = Texture(pattern);
                    m.mainTextureScale = tiling;
                }
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.25f);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.25f);
                if (transparent) MakeTransparent(m);
                AssetDatabase.CreateAsset(m, path);
                _mats[name] = m;
                return m;
            }

            public Material ParticleMaterial()
            {
                if (_particle != null) return _particle;
                _particle = AssetDatabase.GetBuiltinExtraResource<Material>("Default-ParticleSystem.mat");
                if (_particle == null || _urp)
                {
                    var sh = Shader.Find(_urp ? "Universal Render Pipeline/Particles/Unlit" : "Particles/Standard Unlit");
                    if (sh != null)
                    {
                        string path = $"{GenDir}/Particle.mat";
                        AssetDatabase.DeleteAsset(path);
                        _particle = new Material(sh) { name = "Particle" };
                        AssetDatabase.CreateAsset(_particle, path);
                    }
                }
                return _particle;
            }

            void MakeTransparent(Material m)
            {
                if (_urp)
                {
                    m.SetFloat("_Surface", 1f);
                    m.SetFloat("_Blend", 0f);
                    m.SetOverrideTag("RenderType", "Transparent");
                    m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                }
                else
                {
                    m.SetFloat("_Mode", 2f); // Fade
                    m.SetOverrideTag("RenderType", "Transparent");
                    m.DisableKeyword("_ALPHATEST_ON");
                    m.EnableKeyword("_ALPHABLEND_ON");
                    m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                }
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.renderQueue = (int)RenderQueue.Transparent;
            }

            Texture2D Texture(string pattern)
            {
                if (_tex.TryGetValue(pattern, out var t)) return t;
                const int n = 64;
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float v;
                        switch (pattern)
                        {
                            case "checker": v = (((x / 8) + (y / 8)) & 1) == 0 ? 1f : 0.62f; break;
                            case "stripes": v = ((x / 8) & 1) == 0 ? 1f : 0.3f; break;
                            case "rings": v = ((y / 8) & 1) == 0 ? 1f : 0.45f; break;
                            case "noise":
                                v = 0.55f + 0.45f * Mathf.PerlinNoise(x * 0.11f + 3.7f, y * 0.37f + 1.3f) * (0.75f + 0.25f * Mathf.Sin(x * 0.785f));
                                break;
                            default: v = 1f; break;
                        }
                        byte b = (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);
                        px[y * n + x] = new Color32(b, b, b, 255);
                    }
                tex.SetPixels32(px);
                tex.Apply();
                string path = $"{GenDir}/Tex_{pattern}.png";
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.filterMode = FilterMode.Bilinear;
                imp.mipmapEnabled = true;
                imp.SaveAndReimport();
                t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                _tex[pattern] = t;
                return t;
            }
        }
    }
}
