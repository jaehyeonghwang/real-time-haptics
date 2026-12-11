using System;
using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// 1 s HapticGen vibration clips of the demo objects, one per (object, affordance), loaded from
    /// Resources/HapticGen/hapticgen_clips.json (made by Tools/hapticgen/generate_demo_clips.py).
    /// Each clip is an amplitude envelope (10 ms bins, peak 1) plus its dominant frequency: what the controller
    /// can play. This is the Afford2Hap vibration baseline, nothing in it comes from the screen.
    /// </summary>
    public static class HapticGenClips
    {
        [Serializable]
        public class Clip
        {
            public string @object;
            public string affordance;
            public string slug;
            public string prompt;
            public float frequencyHz;
            public float peak;
            public float[] envelope;

            public float DurationSec => envelope == null ? 0f : envelope.Length / Rate;

            /// <summary>Envelope at time t (s) from the clip start, linearly interpolated; 0 past the end.</summary>
            public float Sample(double t)
            {
                if (envelope == null || envelope.Length == 0 || t < 0) return 0f;
                double x = t * Rate;
                int i = (int)x;
                if (i >= envelope.Length - 1) return i == envelope.Length - 1 ? envelope[i] : 0f;
                float f = (float)(x - i);
                return Mathf.Lerp(envelope[i], envelope[i + 1], f);
            }
        }

        [Serializable] class Meta { public float envelopeRate = 100f; public float durationSec = 2f; }
        [Serializable] class File { public Meta meta; public Clip[] clips; }

        const string Path = "HapticGen/hapticgen_clips";
        static Dictionary<string, Clip> _clips;
        static float _rate = 100f;
        static bool _warned;

        public static float Rate { get { Load(); return _rate; } }
        public static bool Loaded { get { Load(); return _clips.Count > 0; } }

        public static bool TryGet(string objectName, string affordance, out Clip clip)
        {
            clip = null;
            if (string.IsNullOrEmpty(objectName) || string.IsNullOrEmpty(affordance)) return false;
            Load();
            return _clips.TryGetValue(Key(objectName, affordance), out clip);
        }

        static string Key(string o, string a) => o.Trim().ToLowerInvariant() + "|" + a.Trim().ToLowerInvariant();

        static void Load()
        {
            if (_clips != null) return;
            _clips = new Dictionary<string, Clip>();
            var asset = Resources.Load<TextAsset>(Path);
            if (asset == null)
            {
                if (!_warned) Debug.LogWarning($"[HapticLens] Resources/{Path}.json not found: no HapticGen clips.");
                _warned = true;
                return;
            }
            var file = JsonUtility.FromJson<File>(asset.text);
            if (file?.meta != null && file.meta.envelopeRate > 0f) _rate = file.meta.envelopeRate;
            if (file?.clips == null) return;
            foreach (var c in file.clips)
                if (c != null && !string.IsNullOrEmpty(c.@object) && !string.IsNullOrEmpty(c.affordance))
                    _clips[Key(c.@object, c.affordance)] = c;
        }
    }
}
