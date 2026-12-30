using UnityEngine;

namespace ZombieGame
{
    /// <summary>Small life of the graveyard: floating islands and clouds drift, lamps flicker, the lamp in the hand swings.</summary>
    public class ZScenery : MonoBehaviour
    {
        public Transform[] floating = new Transform[0];
        public Transform clouds;
        public Light[] lamps = new Light[0];
        [Tooltip("Swings under the hand.")] public Transform handLamp;
        public Transform handLampHook;

        [Header("Quality while the game runs (put back afterwards)")]
        [Tooltip("The island is small: near shadows are sharper with this, m.")] public float shadowDistance = 42f;
        [Tooltip("Smoother edges in the headset.")] public int antiAliasing = 4;

        Vector3[] _home;
        float[] _power;
        ZSpring _x, _z;
        Vector3 _last, _lastVel;

        float _shadowsBefore;
        int _edgesBefore;

        void OnEnable()
        {
            _shadowsBefore = QualitySettings.shadowDistance;
            _edgesBefore = QualitySettings.antiAliasing;
            QualitySettings.shadowDistance = shadowDistance;
            QualitySettings.antiAliasing = antiAliasing;
        }

        void OnDisable()
        {
            QualitySettings.shadowDistance = _shadowsBefore;
            QualitySettings.antiAliasing = _edgesBefore;
        }

        void Start()
        {
            _home = new Vector3[floating.Length];
            for (int i = 0; i < floating.Length; i++) _home[i] = floating[i].position;
            _power = new float[lamps.Length];
            for (int i = 0; i < lamps.Length; i++) _power[i] = lamps[i].intensity;
            if (handLampHook != null) _last = handLampHook.position;
        }

        void LateUpdate()
        {
            float t = Time.time, dt = Mathf.Clamp(Time.deltaTime, 1e-3f, 0.05f);
            for (int i = 0; i < floating.Length; i++)
            {
                floating[i].position = _home[i] + Vector3.up * (Mathf.Sin(t * 0.35f + i * 1.7f) * 0.28f);
                floating[i].rotation = Quaternion.Euler(Mathf.Sin(t * 0.21f + i) * 1.5f, floating[i].eulerAngles.y, Mathf.Sin(t * 0.27f + i * 2f) * 1.5f);
            }
            if (clouds != null) clouds.Rotate(0f, 0.35f * dt, 0f, Space.World);
            for (int i = 0; i < lamps.Length; i++)
                lamps[i].intensity = _power[i] * (0.92f + 0.10f * Mathf.PerlinNoise(t * 2.3f, i * 7.1f) + 0.04f * Mathf.PerlinNoise(t * 9f, i * 3.3f));

            if (handLamp == null || handLampHook == null) return;
            Vector3 p = handLampHook.position, vel = (p - _last) / dt, acc = Vector3.ClampMagnitude((vel - _lastVel) / dt, 60f);
            _last = p; _lastVel = vel;
            _x.v += acc.z * 9f * dt; _z.v -= acc.x * 9f * dt;
            _x.Step(0f, 1.35f, 0.16f, dt); _z.Step(0f, 1.35f, 0.16f, dt);
            handLamp.SetPositionAndRotation(p, Quaternion.Euler(Mathf.Clamp(_x.x, -40f, 40f), handLampHook.eulerAngles.y, Mathf.Clamp(_z.x, -40f, 40f)));
        }
    }
}
