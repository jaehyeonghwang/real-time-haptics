using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
using UnityEngine.InputSystem;
#endif

namespace HapticLens
{
    /// <summary>
    /// Experiment conditions of the pure phase-based pipeline (no engine events, affordance gate or generated clips:
    /// every vibration comes from the HapticLens analysis of the rendered image).
    /// <list type="bullet">
    /// <item>B button (right controller) or B key: next condition, all on top of HapticLens' per-object sliding min-max
    /// normalisation: (1) Per-object (as is, the default; runtime default carrier), (2) + Material carrier (carrier
    /// frequency from the object's material, size, functional part and mass, <see cref="CarrierSettings"/>). The event layer (<see cref="EventLayerSettings"/>), lever gain, global scale and
    /// rigid motion removal stay in the code, off (they can be added to the list): none beat plain per-object normalisation.</item>
    /// <item>X button (left controller) or G key: next camera (MultiView by default; all 64 x 64 and 8 Hz, so only
    /// the camera differs).</item>
    /// </list>
    /// Every preset runs in <see cref="HapticPipelineMode.Baseline"/>: the controller sends each HapticLens frame
    /// straight to the outputs. <see cref="HapticHybridSynth"/> (affordance gate, HapticGen) is switched off.
    /// </summary>
    [DefaultExecutionOrder(90)]
    public class PipelinePresetSwitcher : MonoBehaviour
    {
        [Serializable]
        public class Preset
        {
            public string name;
            public LensMode lensMode;
            [Tooltip("Render only the held object. Off = the lens sees the whole scene like the eye (UI layer excluded).")]
            public bool isolateTarget = true;
            [Tooltip("Analysis image size.")]
            public AnalysisResolution resolution = AnalysisResolution.R64;
            [Tooltip("DoG motion frequency, Hz (8 Hz = 67 ms filter delay at 60 Hz).")]
            [Range(1f, 15f)] public float motionFreqHz = 8f;

            public Preset(string name, LensMode lensMode, bool isolateTarget = true)
            {
                this.name = name;
                this.lensMode = lensMode;
                this.isolateTarget = isolateTarget;
            }
        }

        /// <summary>A motion condition the B button selects.</summary>
        [Serializable]
        public class Condition
        {
            public string name;
            [Tooltip("One fixed range for every object instead of the per-object sliding min-max normalisation.")]
            public bool globalScale;
            [Tooltip("Output gain from the motion's distance from the grip point (moment).")]
            public bool lever;
            [Tooltip("Bursts where the screen motion jumps.")]
            public bool events;
            [Tooltip("Carrier frequency from the object's material, size, functional part and mass.")]
            [UnityEngine.Serialization.FormerlySerializedAs("timbre")]
            public bool carrier;

            public Condition(string name, bool globalScale = false, bool lever = false, bool events = false, bool carrier = false)
            {
                this.name = name;
                this.globalScale = globalScale;
                this.lever = lever;
                this.events = events;
                this.carrier = carrier;
            }
        }

        public HapticLensController controller;
        [Tooltip("Motion conditions the B button cycles; the first is applied at start.")]
        public List<Condition> motionConditions = new List<Condition>
        {
            new Condition("Per-object"),                              // HapticLens normalisation as is (default)
            new Condition("+ Material carrier", carrier: true),      // + carrier from material, size, part and mass
        };
        [Tooltip("Cameras the X button cycles; the first (MultiView) is applied at start.")]
        public List<Preset> cameras = new List<Preset>
        {
            new Preset("MultiView", LensMode.MultiView),             // three object-local views, object only
            new Preset("Object view", LensMode.ObjectCentered),      // one eye-positioned view, object only
            new Preset("Eye view", LensMode.HeadView, false),        // whole scene from the head
        };
        [Tooltip("Switch HapticHybridSynth (affordance gate, HapticGen clips, engine onsets) off, so only the screen drives the controllers.")]
        public bool disableAffordancePath = true;
        [Tooltip("At start, apply the first motion condition and the first camera.")]
        public bool applyOnStart = true;
        [Tooltip("Right controller B button cycles the motion conditions.")]
        public bool useBButton = true;
        [Tooltip("Keyboard key that cycles the motion conditions (desktop).")]
        public KeyCode key = KeyCode.B;
        [Tooltip("Left controller X button cycles the cameras.")]
        public bool useXButton = true;
        [Tooltip("Keyboard key that cycles the cameras (desktop).")]
        public KeyCode cameraKey = KeyCode.G;
        [Tooltip("Write the condition into the recorder's 'condition' column, so every CSV row says which condition it belongs to.")]
        public bool setRecorderCondition = true;
        [Tooltip("Seconds the condition stays in front of the eyes after a switch.")]
        [Range(0f, 5f)] public float toastSeconds = 1.6f;

