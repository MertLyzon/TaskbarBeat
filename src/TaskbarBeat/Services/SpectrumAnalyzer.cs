namespace TaskbarBeat.Services;

/// <summary>
/// Pure radix-2 Cooley-Tukey FFT spectrum analyzer converting mono PCM floats into smooth visual bands.
/// </summary>
public static class SpectrumAnalyzer
{
    public const int FftSize = 256;
    public const int DefaultBandCount = 12;

    private static readonly float[] HannWindow = BuildHannWindow(FftSize);

    public static void ComputeBands(
        ReadOnlySpan<float> monoSamples,
        Span<float> targetBands,
        Span<float> previousBands,
        double sensitivity = 1.25)
    {
        int bandCount = targetBands.Length;
        if (bandCount <= 0) return;

        if (monoSamples.Length < FftSize)
        {
            DecayToZero(targetBands, previousBands);
            return;
        }

        Span<double> real = stackalloc double[FftSize];
        Span<double> imag = stackalloc double[FftSize];

        int offset = monoSamples.Length - FftSize;
        for (int i = 0; i < FftSize; i++)
        {
            real[i] = monoSamples[offset + i] * HannWindow[i];
            imag[i] = 0;
        }

        FftInPlace(real, imag);

        int half = FftSize / 2;
        double sens = Math.Clamp(sensitivity, 0.4, 3.0);

        for (int b = 0; b < bandCount; b++)
        {
            // Logarithmic frequency bin distribution (focuses on audible musical range)
            double t0 = (double)b / bandCount;
            double t1 = (double)(b + 1) / bandCount;
            int startBin = Math.Clamp((int)Math.Floor(Math.Pow(half - 1, t0)), 1, half - 1);
            int endBin = Math.Clamp((int)Math.Ceiling(Math.Pow(half - 1, t1)), startBin + 1, half);

            double sum = 0;
            int count = 0;
            for (int k = startBin; k < endBin; k++)
            {
                double mag = Math.Sqrt(real[k] * real[k] + imag[k] * imag[k]) / (FftSize / 2.0);
                sum += mag;
                count++;
            }

            double avg = count > 0 ? sum / count : 0;
            // Perceptual log-compression for snappy musical bars
            double scaled = Math.Log10(1.0 + avg * 24.0 * sens) / Math.Log10(1.0 + 18.0);
            float level = (float)Math.Clamp(scaled, 0.0, 1.0);

            float prev = b < previousBands.Length ? previousBands[b] : 0f;
            float smoothed = level > prev
                ? prev + (level - prev) * 0.58f // fast attack
                : prev * 0.78f;                 // smooth release

            if (smoothed < 0.015f) smoothed = 0f;
            targetBands[b] = smoothed;
            if (b < previousBands.Length) previousBands[b] = smoothed;
        }
    }

    public static double ComputeBarHeight(
        float level,
        double canvasHeight,
        double minBarHeight,
        double verticalPadding = 0)
    {
        double usable = Math.Max(minBarHeight, canvasHeight - verticalPadding);
        double clamped = Math.Clamp(level, 0f, 1f);
        return minBarHeight + clamped * (usable - minBarHeight);
    }

    public static void DecayToZero(Span<float> targetBands, Span<float> previousBands)
    {
        for (int i = 0; i < targetBands.Length; i++)
        {
            float prev = i < previousBands.Length ? previousBands[i] : 0f;
            float next = prev * 0.72f;
            if (next < 0.015f) next = 0f;
            targetBands[i] = next;
            if (i < previousBands.Length) previousBands[i] = next;
        }
    }

    private static void FftInPlace(Span<double> real, Span<double> imag)
    {
        int n = real.Length;

        // Bit-reversal permutation
        int j = 0;
        for (int i = 0; i < n; i++)
        {
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }

            int m = n >> 1;
            while (m >= 1 && j >= m)
            {
                j -= m;
                m >>= 1;
            }
            j += m;
        }

        // Cooley-Tukey butterflies
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2.0 * Math.PI / len;
            double wLenR = Math.Cos(angle);
            double wLenI = Math.Sin(angle);

            for (int i = 0; i < n; i += len)
            {
                double wR = 1.0;
                double wI = 0.0;
                int halfLen = len >> 1;

                for (int k = 0; k < halfLen; k++)
                {
                    int even = i + k;
                    int odd = even + halfLen;

                    double uR = real[even];
                    double uI = imag[even];
                    double vR = real[odd] * wR - imag[odd] * wI;
                    double vI = real[odd] * wI + imag[odd] * wR;

                    real[even] = uR + vR;
                    imag[even] = uI + vI;
                    real[odd] = uR - vR;
                    imag[odd] = uI - vI;

                    double nextWR = wR * wLenR - wI * wLenI;
                    wI = wR * wLenI + wI * wLenR;
                    wR = nextWR;
                }
            }
        }
    }

    private static float[] BuildHannWindow(int size)
    {
        var w = new float[size];
        for (int i = 0; i < size; i++)
        {
            w[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (size - 1))));
        }
        return w;
    }
}
