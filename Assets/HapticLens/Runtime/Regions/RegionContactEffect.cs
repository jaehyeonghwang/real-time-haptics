using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// What a running tool does to what it touches: while the tool's tip is inside the zone (a box: the zone
    /// transform's position, rotation and scale), this object's <see cref="RegionActivation"/> follows the tool's level
    /// (dust flying off a drilled pillar, chips off a board, sparks off a ground bar). The user sees it; the region lens
    /// does not (<see cref="hideFromLens"/>): it is motion the user's own tool makes, so in Eye / Around it would vibrate
    /// without the tool, and the tool itself already vibrates through Hand.
    /// </summary>
    [DefaultExecutionOrder(-65)]
    [RequireComponent(typeof(RegionActivation))]
    public class RegionContactEffect : MonoBehaviour
    {
        [Tooltip("The tool's activation (on the grabbable tool).")]
        public RegionActivation tool;
        [Tooltip("The working point of the tool (blade, bit, pad).")]
        public Transform tip;
        [Tooltip("Box where the tool works: a transform whose scale is the box size.")]
        public Transform zone;
        [Tooltip("Extra distance around the box, metres.")]
        public float margin = 0.01f;
        [Tooltip("Move to the tip while it works (dust at the spot being drilled).")]
        public bool followTip;
        [Tooltip("Show the renderers under this object only while it works (dust, chips, sparks).")]
        public bool hideWhenIdle;
        [Tooltip("Put the renderers on lensLayer (UI, never rendered by the region lens) and leave the effect out of the " +
                 "ground truth: the user sees it, no condition vibrates with it.")]
        public bool hideFromLens = true;
        [Range(0, 31)] public int lensLayer = 5;

        public bool Touching { get; private set; }
        RegionActivation _self;
        Renderer[] _renderers = new Renderer[0];
        bool _shown = true;

        void Awake()
        {
            _self = GetComponent<RegionActivation>();
            _self.controlled = true;
            _renderers = GetComponentsInChildren<Renderer>(true);
            if (hideFromLens)
            {
                foreach (var r in _renderers) if (r != null) r.gameObject.layer = lensLayer;
                foreach (var src in GetComponentsInChildren<RegionMotionSource>(true)) src.enabled = false;
            }
            if (hideWhenIdle) Show(false);
        }

        void Show(bool on)
        {
            if (_shown == on) return;
            _shown = on;
            foreach (var r in _renderers) if (r != null) r.enabled = on;
        }

        void Update()
        {
            Touching = tool != null && tip != null && zone != null && Inside(tip.position);
            float level = Touching ? tool.Level : 0f;
            _self.target = level;
            if (followTip && Touching && level > 0.01f) transform.position = tip.position;
            if (hideWhenIdle) Show(_self.Level > 0.02f);
        }

        bool Inside(Vector3 p)
        {
            Vector3 local = Quaternion.Inverse(zone.rotation) * (p - zone.position);
            Vector3 half = zone.lossyScale * 0.5f;
            return Mathf.Abs(local.x) <= Mathf.Abs(half.x) + margin && Mathf.Abs(local.y) <= Mathf.Abs(half.y) + margin
                   && Mathf.Abs(local.z) <= Mathf.Abs(half.z) + margin;
        }
    }
}
