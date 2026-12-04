using System;

namespace RhythmGame.Analysis
{
    /// <summary>In-place iterative radix-2 complex FFT.</summary>
    public static class Fft
    {
        public static bool IsPowerOfTwo(int n) => n > 0 && (n & (n - 1)) == 0;

        public static void Forward(float[] re, float[] im)
        {
            int n = re.Length;
            if (im.Length != n) throw new ArgumentException("re and im must have the same length.");
            if (!IsPowerOfTwo(n)) throw new ArgumentException("FFT length must be a power of two.");

            // Bit-reversal permutation.
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }

            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2.0 * Math.PI / len;
                float wRe = (float)Math.Cos(ang), wIm = (float)Math.Sin(ang);
                int half = len >> 1;
                for (int i = 0; i < n; i += len)
                {
                    float cRe = 1f, cIm = 0f;
                    for (int k = 0; k < half; k++)
                    {
                        int a = i + k, b = a + half;
                        float tRe = re[b] * cRe - im[b] * cIm;
                        float tIm = re[b] * cIm + im[b] * cRe;
                        re[b] = re[a] - tRe;
                        im[b] = im[a] - tIm;
                        re[a] += tRe;
                        im[a] += tIm;
                        float nRe = cRe * wRe - cIm * wIm;
                        cIm = cRe * wIm + cIm * wRe;
                        cRe = nRe;
                    }
                }
            }
        }
    }
}