        public static PipelinePresetSwitcher Instance { get; private set; }
        public List<Preset> Presets => cameras;
        /// <summary>Index of the active camera preset, -1 when the current settings match none.</summary>
        public int Current { get; private set; } = -1;
        public string CurrentName => Current >= 0 && Current < Presets.Count ? Presets[Current].name : null;
        /// <summary>Index of the active motion condition, -1 when the current settings match none.</summary>
        public int CurrentMotion { get; private set; } = -1;
        public string MotionName => CurrentMotion >= 0 && CurrentMotion < motionConditions.Count
            ? motionConditions[CurrentMotion].name : "custom";

        const int UiLayer = 5;
        TextMesh _toast;
        float _toastUntil;
        bool _bWasDown, _xWasDown;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
        InputAction _bAction, _xAction;
#endif

        void OnEnable()
        {
            Instance = this;
            if (controller == null) controller = GetComponent<HapticLensController>() ?? FindAnyObjectByType<HapticLensController>();
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _bAction = new InputAction("Next HapticLens motion condition", InputActionType.Button, "<XRController>{RightHand}/secondaryButton");
            _bAction.Enable();
            _xAction = new InputAction("Next HapticLens camera", InputActionType.Button, "<XRController>{LeftHand}/primaryButton");
            _xAction.Enable();
#endif
            Current = MatchCurrent();
            CurrentMotion = MatchMotion();
        }

        void Start()
        {
            if (disableAffordancePath && controller != null)
            {
                var synth = controller.GetComponent<HapticHybridSynth>() ?? FindAnyObjectByType<HapticHybridSynth>();
                if (synth != null) synth.enabled = false;
            }
            if (applyOnStart)
            {
                SetMotion(0, false);
                Apply(0, false);
            }
        }

        void OnDisable()
        {
            if (Instance == this) Instance = null;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _bAction?.Disable();
            _bAction?.Dispose();
            _bAction = null;
            _xAction?.Disable();
            _xAction?.Dispose();
            _xAction = null;
#endif
            if (_toast != null) Destroy(_toast.gameObject);
        }

        bool Matches(Preset p)
        {
            if (controller.mode != HapticPipelineMode.Baseline || p.lensMode != controller.ActiveLensMode) return false;
            if (controller.lens != null && p.isolateTarget != controller.lens.isolateTarget) return false;
            return controller.analysis.resolution == p.resolution && Mathf.Approximately(controller.analysis.motionFreqHz, p.motionFreqHz);
        }

        /// <summary>Index of the preset equal to the controller's current settings, or -1.</summary>
        int MatchCurrent()
        {
            if (controller == null) return -1;
            var list = Presets;
            for (int i = 0; i < list.Count; i++)
                if (Matches(list[i])) return i;
            return -1;
        }

        public void Next()
        {
            var list = Presets;
            if (list.Count == 0) return;
            Apply(Current < 0 ? 0 : (Current + 1) % list.Count);
        }

        public void Apply(int index) => Apply(index, true);

        void Apply(int index, bool announce)
        {
            var list = Presets;
            if (controller == null || index < 0 || index >= list.Count) return;
            var p = list[index];
            controller.mode = HapticPipelineMode.Baseline;
            if (controller.lens != null)
            {
                controller.lens.mode = p.lensMode;
                controller.lens.isolateTarget = p.isolateTarget;
            }
            controller.analysis.resolution = p.resolution;
            controller.analysis.motionFreqHz = p.motionFreqHz;
            Current = index;

            LogCondition("preset");
            Debug.Log($"[HapticLens] Preset {index + 1}/{list.Count}: {p.name} ({p.lensMode}, " +
                      $"{(p.isolateTarget ? "object only" : "whole scene")}, {(int)p.resolution}^2, {p.motionFreqHz:0.#} Hz, " +
                      $"{MotionName})");
            if (announce) ShowToast($"Camera {index + 1}/{list.Count}  {p.name}");
        }

