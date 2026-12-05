using System;

namespace CustomPaintings
{
    internal enum PictureFilter
    {
        None,
        // Soft brush patches with kept edges, a faint canvas weave and slightly warm, muted colour.
        Oil,
        // Large square pixels.
        Pixel,
    }

    // Picture filters on 8-bit RGB pixels, three bytes each, free of Unity types so they can run on a
    // worker thread and in the logic tests. Strength runs from 0 to 100. Row order does not matter.
    internal static class PictureFilters
    {
        // Filtered pictures are prepared at up to this size, so Oil's working memory stays small.
        // Neither filter needs more detail.
        public const int MaxSide = 1024;

        // Filters the picture. Pixel returns a smaller picture; Oil changes it in place. Bytes after
        // the picture, such as space for smaller mipmap levels, are left alone.
        public static byte[] Apply(PictureFilter filter, int strength, byte[] rgb, int width, int height, out int outWidth, out int outHeight)
        {
            outWidth = width;
            outHeight = height;
            float amount = Math.Max(0, Math.Min(100, strength)) / 100f;
            switch (filter)
            {
                case PictureFilter.Oil:
                    Oil(rgb, width, height, amount);
                    return rgb;
                case PictureFilter.Pixel:
                    return Pixelate(rgb, width, height, amount, out outWidth, out outHeight);
                default:
                    return rgb;
            }
        }

        // Squares along the longer side: 256 at the weakest, 32 at the strongest.
        public static int PixelBlocks(float amount) => (int)Math.Round(256 * Math.Pow(32 / 256.0, amount));

        // Each output pixel is the average of the picture area it covers.
        private static byte[] Pixelate(byte[] rgb, int width, int height, float amount, out int outWidth, out int outHeight)
        {
            int blocks = PixelBlocks(amount), longest = Math.Max(width, height);
            if (blocks >= longest)
            {
                outWidth = width;
                outHeight = height;
                return rgb;
            }
            outWidth = Math.Max(1, (int)Math.Round(width * (double)blocks / longest));
            outHeight = Math.Max(1, (int)Math.Round(height * (double)blocks / longest));
            var result = new byte[outWidth * outHeight * 3];
            for (int oy = 0; oy < outHeight; oy++)
            {
                int y0 = oy * height / outHeight, y1 = Math.Max(y0 + 1, (oy + 1) * height / outHeight);
                for (int ox = 0; ox < outWidth; ox++)
                {
                    int x0 = ox * width / outWidth, x1 = Math.Max(x0 + 1, (ox + 1) * width / outWidth);
                    long r = 0, g = 0, b = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        int i = (y * width + x0) * 3;
                        for (int x = x0; x < x1; x++, i += 3)
                        {
                            r += rgb[i];
                            g += rgb[i + 1];
                            b += rgb[i + 2];
                        }
                    }
                    long count = (long)(y1 - y0) * (x1 - x0);
                    int o = (oy * outWidth + ox) * 3;
                    result[o] = (byte)(r / count);
                    result[o + 1] = (byte)(g / count);
                    result[o + 2] = (byte)(b / count);
                }
            }
            return result;
        }

