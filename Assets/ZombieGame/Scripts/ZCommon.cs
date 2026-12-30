using System;
using UnityEngine;

namespace ZombieGame
{
    public enum GunKind { Pistol, MachineGun }
    public enum ZombieKind { Normal, Kid, Pumpkin, Big }

    /// <summary>What reaches the controllers.</summary>
    public enum FeelMode
    {
        /// <summary>A thing vibrates only while the player sees it (in the view of either eye, not behind a wall).</summary>
        VisibleOnly,
        /// <summary>Seen or not, for comparison.</summary>
        Everything,
        Off,
    }

    public static class ZLayers
    {
        /// <summary>Hit boxes of zombies and pumpkins.</summary>
        public const int Body = 26;
        /// <summary>Things that hide what is behind them (crypts, trunks, big stones).</summary>
        public const int Wall = 27;
        public const int ShotMask = (1 << 0) | (1 << Body) | (1 << Wall);
        public const int SightMask = 1 << Wall;
    }

    /// <summary>Damped spring, integrated exactly, so it behaves the same at 60, 72 and 120 Hz.</summary>
    [Serializable]
    public struct ZSpring
    {
        public float x, v;

        public void Step(float target, float hz, float damping, float dt)
        {
            float w = 2f * Mathf.PI * hz, z = Mathf.Clamp(damping, 0.01f, 0.98f), wd = w * Mathf.Sqrt(1f - z * z);
            float e = Mathf.Exp(-z * w * dt), c = Mathf.Cos(wd * dt), s = Mathf.Sin(wd * dt);
            float a = x - target, b = (v + z * w * a) / wd;
            x = target + e * (a * c + b * s);
            v = e * ((b * wd - z * w * a) * c - (a * wd + z * w * b) * s);
        }

        public void Kick(float dv) => v += dv;
        public void Reset(float value = 0f) { x = value; v = 0f; }
    }

    public static class ZMath
    {
        /// <summary>0..1 with an overshoot at the end: things pop into place.</summary>
        public static float PopIn(float t)
        {
            t = Mathf.Clamp01(t) - 1f;
            const float s = 1.9f;
            return t * t * ((s + 1f) * t + s) + 1f;
        }

        public static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        /// <summary>Signed angle around the vertical from <paramref name="from"/> to <paramref name="to"/>, degrees.</summary>
        public static float Yaw(Vector3 from, Vector3 to)
        {
            from.y = 0f; to.y = 0f;
            return Vector3.SignedAngle(from, to, Vector3.up);
        }

        public static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}
