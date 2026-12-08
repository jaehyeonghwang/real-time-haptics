using System;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Complex steerable pyramid filters, ported from HapticLens src/steerable_pyramid.py
    /// (SteerablePyramid.get_filters, complex_pyr=True) and src/pyramid_utils.py (get_polar_grid).
    /// Filters are stored in the natural (unshifted) FFT layout so no fftshift is needed on the GPU.
    /// The high-pass and low-pass residuals are not stored: they are not used for the motion signal.
    /// </summary>
    public sealed class SteerablePyramidFilters
    {
        public int Size { get; }
        public int Depth { get; }
        public int Orientations { get; }
        public int FiltersPerOctave { get; }
        public double Twidth { get; }
        /// <summary>Number of radial levels (num_filts = depth * filters_per_octave).</summary>
        public int NumLevels { get; }
        public int NumBands => NumLevels * Orientations;
        /// <summary>pyr_scale_factor, lambda of Phase-Based Frame Interpolation Eq. 10.</summary>
        public float Lambda { get; }
        /// <summary>[band * N * N + ky * N + kx], band = level * Orientations + orientation.</summary>
        public float[] Filters { get; }
        /// <summary>Unit motion direction per orientation: (-sin(pi b / O), cos(pi b / O)).</summary>
        public Vector2[] MotionDirs { get; }

        public SteerablePyramidFilters(int size, PyramidType type)
        {
            if (size < 16 || (size & (size - 1)) != 0)
                throw new ArgumentException("Analysis size must be a power of two >= 16", nameof(size));

            Size = size;
            int log2 = 0;
            while ((1 << log2) < size) log2++;
            Depth = log2 - 2; // max_depth = floor(log2(min(w, h))) - 2

            switch (type)
            {
                case PyramidType.FullOctave:
                    Orientations = 4; FiltersPerOctave = 1; Twidth = 1.0;
                    break;
                default:
                    Orientations = 8; FiltersPerOctave = 2; Twidth = 0.75;
                    break;
            }

            NumLevels = Depth * FiltersPerOctave;
            Lambda = (float)Math.Pow(2.0, 1.0 / FiltersPerOctave);
            Filters = new float[NumBands * size * size];
            MotionDirs = new Vector2[Orientations];
            for (int b = 0; b < Orientations; b++)
            {
                double a = Math.PI * b / Orientations;
                MotionDirs[b] = new Vector2((float)-Math.Sin(a), (float)Math.Cos(a));
            }
            Build();
        }

        void Build()
        {
            int n = Size;
            int nn = n * n;
            int h2 = n / 2;

            // Polar grid in natural FFT order. Shifted index j = (k + n/2) mod n, w = (j - n/2) / (n/2).
            var angle = new double[nn];
            var radius = new double[nn];
            for (int ky = 0; ky < n; ky++)
            {
                double wy = (((ky + h2) % n) - h2) / (double)h2;
                for (int kx = 0; kx < n; kx++)
                {
                    double wx = (((kx + h2) % n) - h2) / (double)h2;
                    int i = ky * n + kx;
                    angle[i] = Math.Atan2(wy, wx);
                    radius[i] = Math.Sqrt(wx * wx + wy * wy);
                }
            }
            radius[0] = 1.0 / h2; // radius[h2][w2] = radius[h2][w2 - 1]

            // radial_vals = 2 ** arange(-depth, octave_bw, octave_bw)[::-1]
            double octaveBw = 1.0 / FiltersPerOctave;
            int numRadial = Depth * FiltersPerOctave + 1;
            var radialVals = new double[numRadial];
            for (int k = 0; k < numRadial; k++) radialVals[k] = Math.Pow(2.0, -k * octaveBw);

            var loPrev = new double[nn];
            var lo = new double[nn];
            var hi = new double[nn];
            RadialMask(radius, radialVals[0], loPrev, hi);

            int order = Orientations - 1;
            double constant = Math.Pow(2, 2 * order) * Math.Pow(Factorial(order), 2) / (Orientations * Factorial(2 * order));
            double angleGain = 2.0 * Math.Sqrt(constant);

            for (int level = 0; level < NumLevels; level++)
            {
                RadialMask(radius, radialVals[level + 1], lo, hi);
                for (int b = 0; b < Orientations; b++)
                {
                    int bandOffset = (level * Orientations + b) * nn;
                    double shift = Math.PI * b / Orientations;
                    for (int i = 0; i < nn; i++)
                    {
                        double a = Mod(Math.PI + angle[i] - shift, 2.0 * Math.PI) - Math.PI;
                        double angleMask = Math.Abs(a) < Math.PI / 2.0 ? angleGain * Math.Pow(Math.Cos(a), order) : 0.0;
                        double radMask = hi[i] * loPrev[i];
                        Filters[bandOffset + i] = (float)(radMask * angleMask / 2.0);
                    }
                }
                Array.Copy(lo, loPrev, nn);
            }
        }

        void RadialMask(double[] radius, double r, double[] loOut, double[] hiOut)
        {
            double logR = Math.Log(r, 2.0);
            for (int i = 0; i < radius.Length; i++)
            {
                double logRad = Math.Log(radius[i], 2.0) - logR;
                double clipped = Math.Min(Math.Max(logRad, -Twidth), 0.0);
                double h = Math.Abs(Math.Cos(clipped * Math.PI / (2.0 * Twidth)));
                hiOut[i] = h;
                loOut[i] = Math.Sqrt(Math.Max(0.0, 1.0 - h * h));
            }
        }

        static double Mod(double x, double m)
        {
            double r = x % m;
            return r < 0 ? r + m : r;
        }

        static double Factorial(int k)
        {
            double f = 1;
            for (int i = 2; i <= k; i++) f *= i;
            return f;
        }
    }
}
