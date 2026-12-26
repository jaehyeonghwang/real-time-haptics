using System;

namespace HapticLens
{
    public static class TemporalKernels
    {
        /// <summary>
        /// HapticLens acceleration_based.make_temporal_kernel(mode='DOG'), with
        /// time_interval = 1/4 * 1/motion_freq as in AccelBased.process_single_channel.
        /// Returned oldest-sample first (the kernel is symmetric anyway).
        /// </summary>
        public static float[] DifferenceOfGaussians(double frameRate, double motionFreqHz,
            double sigma1Ratio = 0.5, double sigma2Ratio = 2.0)
        {
            double timeInterval = 1.0 / 4.0 * 1.0 / motionFreqHz;
            int frameInterval = (int)Math.Ceiling(frameRate * timeInterval);
            frameInterval = Math.Max(1, frameInterval);
            int windowSize = 2 * frameInterval;
            int signalLen = 2 * windowSize;
            double sigma = frameInterval / 2.0;
            double s1 = sigma * sigma1Ratio;
            double s2 = sigma * sigma2Ratio;

            int k = signalLen + 1;
            var g1 = new double[k];
            var g2 = new double[k];
            double sum1 = 0, sum2 = 0;
            for (int i = 0; i < k; i++)
            {
                double x = -signalLen / 2.0 + i; // linspace(-L/2, L/2, L+1)
                g1[i] = Math.Exp(-(x * x) / (2 * s1 * s1));
                g2[i] = Math.Exp(-(x * x) / (2 * s2 * s2));
                sum1 += g1[i];
                sum2 += g2[i];
            }

            var dog = new double[k];
            double absSum = 0;
            for (int i = 0; i < k; i++)
            {
                dog[i] = g1[i] / sum1 - g2[i] / sum2;
                absSum += Math.Abs(dog[i]);
            }

            var kernel = new float[k];
            for (int i = 0; i < k; i++) kernel[i] = (float)(dog[i] / absSum);
            return kernel;
        }

        /// <summary>Second difference of the phase over the last three frames, normalised like the DoG (sum of |w| = 1).
        /// Oldest sample first. Group delay: one frame.</summary>
        public static float[] SecondDifference() => new[] { 0.25f, -0.5f, 0.25f };

        /// <summary>Group delay of the centred DoG kernel, in seconds.</summary>
        public static double DoGDelaySeconds(int kernelLength, double frameRate) => (kernelLength - 1) / 2.0 / frameRate;

        /// <summary>Coefficient of a one-pole low-pass y += a (x - y).</summary>
        public static float OnePoleAlpha(double cutoffHz, double sampleRate)
        {
            return (float)(1.0 - Math.Exp(-2.0 * Math.PI * cutoffHz / sampleRate));
        }
    }
}
