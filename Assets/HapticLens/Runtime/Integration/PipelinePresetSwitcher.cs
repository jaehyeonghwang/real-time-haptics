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
    /// Cycles experiment conditions with the B button (right controller) or the B key.
    /// Two lists: the ablation of the proposed method (default) and the comparison conditions. A preset sets the
    /// pipeline mode, the lens framing that mode uses (<see cref="HapticLensLens.mode"/> in Baseline,
    /// <see cref="HandCameraSettings.lensMode"/> in GatedHybrid), the isolation, the analysis resolution and DoG
    /// band (all presets: 64 x 64, 8 Hz, so only the ablated part differs) and the onset / tail gains of
    /// <see cref="HapticHybridSynth"/>. The controller then rebuilds and silences the outputs.
    /// </summary>
    [DefaultExecutionOrder(90)]
    public class PipelinePresetSwitcher : MonoBehaviour
    {
        public enum PresetSet
        {
            /// <summary>Full proposed method, then one part removed at a time, then the eye-view reference.</summary>
            Ablation,
            /// <summary>Eye view / Baseline object view / Baseline MultiView / Proposed.</summary>
            Conditions,
        }

        [Serializable]
        public class Preset
        {
            public string name;
            public HapticPipelineMode mode;
            public LensMode lensMode;
            [Tooltip("Render only the held object. Off = the lens sees the whole scene like the eye (UI layer excluded).")]
            public bool isolateTarget = true;
            [Tooltip("Analysis image size (Baseline: controller.analysis, GatedHybrid: controller.handCamera).")]
            public AnalysisResolution resolution = AnalysisResolution.R64;
            [Tooltip("DoG motion frequency, Hz (8 Hz = 67 ms filter delay at 60 Hz).")]
            [Range(1f, 15f)] public float motionFreqHz = 8f;
            [Tooltip("GatedHybrid: engine onset gain (0 = no onset).")]
            [Range(0f, 2f)] public float onsetGain = 1f;
            [Tooltip("GatedHybrid: screen tail gain (0 = no HapticLens tail).")]
            [Range(0f, 2f)] public float tailGain = 1f;

            public Preset(string name, HapticPipelineMode mode, LensMode lensMode, bool isolateTarget = true,
                float onsetGain = 1f, float tailGain = 1f)
            {
                this.name = name;
                this.mode = mode;
                this.lensMode = lensMode;
                this.isolateTarget = isolateTarget;
                this.onsetGain = onsetGain;
                this.tailGain = tailGain;
            }
        }

        const HapticPipelineMode B = HapticPipelineMode.Baseline, H = HapticPipelineMode.GatedHybrid;

        public HapticLensController controller;
        [Tooltip("Which list the B button cycles.")]
        public PresetSet set = PresetSet.Ablation;
        public List<Preset> ablation = new List<Preset>
        {
            new Preset("A0 Full", H, LensMode.MultiView),
            new Preset("A1 -Gate", B, LensMode.MultiView),                        // screen curve always on
            new Preset("A2 -Tail", H, LensMode.MultiView, true, 1f, 0f),          // engine onset only
            new Preset("A3 -Onset", H, LensMode.MultiView, true, 0f, 1f),         // gate + screen tail only
            new Preset("A4 -MultiView", H, LensMode.ObjectCentered),              // single eye-positioned view
            new Preset("R Eye view", B, LensMode.HeadView, false),                // whole scene from the head
        };
        public List<Preset> conditions = new List<Preset>
        {
            new Preset("Eye view", B, LensMode.HeadView, false),
            new Preset("Baseline (object view)", B, LensMode.ObjectCentered),
            new Preset("Baseline (MultiView)", B, LensMode.MultiView),
            new Preset("Proposed (MultiView)", H, LensMode.MultiView),
        };
        [Tooltip("At start, apply the preset that matches the current settings (or the first one), so every " +
                 "setting of the condition, gains and resolution included, is in force from the first frame.")]
        public bool applyOnStart = true;
        [Tooltip("Right controller B button cycles the presets.")]
        public bool useBButton = true;
        [Tooltip("Keyboard key that cycles the presets (desktop).")]
        public KeyCode key = KeyCode.B;
        [Tooltip("Write the preset name into the recorder's 'condition' column, so every CSV row says which condition it belongs to.")]
        public bool setRecorderCondition = true;
        [Tooltip("Seconds the preset name stays in front of the eyes after a switch.")]
        [Range(0f, 5f)] public float toastSeconds = 1.6f;

        public static PipelinePresetSwitcher Instance { get; private set; }
        public List<Preset> Presets => set == PresetSet.Ablation ? ablation : conditions;
        /// <summary>Index of the active preset, -1 when the current settings match none.</summary>
        public int Current { get; private set; } = -1;
        public string CurrentName => Current >= 0 && Current < Presets.Count ? Presets[Current].name : null;

        const int UiLayer = 5;
        TextMesh _toast;
        float _toastUntil;
        bool _bWasDown;
        HapticHybridSynth _synth;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
        InputAction _bAction;
#endif

        void OnEnable()
        {
            Instance = this;
            if (controller == null) controller = GetComponent<HapticLensController>() ?? FindAnyObjectByType<HapticLensController>();
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _bAction = new InputAction("Next HapticLens preset", InputActionType.Button, "<XRController>{RightHand}/secondaryButton");
            _bAction.Enable();
#endif
            Current = MatchCurrent();
        }

        void Start()
        {
            if (applyOnStart) Apply(Mathf.Max(0, MatchCurrent()), false);
        }

        void OnDisable()
        {
            if (Instance == this) Instance = null;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _bAction?.Disable();
            _bAction?.Dispose();
            _bAction = null;
#endif
            if (_toast != null) Destroy(_toast.gameObject);
        }

        HapticHybridSynth Synth
        {
            get
            {
                if (_synth == null && controller != null)
                    _synth = controller.GetComponent<HapticHybridSynth>() ?? FindAnyObjectByType<HapticHybridSynth>();
                return _synth;
            }
        }

        bool Matches(Preset p)
        {
            if (p.mode != controller.mode || p.lensMode != controller.ActiveLensMode) return false;
            if (controller.lens != null && p.isolateTarget != controller.lens.isolateTarget) return false;
            bool baseline = p.mode == HapticPipelineMode.Baseline;
            var res = baseline ? controller.analysis.resolution : controller.handCamera.resolution;
            float freq = baseline ? controller.analysis.motionFreqHz : controller.handCamera.motionFreqHz;
            if (res != p.resolution || !Mathf.Approximately(freq, p.motionFreqHz)) return false;
            if (p.mode == HapticPipelineMode.GatedHybrid && Synth != null &&
                (!Mathf.Approximately(Synth.onsetGain, p.onsetGain) || !Mathf.Approximately(Synth.tailGain, p.tailGain)))
                return false;
            return true;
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

        public void Next() => Apply(Presets.Count == 0 ? -1 : (Current + 1) % Presets.Count);

        public void Apply(int index) => Apply(index, true);

        void Apply(int index, bool announce)
        {
            var list = Presets;
            if (controller == null || index < 0 || index >= list.Count) return;
            var p = list[index];
            controller.mode = p.mode;
            if (p.mode == HapticPipelineMode.Baseline)
            {
                if (controller.lens != null) controller.lens.mode = p.lensMode;
                controller.analysis.resolution = p.resolution;
                controller.analysis.motionFreqHz = p.motionFreqHz;
            }
            else
            {
                controller.handCamera.lensMode = p.lensMode;
                controller.handCamera.resolution = p.resolution;
                controller.handCamera.motionFreqHz = p.motionFreqHz;
                if (Synth != null)
                {
                    Synth.onsetGain = p.onsetGain;
                    Synth.tailGain = p.tailGain;
                }
            }
            if (controller.lens != null) controller.lens.isolateTarget = p.isolateTarget;
            Current = index;

            var rec = controller.recorder;
            if (rec != null)
            {
                if (setRecorderCondition) rec.condition = p.name;
                rec.LogEvent("preset", "", HapticHand.None, p.name);
            }
            Debug.Log($"[HapticLens] Preset {index + 1}/{list.Count}: {p.name} ({p.mode}, {p.lensMode}, " +
                      $"{(p.isolateTarget ? "object only" : "whole scene")}, {(int)p.resolution}^2, {p.motionFreqHz:0.#} Hz" +
                      (p.mode == HapticPipelineMode.GatedHybrid ? $", onset x{p.onsetGain:0.##}, tail x{p.tailGain:0.##})" : ")"));
            if (announce) ShowToast($"{index + 1}/{list.Count}  {p.name}");
        }

        void Update()
        {
            int match = MatchCurrent(); // follows changes made in the Inspector
            if (match >= 0) Current = match;

            bool pressed = DesktopInput.KeyDown(key);
            if (useBButton)
            {
                bool down = BDown();
                if (down && !_bWasDown) pressed = true;
                _bWasDown = down;
            }
            if (pressed) Next();

            UpdateToast();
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