        void Update()
        {
            var presets = Presets;
            if (Current < 0 || Current >= presets.Count || !Matches(presets[Current]))
            {
                int match = MatchCurrent(); // follows changes made in the Inspector
                if (match >= 0) Current = match;
            }

            if (CurrentMotion < 0 || CurrentMotion >= motionConditions.Count || !MatchesMotion(motionConditions[CurrentMotion]))
                CurrentMotion = MatchMotion();

            bool pressed = DesktopInput.KeyDown(key);
            if (useBButton)
            {
                bool down = BDown();
                if (down && !_bWasDown) pressed = true;
                _bWasDown = down;
            }
            if (pressed) NextMotion();

            bool camera = DesktopInput.KeyDown(cameraKey);
            if (useXButton)
            {
                bool down = XDown();
                if (down && !_xWasDown) camera = true;
                _xWasDown = down;
            }
            if (camera) Next();

            UpdateToast();
        }

        bool MatchesMotion(Condition c) =>
            controller != null && !controller.rigidMotion.enabled && controller.lever.enabled == c.lever &&
            controller.globalScale.enabled == c.globalScale && controller.events.enabled == c.events &&
            controller.carrier.enabled == c.carrier;

        int MatchMotion()
        {
            for (int i = 0; i < motionConditions.Count; i++)
                if (MatchesMotion(motionConditions[i])) return i;
            return -1;
        }

        /// <summary>Motion condition plus camera, e.g. "Hand removal | MultiView".</summary>
        public string ConditionName => $"{MotionName} | {CurrentName ?? "custom"}";

        public void NextMotion()
        {
            if (motionConditions.Count == 0) return;
            SetMotion(CurrentMotion < 0 ? 0 : (CurrentMotion + 1) % motionConditions.Count);
        }

        public void SetMotion(int index) => SetMotion(index, true);

        void SetMotion(int index, bool announce)
        {
            if (controller == null || index < 0 || index >= motionConditions.Count) return;
            var c = motionConditions[index];
            controller.rigidMotion.enabled = false;
            controller.lever.enabled = c.lever;
            controller.globalScale.enabled = c.globalScale;
            controller.events.enabled = c.events;
            controller.carrier.enabled = c.carrier;
            CurrentMotion = index;
            LogCondition("motion_condition");
            Debug.Log($"[HapticLens] Motion condition {index + 1}/{motionConditions.Count}: {c.name} " +
                      $"(events {(c.events ? "on" : "off")}, carrier {(c.carrier ? "on" : "off")}, global scale {(c.globalScale ? "on" : "off")}, lever {(c.lever ? "on" : "off")})");
            if (announce) ShowToast($"{index + 1}/{motionConditions.Count}  {c.name}");
        }

        void LogCondition(string kind)
        {
            var rec = controller != null ? controller.recorder : null;
            if (rec == null) return;
            if (setRecorderCondition) rec.condition = ConditionName;
            rec.LogEvent(kind, "", HapticHand.None, ConditionName);
        }

        bool XDown()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_xAction != null && _xAction.controls.Count > 0) return _xAction.IsPressed();
#endif
            var dev = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            return dev.isValid && dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool x) && x;
        }

        bool BDown()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_bAction != null && _bAction.controls.Count > 0) return _bAction.IsPressed();
#endif
            var dev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            return dev.isValid && dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool b) && b;
        }

        // ------------------------------------------------------------------ toast in front of the eyes (UI layer, never seen by the lens)

        void ShowToast(string text)
        {
            if (toastSeconds <= 0f) return;
            if (_toast == null)
            {
                var go = new GameObject("[HapticLens Preset Toast]") { layer = UiLayer };
                _toast = go.AddComponent<TextMesh>();
                _toast.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                go.GetComponent<MeshRenderer>().sharedMaterial = _toast.font.material;
                _toast.fontSize = 64;
                _toast.characterSize = 0.0022f;
                _toast.anchor = TextAnchor.MiddleCenter;
                _toast.alignment = TextAlignment.Center;
                _toast.color = new Color(1f, 0.85f, 0.2f);
            }
            _toast.text = text;
            _toast.gameObject.SetActive(true);
            _toastUntil = Time.unscaledTime + toastSeconds;
            UpdateToast();
        }

        void UpdateToast()
        {
            if (_toast == null || !_toast.gameObject.activeSelf) return;
            if (Time.unscaledTime > _toastUntil)
            {
                _toast.gameObject.SetActive(false);
                return;
            }
            var head = Camera.main;
            if (head == null) return;
            var t = head.transform;
            _toast.transform.SetPositionAndRotation(t.position + t.forward * 0.8f - t.up * 0.12f, t.rotation);
        }
    }
}
