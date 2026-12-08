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
    /// Cycles the experiment conditions with the B button (right controller) or the B key:
    /// the eye view (whole scene from the head), Baseline on the object alone, Baseline with MultiView, and the
    /// proposed GatedHybrid with MultiView.
    /// A preset sets <see cref="HapticLensController.mode"/> and the lens framing that mode uses
    /// (<see cref="HapticLensLens.mode"/> in Baseline, <see cref="HandCameraSettings.lensMode"/> in GatedHybrid);
    /// the controller then rebuilds and silences the outputs. The list can be edited in the Inspector.
    /// </summary>
    [DefaultExecutionOrder(90)]
    public class PipelinePresetSwitcher : MonoBehaviour
    {
        [Serializable]
        public class Preset
        {
            public string name;
            public HapticPipelineMode mode;
            public LensMode lensMode;
            [Tooltip("Render only the held object. Off = the lens sees the whole scene like the eye (UI layer excluded).")]
            public bool isolateTarget = true;

            public Preset(string name, HapticPipelineMode mode, LensMode lensMode, bool isolateTarget = true)
            {
                this.name = name;
                this.mode = mode;
                this.lensMode = lensMode;
                this.isolateTarget = isolateTarget;
            }
        }

        public HapticLensController controller;
        public List<Preset> presets = new List<Preset>
        {
            // What the eye sees: head pose, fixed field of view, the whole scene (head, hand and background motion included).
            new Preset("Eye view", HapticPipelineMode.Baseline, LensMode.HeadView, false),
            // The first version: eye-positioned camera aimed at the held object, only the object rendered.
            new Preset("Baseline (object view)", HapticPipelineMode.Baseline, LensMode.ObjectCentered),
            new Preset("Baseline (MultiView)", HapticPipelineMode.Baseline, LensMode.MultiView),
            new Preset("Proposed (MultiView)", HapticPipelineMode.GatedHybrid, LensMode.MultiView),
        };
        [Tooltip("Right controller B button cycles the presets.")]
        public bool useBButton = true;
        [Tooltip("Keyboard key that cycles the presets (desktop).")]
        public KeyCode key = KeyCode.B;
        [Tooltip("Write the preset name into the recorder's 'condition' column, so every CSV row says which condition it belongs to.")]
        public bool setRecorderCondition = true;
        [Tooltip("Seconds the preset name stays in front of the eyes after a switch.")]
        [Range(0f, 5f)] public float toastSeconds = 1.6f;

        public static PipelinePresetSwitcher Instance { get; private set; }
        /// <summary>Index of the active preset, -1 when the current settings match none.</summary>
        public int Current { get; private set; } = -1;
        public string CurrentName => Current >= 0 && Current < presets.Count ? presets[Current].name : null;

        const int UiLayer = 5;
        TextMesh _toast;
        float _toastUntil;
        bool _bWasDown;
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

        /// <summary>Index of the preset equal to the controller's current settings, or -1.</summary>
        int MatchCurrent()
        {
            if (controller == null) return -1;
            for (int i = 0; i < presets.Count; i++)
            {
                var p = presets[i];
                if (p.mode == controller.mode && p.lensMode == controller.ActiveLensMode &&
                    (controller.lens == null || p.isolateTarget == controller.lens.isolateTarget)) return i;
            }
            return -1;
        }

        public void Next() => Apply(presets.Count == 0 ? -1 : (Current + 1) % presets.Count);

        public void Apply(int index)
        {
            if (controller == null || index < 0 || index >= presets.Count) return;
            var p = presets[index];
            controller.mode = p.mode;
            if (p.mode == HapticPipelineMode.Baseline)
            {
                if (controller.lens != null) controller.lens.mode = p.lensMode;
            }
            else controller.handCamera.lensMode = p.lensMode;
            if (controller.lens != null) controller.lens.isolateTarget = p.isolateTarget;
            Current = index;

            var rec = controller.recorder;
            if (rec != null)
            {
                if (setRecorderCondition) rec.condition = p.name;
                rec.LogEvent("preset", "", HapticHand.None, p.name);
            }
            Debug.Log($"[HapticLens] Preset {index + 1}/{presets.Count}: {p.name} ({p.mode}, {p.lensMode}, " +
                      $"{(p.isolateTarget ? "object only" : "whole scene")})");
            ShowToast($"{index + 1}/{presets.Count}  {p.name}");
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
