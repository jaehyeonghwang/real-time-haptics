using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Marks a moving thing of a scene (a plate, a train, a car) as ground truth for the region comparison: every
    /// analysis frame <see cref="RegionHapticsController"/> measures how fast it moves relative to the user's body and
    /// in which regions it is (Eye, Hand, Around), and logs the sums per region next to the four vibration signals.
    /// The motion is measured at the 8 corners of the renderers' local bounds, so turning things (a fan, a turntable)
    /// count as well as moving ones.
    /// </summary>
    [DisallowMultipleComponent]
    public class RegionMotionSource : MonoBehaviour
    {
        public static readonly List<RegionMotionSource> All = new List<RegionMotionSource>();

        [Tooltip("Name in the log (default: the GameObject's name).")]
        public string label = "";
        [Tooltip("Faster than this (m/s) is a teleport (a train or car wrapping around): that sample counts as no motion.")]
        public float teleportSpeed = 60f;

        sealed class Track
        {
            public Vector3[] lastPos = new Vector3[0], lastVel = new Vector3[0];
            public bool init;
            public float speed, accel;
            public void Reset(int n) { lastPos = new Vector3[n]; lastVel = new Vector3[n]; init = false; speed = accel = 0f; }
        }

        Vector3[] _corners = new Vector3[0];
        readonly Track _body = new Track(), _frame = new Track();
        Vector3 _localCenter;

        public string Label => string.IsNullOrEmpty(label) ? name : label;
        /// <summary>Mean corner speed relative to the body at the last sample, m/s.</summary>
        public float Speed => _body.speed;
        /// <summary>Mean corner acceleration relative to the body at the last sample, m/s^2.</summary>
        public float Acceleration => _body.accel;
        /// <summary>Same, relative to the frame given to <see cref="SampleInFrame"/> (the held object's own frame).</summary>
        public float FrameSpeed => _frame.speed;
        public float FrameAcceleration => _frame.accel;
        public Vector3 Center => transform.TransformPoint(_localCenter);

        void OnEnable()
        {
            All.Add(this);
            RefreshBounds();
        }

        void OnDisable() => All.Remove(this);

        public void RefreshBounds()
        {
            var rends = GetComponentsInChildren<Renderer>();
            if (rends.Length == 0) { _corners = new[] { Vector3.zero }; _localCenter = Vector3.zero; }
            else
            {
                // Bounds in this transform's local space (children may move: taken once, at enable).
                var inv = transform.worldToLocalMatrix;
                Bounds b = default;
                bool any = false;
                foreach (var r in rends)
                {
                    if (r is ParticleSystemRenderer) continue;
                    var wb = r.bounds;
                    for (int k = 0; k < 8; k++)
                    {
                        var c = wb.center + Vector3.Scale(wb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                        var lc = inv.MultiplyPoint3x4(c);
                        if (!any) { b = new Bounds(lc, Vector3.zero); any = true; }
                        else b.Encapsulate(lc);
                    }
                }
                _localCenter = b.center;
                _corners = new Vector3[8];
                for (int k = 0; k < 8; k++)
                    _corners[k] = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
            }
            _body.Reset(_corners.Length);
            _frame.Reset(_corners.Length);
        }

        /// <summary>Samples the motion relative to <paramref name="body"/> (null = world) over <paramref name="dt"/>.</summary>
        public void Sample(Transform body, float dt) => SampleTrack(_body, body, dt);

        /// <summary>Samples the motion relative to <paramref name="frame"/> (the held object's frame: carrying it is no motion).</summary>
        public void SampleInFrame(Transform frame, float dt) => SampleTrack(_frame, frame, dt);

        void SampleTrack(Track t, Transform reference, float dt)
        {
            if (dt <= 1e-5f) return;
            float speed = 0f, accel = 0f;
            for (int k = 0; k < _corners.Length; k++)
            {
                Vector3 w = transform.TransformPoint(_corners[k]);
                Vector3 p = reference != null ? reference.InverseTransformPoint(w) : w;
                if (!t.init) { t.lastPos[k] = p; t.lastVel[k] = Vector3.zero; continue; }
                Vector3 v = (p - t.lastPos[k]) / dt;
                accel += ((v - t.lastVel[k]) / dt).magnitude;
                speed += v.magnitude;
                t.lastPos[k] = p;
                t.lastVel[k] = v;
            }
            int n = Mathf.Max(1, _corners.Length);
            bool teleported = t.init && speed / n > teleportSpeed;
            t.speed = t.init && !teleported ? speed / n : 0f;
            t.accel = t.init && !teleported ? accel / n : 0f;
            if (teleported) for (int k = 0; k < t.lastVel.Length; k++) t.lastVel[k] = Vector3.zero;
            t.init = true;
        }
    }
}
