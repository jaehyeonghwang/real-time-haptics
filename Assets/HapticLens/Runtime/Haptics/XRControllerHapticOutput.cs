using UnityEngine;
using UnityEngine.XR;

namespace HapticLens
{
    /// <summary>
    /// Sends the envelope as a stream of overlapping haptic impulses to the XR controllers through the core
    /// UnityEngine.XR API (works with every XR plug-in, no extra package). The carrier frequency is not
    /// available on this API; use XRIHapticPlayerOutput to also send the frequency.
    /// </summary>
    public class XRControllerHapticOutput : HapticOutputBase
    {
        [Tooltip("Impulse duration as a multiple of the update period, so consecutive impulses overlap.")]
        [Range(1f, 4f)] public float durationOverlap = 1.5f;

        [Range(0f, 1f)] public float maxAmplitude = 1f;

        public override void Submit(in HapticFrame frame, float updatePeriod)
        {
            float duration = Mathf.Max(0.005f, updatePeriod * durationOverlap);
            Send(XRNode.LeftHand, HapticHand.Left, frame, duration);
            Send(XRNode.RightHand, HapticHand.Right, frame, duration);
        }

        void Send(XRNode node, HapticHand hand, in HapticFrame frame, float duration)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid) return;
            if (!Targets(frame.hand, hand)) return;
            if (!device.TryGetHapticCapabilities(out var caps) || !caps.supportsImpulse) return;
            float amp = frame.active ? Mathf.Clamp01(frame.amplitude) * maxAmplitude : 0f;
            if (amp <= 0f) device.StopHaptics();
            else device.SendHapticImpulse(0, amp, duration);
        }

        public override void Silence()
        {
            var l = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            var r = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (l.isValid) l.StopHaptics();
            if (r.isValid) r.StopHaptics();
        }
    }
}
