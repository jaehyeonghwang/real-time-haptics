using System;
using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Vibration expectations per affordance from Afford2Hap Exp. 1 (434 object-affordance pairs x 16 raters,
    /// pooled per affordance): whether people expect vibration for the action and how strong.
    /// Built by Tools/afford2hap/extract_vibration_expectations.py into Resources/Afford2Hap/affordance_gate.json.
    /// </summary>
    public static class AffordanceTable
    {
        public const string ResourcePath = "Afford2Hap/affordance_gate";

        [Serializable]
        public class Row
        {
            public string name;
            public int nItems, n;
            [Tooltip("Share of raters who wanted vibration.")]
            public float vibRate;
            [Tooltip("At least 8 of 16 raters wanted vibration (Afford2Hap's ON rule).")]
            public bool vibOn;
            [Tooltip("Mean intensity (weak 0.5, strong 1) of the raters who wanted vibration and chose one; -1 = none.")]
            public float amplitudeIfOn;
            public float pStrong;
        }

        [Serializable]
        class File
        {
            public Row[] affordances;
        }

        static Dictionary<string, Row> s_Rows;
        static bool s_Failed;

        public static bool Loaded => Rows != null;

        static Dictionary<string, Row> Rows
        {
            get
            {
                if (s_Rows != null || s_Failed) return s_Rows;
                var asset = Resources.Load<TextAsset>(ResourcePath);
                if (asset == null)
                {
                    s_Failed = true;
                    Debug.LogWarning($"[HapticLens] Affordance table Resources/{ResourcePath}.json not found: the affordance gate stays open.");
                    return null;
                }
                var file = JsonUtility.FromJson<File>(asset.text);
                s_Rows = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
                if (file?.affordances != null)
                    foreach (var r in file.affordances)
                        if (!string.IsNullOrEmpty(r.name)) s_Rows[r.name] = r;
                return s_Rows;
            }
        }

        /// <summary>The row of an affordance of the Afford2Hap taxonomy (case-insensitive), or false.</summary>
        public static bool TryGet(string affordance, out Row row)
        {
            row = null;
            var rows = Rows;
            return rows != null && !string.IsNullOrEmpty(affordance) && rows.TryGetValue(affordance, out row);
        }
    }
}
