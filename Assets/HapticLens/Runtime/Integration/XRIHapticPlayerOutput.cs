#if HAPTICLENS_XRI3
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Feedback;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;

namespace HapticLens
{
    /// <summary>
    /// Sends the HapticLens amplitude to the controllers through XRI's HapticImpulsePlayer (OpenXR haptic action).
    /// The rig enables its controller objects only once they are tracked, so the players are searched again
    /// (inactive ones included) until found; until then, or if the rig has none, the impulse goes through the core
    /// UnityEngine.XR device API instead.
    /// </summary>
    public class XRIHapticPlayerOutput : HapticOutputBase
    {
        public HapticImpulsePlayer leftPlayer;
        public HapticImpulsePlayer rightPlayer;

        [Tooltip("Also send the HapticLens carrier frequency (220-400 Hz). Controller motors mostly ignore it, and some " +
                 "runtimes handle a non-default frequency badly, so it is off by default (0 = runtime default).")]
        public bool sendCarrierFrequency = false;

        [Tooltip("Impulse duration as a multiple of the update period, so consecutive impulses overlap.")]
        [Range(1f, 4f)] public float durationOverlap = 1.5f;

        [Range(0f, 1f)] public float maxAmplitude = 1f;

        [Tooltip("Use the core XR device API when no HapticImpulsePlayer is found for a hand.")]
        public bool fallbackToCoreXR = true;

        [Tooltip("Turn off every other haptic source of the rig (XRI SimpleHapticFeedback hover / select pulses), so the " +
                 "controllers only play what HapticLens derives from the image.")]
        public bool exclusive = true;

        float _nextSearch;
        float _lastAmp;
        string _lastRoute = "-";

        public override string Status =>
            $"XRI players L:{(leftPlayer != null ? "ok" : "-")} R:{(rightPlayer != null ? "ok" : "-")}  -> {_lastRoute} {_lastAmp:0.00}";

        void Start() => AutoAssign();

        /// <summary>Disables XRI's hover / select haptic pulses so they cannot mix with the HapticLens output.</summary>
        public static int DisableOtherHaptics()
        {
            int n = 0;
            foreach (var fb in FindObjectsByType<SimpleHapticFeedback>(FindObjectsInactive.Include))
            {
                if (!fb.enabled) continue;
                fb.enabled = false;
                n++;
            }
            if (n > 0) Debug.Log($"[HapticLens] Disabled {n} XRI SimpleHapticFeedback component(s): only HapticLens haptics play.");
            return n;
        }

        /// <summary>Finds the players of the XR rig by their hierarchy names ("Left ..." / "Right ..."), inactive included.</summary>
        public void AutoAssign()
        {
            if (exclusive) DisableOtherHaptics();
            var players = FindObjectsByType<HapticImpulsePlayer>(FindObjectsInactive.Include);
            foreach (var p in players)
            {
                var hand = HandOf(p.transform);
                if (hand == HapticHand.Left && leftPlayer == null) leftPlayer = p;
                if (hand == HapticHand.Right && rightPlayer == null) rightPlayer = p;
            }
        }

        static HapticHand HandOf(Transform t)
        {
            while (t != null)
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("left")) return HapticHand.Left;
                if (n.Contains("right")) return HapticHand.Right;
                t = t.parent;
            }
            return HapticHand.None;
        }

        void Update()
        {
            // Controllers (and their feedback components) can appear after Start: keep checking now and then,
            // also while nothing is held (hover pulses would otherwise play).
            if (Time.unscaledTime < _nextSearch) return;
            _nextSearch = Time.unscaledTime + (leftPlayer == null || rightPlayer == null ? 1f : 5f);
            AutoAssign();
        }

        public override void Submit(in HapticFrame frame, float updatePeriod)
        {
            float duration = Mathf.Max(0.005f, updatePeriod * durationOverlap);
            Send(leftPlayer, HapticHand.Left, frame, duration);
            Send(rightPlayer, HapticHand.Right, frame, duration);
        }

        void Send(HapticImpulsePlayer player, HapticHand hand, in HapticFrame frame, float duration)
        {
            if (!Targets(frame.hand, hand)) return;
            float amp = frame.active ? Mathf.Clamp01(frame.amplitude) * maxAmplitude : 0f;
            _lastAmp = amp;

            if (player != null && player.isActiveAndEnabled &&
                player.SendHapticImpulse(amp, amp > 0f ? duration : 0.001f,
                    sendCarrierFrequency || frame.sendFrequency ? frame.frequencyHz : 0f))
            {
                _lastRoute = $"{hand} (XRI)";
                return;
            }
            if (!fallbackToCoreXR) { _lastRoute = $"{hand} (no player)"; return; }

            var device = InputDevices.GetDeviceAtXRNode(hand == HapticHand.Left ? XRNode.LeftHand : XRNode.RightHand);
            if (!device.isValid) { _lastRoute = $"{hand} (no device)"; return; }
            if (amp <= 0f) device.StopHaptics();
            else device.SendHapticImpulse(0, amp, duration);
            _lastRoute = $"{hand} (core XR)";
        }

        public override void Silence()
        {
            _lastAmp = 0f;
            if (leftPlayer != null && leftPlayer.isActiveAndEnabled) leftPlayer.SendHapticImpulse(0f, 0.001f, 0f);
            if (rightPlayer != null && rightPlayer.isActiveAndEnabled) rightPlayer.SendHapticImpulse(0f, 0.001f, 0f);
            if (!fallbackToCoreXR) return;
            var l = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            var r = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (l.isValid) l.StopHaptics();
            if (r.isValid) r.StopHaptics();
        }
    }
}
#endif
