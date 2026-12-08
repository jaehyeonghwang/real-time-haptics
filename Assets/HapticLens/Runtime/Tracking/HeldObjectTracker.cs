using System;
using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Keeps track of which HapticLensTarget is in which hand. The most recently grabbed object is the
    /// one that is analysed; when it is released the object still held in the other hand takes over.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class HeldObjectTracker : MonoBehaviour
    {
        static readonly List<HeldObjectTracker> s_Instances = new List<HeldObjectTracker>();

        readonly List<(HapticLensTarget target, HapticHand hand)> _held = new List<(HapticLensTarget, HapticHand)>();

        public HapticLensTarget Current => _held.Count > 0 ? _held[_held.Count - 1].target : null;
        public HapticHand CurrentHand => _held.Count > 0 ? _held[_held.Count - 1].hand : HapticHand.None;

        public event Action<HapticLensTarget, HapticHand> Grabbed;
        public event Action<HapticLensTarget, HapticHand> Released;

        void OnEnable() => s_Instances.Add(this);
        void OnDisable() => s_Instances.Remove(this);

        public static void NotifyGrab(HapticLensTarget target, HapticHand hand)
        {
            foreach (var t in s_Instances) t.Grab(target, hand);
        }

        public static void NotifyRelease(HapticLensTarget target, HapticHand hand)
        {
            foreach (var t in s_Instances) t.Release(target, hand);
        }

        public void Grab(HapticLensTarget target, HapticHand hand)
        {
            if (target == null) return;
            _held.RemoveAll(e => e.target == target || (hand != HapticHand.None && e.hand == hand));
            _held.Add((target, hand));
            Grabbed?.Invoke(target, hand);
        }

        public void Release(HapticLensTarget target, HapticHand hand)
        {
            int removed = _held.RemoveAll(e => e.target == target && (hand == HapticHand.None || e.hand == hand));
            if (removed > 0) Released?.Invoke(target, hand);
        }

        void LateUpdate()
        {
            // Drop destroyed or disabled targets.
            for (int i = _held.Count - 1; i >= 0; i--)
            {
                var t = _held[i].target;
                if (t == null || !t.isActiveAndEnabled) _held.RemoveAt(i);
            }
        }
    }
}
