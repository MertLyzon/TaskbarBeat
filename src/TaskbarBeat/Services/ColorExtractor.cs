using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TaskbarBeat.Services;

public static class ColorExtractor
{
    public static Color DefaultDarkAccent => Color.FromRgb(0x1D, 0xB9, 0x54); // Crisp Spotify-inspired emerald fallback
    public static Color DefaultLightAccent => Color.FromRgb(0x14, 0x8F, 0x41);

    public static Color ExtractAccentColor(BitmapSource? bitmap, bool isDarkTheme)
    {
        Color fallback = isDarkTheme ? DefaultDarkAccent : DefaultLightAccent;
        if (bitmap is null || bitmap.PixelWidth <= 0 || bitmap.PixelHeight <= 0)
        {
            return fallback;
        }

        try
        {
            const int sampleSize = 32;
            double scaleX = (double)sampleSize / bitmap.PixelWidth;
            double scaleY = (double)sampleSize / bitmap.PixelHeight;
            var scaled = new TransformedBitmap(bitmap, new ScaleTransform(scaleX, scaleY));
            var converted = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);

            int width = converted.PixelWidth;
            int height = converted.PixelHeight;
            int stride = width * 4;
            byte[] pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);

            return ExtractAccentFromBgra32(pixels, width, height, isDarkTheme);
        }
        catch
        {
            return fallback;
        }
    }

    public static Color ExtractAccentFromBgra32(byte[] pixels, int width, int height, bool isDarkTheme)
    {
        Color fallback = isDarkTheme ? DefaultDarkAccent : DefaultLightAccent;
        if (pixels.Length < width * height * 4 || width <= 0 || height <= 0)
        {
            return fallback;
        }

        // Bucket vibrant colors into 12 hue bins (30 degrees each)
        const int binCount = 12;
        double[] weights = new double[binCount];
        double[] rSums = new double[binCount];
        double[] gSums = new double[binCount];
        double[] bSums = new double[binCount];

        int totalPixels = width * height;
        int step = Math.Max(1, totalPixels / 1024);

        for (int i = 0; i < totalPixels; i += step)
        {
            int idx = i * 4;
            byte b = pixels[idx];
            byte g = pixels[idx + 1];
            byte r = pixels[idx + 2];
            byte a = pixels[idx + 3];

            if (a < 180) continue;

            RgbToHsl(r, g, b, out double h, out double s, out double l);

            // Ignore near-black, near-white, and desaturated grays
            if (l < 0.14 || l > 0.88 || s < 0.22) continue;

            double weight = s * (1.0 - Math.Abs(l - 0.5) * 1.15);
            if (weight <= 0) continue;

            int bin = (int)(h / 30.0) % binCount;
            weights[bin] += weight;
            rSums[bin] += r * weight;
            gSums[bin] += g * weight;
            bSums[bin] += b * weight;
        }

        int bestBin = -1;
        double bestWeight = 0;
        for (int i = 0; i < binCount; i++)
        {
            if (weights[i] > bestWeight)
            {
                bestWeight = weights[i];
                bestBin = i;
            }
        }

        if (bestBin < 0 || bestWeight <= 0)
        {
            return fallback;
        }

        byte avgR = (byte)Math.Clamp(Math.Round(rSums[bestBin] / bestWeight), 0, 255);
        byte avgG = (byte)Math.Clamp(Math.Round(gSums[bestBin] / bestWeight), 0, 255);
        byte avgB = (byte)Math.Clamp(Math.Round(bSums[bestBin] / bestWeight), 0, 255);

        return AdjustForContrast(Color.FromRgb(avgR, avgG, avgB), isDarkTheme);
    }

    public static Color AdjustForContrast(Color color, bool isDarkTheme)
    {
        RgbToHsl(color.R, color.G, color.B, out double h, out double s, out double l);

        s = Math.Clamp(s, 0.48, 0.90);
        l = isDarkTheme
            ? Math.Clamp(l, 0.52, 0.72)
            : Math.Clamp(l, 0.32, 0.50);

        return HslToRgb(h, s, l);
    }

    public static void RgbToHsl(byte rByte, byte gByte, byte bByte, out double h, out double s, out double l)
    {
        double r = rByte / 255.0;
        double g = gByte / 255.0;
        double b = bByte / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        l = (max + min) / 2.0;

        if (delta < 1e-6)
        {
            h = 0;
            s = 0;
            return;
        }

        s = l > 0.5
            ? delta / (2.0 - max - min)
            : delta / (max + min);

        if (max == r)
            h = ((g - b) / delta) + (g < b ? 6 : 0);
        else if (max == g)
            h = ((b - r) / delta) + 2;
        else
            h = ((r - g) / delta) + 4;

        h *= 60.0;
    }

    public static Color HslToRgb(double h, double s, double l)
    {
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = l - c / 2.0;

        double r1, g1, b1;
        if (h < 60) (r1, g1, b1) = (c, x, 0);
        else if (h < 120) (r1, g1, b1) = (x, c, 0);
        else if (h < 180) (r1, g1, b1) = (0, c, x);
        else if (h < 240) (r1, g1, b1) = (0, x, c);
        else if (h < 300) (r1, g1, b1) = (x, 0, c);
        else (r1, g1, b1) = (c, 0, x);

        return Color.FromRgb(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255));
    }
}
