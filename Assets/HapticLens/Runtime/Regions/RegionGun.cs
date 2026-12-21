using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// A gun: the trigger of the hand that holds it (<see cref="RegionGrabbable"/>) fires it, once per pull or, if
    /// <see cref="automatic"/>, at <see cref="roundsPerSec"/> while held. A shot kicks the recoil parts (children:
    /// in the gun's own frame, so they are the Hand region's motion), flashes, ejects a casing and hits what is in
    /// front of the muzzle (<see cref="RegionHitReact"/>). A background shooter (<see cref="scheduled"/>) fires on
    /// its own in a repeating time window instead.
    /// </summary>
    public class RegionGun : MonoBehaviour
    {
        public RegionGrabbable grab;
        public RegionImpulse[] recoil = new RegionImpulse[0];
        public Transform muzzle;
        public Transform ejectPort;
        public GameObject flash;
        public bool automatic;
        public float roundsPerSec = 10f;
        public float range = 60f;
        public Material casingMaterial;
        [Tooltip("Layer of the ejected casings: UI (5), which the region lens never renders. The user sees them; the " +
                 "vibration does not follow them (in Eye / Around they would be motion caused by the user's own shooting " +
                 "without the gun's own recoil). Shots pass through them.")]
        [Range(0, 31)] public int casingLayer = 5;

        [Header("Background shooter (no hand)")]
        public bool scheduled;
        public float schedulePeriod = 20f;
        public float scheduleStart = 2f, scheduleEnd = 8f;
        public float shotInterval = 0.4f;

        float _next;
        bool _wasDown;
        float _flashUntil;
        Collider[] _own;
        readonly Queue<GameObject> _casings = new Queue<GameObject>();
        static readonly RaycastHit[] s_hits = new RaycastHit[16];

        void Awake()
        {
            _own = GetComponentsInChildren<Collider>(true);
            if (flash != null) flash.SetActive(false);
        }

        void OnDisable()
        {
            while (_casings.Count > 0) { var c = _casings.Dequeue(); if (c != null) Destroy(c); }
        }

        void Update()
        {
            float now = Time.timeSinceLevelLoad;
            bool down;
            float interval;
            if (scheduled)
            {
                float u = Mathf.Repeat(now, schedulePeriod);
                down = u >= scheduleStart && u < scheduleEnd;
                interval = Mathf.Max(0.05f, shotInterval);
            }
            else
            {
                down = grab != null && grab.IsHeld && grab.Trigger > 0.6f;
                interval = 1f / Mathf.Max(0.5f, roundsPerSec);
            }
            bool repeat = scheduled || automatic;
            if (down && !_wasDown) { Fire(); _next = now + interval; }
            else if (down && repeat && now >= _next) { Fire(); _next = Mathf.Max(_next + interval, now); }
            _wasDown = down;
            if (flash != null)
            {
                bool on = Time.time < _flashUntil;
                if (flash.activeSelf != on) flash.SetActive(on);
            }
        }

        public void Fire()
        {
            foreach (var r in recoil) if (r != null) r.Kick(Random.Range(0.85f, 1.1f));
            _flashUntil = Time.time + 0.04f;
            Eject();
            if (muzzle == null) return;
            int n = Physics.RaycastNonAlloc(muzzle.position, muzzle.forward, s_hits, range, ~(1 << casingLayer), QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            RaycastHit hit = default;
            for (int i = 0; i < n; i++)
            {
                if (s_hits[i].distance >= best || IsOwn(s_hits[i].collider)) continue;
                best = s_hits[i].distance;
                hit = s_hits[i];
            }
            if (best < float.MaxValue)
            {
                var react = hit.collider.GetComponentInParent<RegionHitReact>();
                if (react != null) react.Hit(hit.point, muzzle.forward);
            }
        }

        bool IsOwn(Collider c)
        {
            foreach (var o in _own) if (o == c) return true;
            return false;
        }

        void Eject()
        {
            if (ejectPort == null) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Casing";
            go.layer = casingLayer;
            go.transform.SetPositionAndRotation(ejectPort.position, ejectPort.rotation * Quaternion.Euler(0f, 0f, 90f));
            go.transform.localScale = new Vector3(0.011f, 0.012f, 0.011f);
            var r = go.GetComponent<Renderer>();
            if (casingMaterial != null) r.sharedMaterial = casingMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var col = go.GetComponent<Collider>();
            foreach (var o in _own) if (o != null) Physics.IgnoreCollision(col, o);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.01f;
            rb.linearVelocity = ejectPort.right * Random.Range(1.2f, 2f) + ejectPort.up * Random.Range(1f, 1.8f);
            rb.angularVelocity = Random.insideUnitSphere * 30f;
            _casings.Enqueue(go);
            while (_casings.Count > 30) { var old = _casings.Dequeue(); if (old != null) Destroy(old); }
            Destroy(go, 3f);
        }
    }
}
