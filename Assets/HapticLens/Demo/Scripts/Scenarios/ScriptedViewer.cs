using System;
using UnityEngine;
using UnityEngine.XR;

namespace HapticLens.Demo
{
    /// <summary>
    /// Desktop stand-in for the headset: moves the view camera through a looping list of gaze keys (yaw, pitch
    /// relative to the body), as a pure function of the scene time, so every run looks at the same things at the
    /// same moments. Off while a headset is active (the HMD pose drives the camera). Hold the right mouse button to
    /// look around by hand instead.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class ScriptedViewer : MonoBehaviour
    {
        [Serializable]
        public struct GazeKey
        {
            public float time, yaw, pitch;
            public GazeKey(float time, float yaw, float pitch) { this.time = time; this.yaw = yaw; this.pitch = pitch; }
        }

        public Camera viewCamera;
        [Tooltip("The body (the rig): gaze and eye position are relative to it.")]
        public Transform body;
        public Vector3 eyeOffset = new Vector3(0f, 1.6f, 0f);
        [Tooltip("Gaze keys, sorted by time; the list loops after loopSec.")]
        public GazeKey[] keys = { new GazeKey(0f, 0f, 20f) };
        public float loopSec = 30f;
        [Tooltip("Small natural head sway, degrees.")]
        public float swayDeg = 1.2f;
        public bool onlyWithoutHeadset = true;
        public float mouseLookSpeed = 3f;

        float _manualYaw, _manualPitch;
        bool _manual;

        void Update()
        {
            if (viewCamera == null) viewCamera = Camera.main;
            if (viewCamera == null || (onlyWithoutHeadset && XRSettings.isDeviceActive)) return;
            Transform b = body != null ? body : viewCamera.transform.parent;
            float t = Time.timeSinceLevelLoad;
            Gaze(t, out float yaw, out float pitch);
            yaw += swayDeg * (Mathf.PerlinNoise(0.3f, t * 0.4f) * 2f - 1f);
            pitch += swayDeg * 0.6f * (Mathf.PerlinNoise(5.1f, t * 0.4f) * 2f - 1f);

            if (DesktopInput.MouseButton(1))
            {
                if (!_manual) { _manual = true; _manualYaw = yaw; _manualPitch = pitch; }
                Vector2 m = DesktopInput.MouseDelta;
                _manualYaw += m.x * mouseLookSpeed;
                _manualPitch = Mathf.Clamp(_manualPitch - m.y * mouseLookSpeed, -80f, 80f);
                yaw = _manualYaw;
                pitch = _manualPitch;
            }
            else _manual = false;

            Quaternion basis = b != null ? Quaternion.Euler(0f, b.eulerAngles.y, 0f) : Quaternion.identity;
            Vector3 origin = b != null ? b.position : Vector3.zero;
            viewCamera.transform.SetPositionAndRotation(origin + basis * eyeOffset, basis * Quaternion.Euler(pitch, yaw, 0f));
        }

        /// <summary>Gaze at scene time t: cosine-eased between keys, looping.</summary>
        public void Gaze(float t, out float yaw, out float pitch)
        {
            yaw = pitch = 0f;
            if (keys == null || keys.Length == 0) return;
            if (keys.Length == 1) { yaw = keys[0].yaw; pitch = keys[0].pitch; return; }
            float u = Mathf.Repeat(t, Mathf.Max(1e-3f, loopSec));
            int n = keys.Length;
            for (int i = 0; i < n; i++)
            {
                var a = keys[i];
                var b = keys[(i + 1) % n];
                float tb = i + 1 < n ? b.time : loopSec + keys[0].time;
                float ua = u < keys[0].time ? u + loopSec : u;
                if (ua >= a.time && ua < tb)
                {
                    float f = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * Mathf.Clamp01((ua - a.time) / Mathf.Max(1e-3f, tb - a.time)));
                    yaw = Mathf.LerpAngle(a.yaw, b.yaw, f);
                    pitch = Mathf.Lerp(a.pitch, b.pitch, f);
                    return;
                }
            }
            yaw = keys[n - 1].yaw;
            pitch = keys[n - 1].pitch;
        }
    }
}