        // A Kuwahara filter: each pixel takes the average colour of whichever of its four
        // neighbouring squares is the most even, which flattens texture into brush patches while
        // keeping edges. Summed-area tables make each square's sums four lookups.
        private static void Oil(byte[] rgb, int width, int height, float amount)
        {
            if (amount <= 0f) return;
            int radius = Math.Max(1, (int)Math.Round((2 + 12 * amount) * Math.Max(width, height) / 1024f));
            int stride = width + 1;
            var sumR = new int[stride * (height + 1)];
            var sumG = new int[sumR.Length];
            var sumB = new int[sumR.Length];
            var sumL = new int[sumR.Length];
            var sumL2 = new long[sumR.Length];
            for (int y = 0; y < height; y++)
            {
                int rowR = 0, rowG = 0, rowB = 0, rowL = 0;
                long rowL2 = 0;
                int i = y * width * 3, above = y * stride, here = (y + 1) * stride;
                for (int x = 0; x < width; x++, i += 3)
                {
                    int r = rgb[i], g = rgb[i + 1], b = rgb[i + 2], l = (r * 77 + g * 150 + b * 29) >> 8;
                    rowR += r;
                    rowG += g;
                    rowB += b;
                    rowL += l;
                    rowL2 += l * l;
                    sumR[here + x + 1] = sumR[above + x + 1] + rowR;
                    sumG[here + x + 1] = sumG[above + x + 1] + rowG;
                    sumB[here + x + 1] = sumB[above + x + 1] + rowB;
                    sumL[here + x + 1] = sumL[above + x + 1] + rowL;
                    sumL2[here + x + 1] = sumL2[above + x + 1] + rowL2;
                }
            }
            for (int y = 0; y < height; y++)
            {
                int top = Math.Max(0, y - radius), bottom = Math.Min(height - 1, y + radius);
                for (int x = 0; x < width; x++)
                {
                    int left = Math.Max(0, x - radius), right = Math.Min(width - 1, x + radius);
                    double best = double.MaxValue;
                    int bx0 = 0, by0 = 0, bx1 = 0, by1 = 0;
                    for (int q = 0; q < 4; q++)
                    {
                        int x0 = (q & 1) == 0 ? left : x, x1 = (q & 1) == 0 ? x : right;
                        int y0 = (q & 2) == 0 ? top : y, y1 = (q & 2) == 0 ? y : bottom;
                        int a = y0 * stride + x0, b = y0 * stride + x1 + 1, c = (y1 + 1) * stride + x0, d = (y1 + 1) * stride + x1 + 1;
                        double n = (double)(x1 - x0 + 1) * (y1 - y0 + 1);
                        double mean = (sumL[d] - sumL[b] - sumL[c] + sumL[a]) / n;
                        double variance = (sumL2[d] - sumL2[b] - sumL2[c] + sumL2[a]) / n - mean * mean;
                        if (variance < best)
                        {
                            best = variance;
                            bx0 = x0; bx1 = x1; by0 = y0; by1 = y1;
                        }
                    }
                    int ia = by0 * stride + bx0, ib = by0 * stride + bx1 + 1, ic = (by1 + 1) * stride + bx0, id = (by1 + 1) * stride + bx1 + 1;
                    int count = (bx1 - bx0 + 1) * (by1 - by0 + 1);
                    int o = (y * width + x) * 3;
                    rgb[o] = (byte)((sumR[id] - sumR[ib] - sumR[ic] + sumR[ia]) / count);
                    rgb[o + 1] = (byte)((sumG[id] - sumG[ib] - sumG[ic] + sumG[ia]) / count);
                    rgb[o + 2] = (byte)((sumB[id] - sumB[ib] - sumB[ic] + sumB[ia]) / count);
                }
            }
            Grade(rgb, width, height, warmth: .35f * amount, fade: .15f * amount, weave: .05f * amount);
        }

        // Warmth tints towards sepia, fade lowers contrast and saturation with lifted shadows,
        // and weave presses in a canvas pattern.
        private static void Grade(byte[] rgb, int width, int height, float warmth, float fade, float weave)
        {
            // About 300 canvas threads along the longer side.
            float thread = (float)(2 * Math.PI / Math.Max(2f, Math.Max(width, height) / 300f));
            for (int y = 0; y < height; y++)
            {
                float weaveY = (float)Math.Sin(y * thread);
                int i = y * width * 3;
                for (int x = 0; x < width; x++, i += 3)
                {
                    float r = rgb[i], g = rgb[i + 1], b = rgb[i + 2];
                    float gray = r * .299f + g * .587f + b * .114f;
                    // Sepia toward the same brightness.
                    float sr = Math.Min(255f, gray * 1.12f), sg = gray * .98f, sb = gray * .78f;
                    float tint = .45f * warmth;
                    r += (sr - r) * tint;
                    g += (sg - g) * tint;
                    b += (sb - b) * tint;
                    float flat = .25f * fade;
                    r += (gray - r) * flat;
                    g += (gray - g) * flat;
                    b += (gray - b) * flat;
                    r = r * (1f - .18f * fade) + 34f * fade;
                    g = g * (1f - .18f * fade) + 26f * fade;
                    b = b * (1f - .18f * fade) + 14f * fade;
                    float shade = 1f;
                    if (weave > 0f)
                    {
                        float weaveX = (float)Math.Sin(x * thread);
                        uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663);
                        hash ^= hash >> 13;
                        hash *= 0x5bd1e995;
                        float grain = (hash & 0xff) / 127.5f - 1f;
                        shade *= 1f + weave * (.6f * weaveX * weaveY + .4f * grain);
                    }
                    rgb[i] = Byte(r * shade);
                    rgb[i + 1] = Byte(g * shade);
                    rgb[i + 2] = Byte(b * shade);
                }
            }
        }

        private static byte Byte(float value) => value <= 0f ? (byte)0 : value >= 255f ? (byte)255 : (byte)(value + .5f);
    }
}
