using UnityEngine;

namespace HapticLens
{
    /// <summary>What the held object is made of (set per object; Unknown = no carrier is sent).</summary>
    public enum HapticMaterial { Unknown, Metal, Glass, HardPlastic, Wood, Rubber, Foam }

    /// <summary>
    /// Carrier frequency of a held object from its material and its own properties only (nothing from the image):
    /// one frequency per object, while the HapticLens analysis still gives the amplitude frame by frame.
    ///
    /// Two physical frequencies, from textbook quantities:
    ///  - part mode: the object's functional part (its focus region: drill chuck, brush head, gun slide; the whole
    ///    object if it has none) rings at its first longitudinal mode, f_part = c / (2 l), with the wave speed
    ///    c = sqrt(E / rho) of the material and the part size l;
    ///  - body mode: the whole object moves on the compliance of the hand, f_body = sqrt(k / (m + m_hand)) / (2 pi),
    ///    with the object mass m, the finger tissue mass m_hand and the hand and the object in series,
    ///    1/k = 1/k_hand + 1/(E D).
    /// Each is compressed log-linearly into its own carrier band (one shared compression would flatten the mass
    /// differences) and the two are blended in log frequency. The weight comes from the object too: a part that is
    /// small next to the object rings on its own (part mode), a part as big as the object moves it as a whole (body
    /// mode); and a damped material cannot sustain a part mode (it rings for about 1 / (pi eta) cycles), so its loss
    /// factor pushes the blend towards the body mode as well. The constants are textbook orders of magnitude, not
    /// measured on these objects, and the mapping has not been validated perceptually.
    /// </summary>
    public static class MaterialCarrier
    {
        public struct Props
        {
            public float youngPa, density, lossFactor;
            public float WaveSpeed => Mathf.Sqrt(youngPa / density);
            public Props(float e, float rho, float eta) { youngPa = e; density = rho; lossFactor = eta; }
        }

        public static Props Get(HapticMaterial m)
        {
            switch (m)
            {
                case HapticMaterial.Metal: return new Props(200e9f, 7850f, 0.001f);   // steel (aluminium has about the same c)
                case HapticMaterial.Glass: return new Props(70e9f, 2500f, 0.002f);
                case HapticMaterial.HardPlastic: return new Props(2.2e9f, 1050f, 0.03f); // ABS / PP
                case HapticMaterial.Wood: return new Props(10e9f, 600f, 0.02f);        // hardwood, along the grain
                case HapticMaterial.Rubber: return new Props(3e6f, 1100f, 0.2f);       // soft silicone / rubber
                case HapticMaterial.Foam: return new Props(50e3f, 30f, 0.5f);          // open-cell sponge
                default: return new Props(2.2e9f, 1050f, 0.03f);
            }
        }

        public struct Result
        {
            public float objectSizeM, partSizeM, massKg;
            public float partHz, bodyHz;               // physical frequencies, Hz
            public float bodyWeight;                   // 0 = part mode ... 1 = body mode (size ratio and damping)
            public float partCarrierHz, bodyCarrierHz; // each compressed into its band
            public float carrierHz;                    // blended carrier
        }

        /// <param name="size">Object size (bounding diameter), m.</param>
        /// <param name="partSize">Size of the functional part, m (the object size if it has none).</param>
        /// <param name="mass">Object mass, kg.</param>
        public static Result Compute(HapticMaterial material, float size, float partSize, float mass, CarrierSettings s)
        {
            var p = Get(material);
            var r = new Result();
            r.objectSizeM = size = Mathf.Max(0.01f, size);
            r.partSizeM = partSize = Mathf.Clamp(partSize, 0.005f, size);
            r.massKg = mass = Mathf.Max(0.01f, mass);

            r.partHz = p.WaveSpeed / (2f * partSize);

            float kObj = p.youngPa * size;
            float k = 1f / (1f / Mathf.Max(1f, s.handStiffness) + 1f / Mathf.Max(1f, kObj));
            r.bodyHz = Mathf.Sqrt(k / (mass + Mathf.Max(0f, s.handMass))) / (2f * Mathf.PI);

            float lo = Mathf.Log(Mathf.Clamp(s.smallPartRatio, 0.01f, 0.99f), 2f);
            float w = Mathf.Clamp01((Mathf.Log(partSize / size, 2f) - lo) / (0f - lo));
            float d = Mathf.Clamp01(p.lossFactor / Mathf.Max(1e-4f, s.dampingSaturation));
            r.bodyWeight = 1f - (1f - w) * (1f - d);

            r.partCarrierHz = Compress(r.partHz, s.partPhysical, s.partCarrier);
            r.bodyCarrierHz = Compress(r.bodyHz, s.bodyPhysical, s.bodyCarrier);
            r.carrierHz = Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(r.partCarrierHz, 2f), Mathf.Log(r.bodyCarrierHz, 2f), r.bodyWeight));
            return r;
        }

        /// <summary>Log-linear map of a physical range onto a carrier range (clamped).</summary>
        public static float Compress(float physicalHz, Vector2 physical, Vector2 carrier)
        {
            float lo = Mathf.Log(Mathf.Max(1f, physical.x), 2f);
            float hi = Mathf.Log(Mathf.Max(physical.x + 1f, physical.y), 2f);
            float u = Mathf.Clamp01((Mathf.Log(Mathf.Max(1f, physicalHz), 2f) - lo) / (hi - lo));
            return Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(Mathf.Max(1f, carrier.x), 2f), Mathf.Log(Mathf.Max(1f, carrier.y), 2f), u));
        }
    }
}
