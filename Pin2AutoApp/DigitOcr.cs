using System.Drawing;
using System.Drawing.Imaging;

namespace FcoPin2Auto;

internal readonly record struct DigitBox(int X0, int Y0, int X1, int Y1)
{
    public int Width => X1 - X0 + 1;
    public int Height => Y1 - Y0 + 1;
    public double CenterX => (X0 + X1) * 0.5;
    public double CenterY => (Y0 + Y1) * 0.5;
}

internal sealed class KeypadOcrResult
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte Threshold { get; init; }
    public required List<DigitBox> Boxes { get; init; }
    public required int[] RawDigits { get; init; }
    public required int[] AssignedDigits { get; init; }
    public required double[] Margins { get; init; }
    public required bool IsValidKeypad { get; init; }
    public required string Reason { get; init; }
}

/// <summary>
/// 1:1 port of FFZik.dll DigitOCR (RVA 0x58000..0x5d5e0, weights @ RVA 0x69520).
/// </summary>
internal static class DigitOcr
{
    private static readonly int[] Dx8 = { -1, 0, 1, -1, 1, -1, 0, 1 };
    private static readonly int[] Dy8 = { -1, -1, -1, 0, 0, 1, 1, 1 };

    /// <summary>
    /// Converts 32bpp BGRA bitmap to grayscale using exact FFZik.dll formula (0x586c0):
    /// gray = (299 * R + 587 * G + 114 * B) / 1000
    /// </summary>
    public static byte[] BitmapToGray(Bitmap bmp)
    {
        int w = bmp.Width;
        int h = bmp.Height;
        byte[] gray = new byte[w * h];

        var rect = new Rectangle(0, 0, w, h);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            unsafe
            {
                byte* scan0 = (byte*)data.Scan0;
                int stride = data.Stride;
                for (int y = 0; y < h; y++)
                {
                    byte* row = scan0 + y * stride;
                    int dstRow = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        int b = row[x * 4 + 0];
                        int g = row[x * 4 + 1];
                        int r = row[x * 4 + 2];
                        gray[dstRow + x] = (byte)((299 * r + 587 * g + 114 * b) / 1000);
                    }
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        return gray;
    }

    /// <summary>
    /// Exact threshold estimator from FFZik.dll @ 0x58980:
    /// Otsu baseline + smoothed 5-bin histogram bimodal valley between darkPeak and lightPeak.
    /// </summary>
    public static byte ComputeThreshold(byte[] gray)
    {
        int[] hist = new int[256];
        for (int i = 0; i < gray.Length; i++)
            hist[gray[i]]++;

        int total = gray.Length;
        if (total == 0) return 127;

        double sumAll = 0.0;
        for (int i = 0; i < 256; i++)
            sumAll += i * (double)hist[i];

        double sumB = 0.0;
        int wB = 0;
        double maxVar = -1.0;
        int otsuT = 127;

        for (int t = 0; t < 256; t++)
        {
            wB += hist[t];
            if (wB == 0) continue;
            int wF = total - wB;
            if (wF == 0) break;

            sumB += t * (double)hist[t];
            double mB = sumB / wB;
            double mF = (sumAll - sumB) / wF;
            double diff = mB - mF;
            double varBetween = (double)wB * wF * diff * diff;
            if (varBetween > maxVar)
            {
                maxVar = varBetween;
                otsuT = t;
            }
        }

        // 5-bin moving average smoothing (radius [-2..+2], @ 0x58c76..0x58d3f)
        double[] smooth = new double[256];
        for (int i = 0; i < 256; i++)
        {
            double s = 0.0;
            int cnt = 0;
            for (int k = -2; k <= 2; k++)
            {
                int idx = i + k;
                if (idx >= 0 && idx < 256)
                {
                    s += hist[idx];
                    cnt++;
                }
            }
            smooth[i] = s / cnt;
        }

        // Light peak in [128..255] (@ 0x58d5d)
        int lightPeak = -1;
        double lightVal = -1.0;
        for (int i = 128; i < 256; i++)
        {
            if (smooth[i] > lightVal)
            {
                lightVal = smooth[i];
                lightPeak = i;
            }
        }

        // Dark peak in [max(20, lightPeak / 4) .. lightPeak - 15] (@ 0x58db5..0x58e9c)
        int darkStart = Math.Max(20, lightPeak / 4);
        int darkPeak = -1;
        double darkVal = -1.0;
        for (int i = darkStart; i <= lightPeak - 15; i++)
        {
            if (i >= 0 && i < 256 && smooth[i] > darkVal)
            {
                darkVal = smooth[i];
                darkPeak = i;
            }
        }

        if (lightPeak < 0 || darkPeak < 0 || darkVal < total * 0.0005)
            return (byte)otsuT;

        // Valley minimum between darkPeak and lightPeak (@ 0x58eca..0x58f3b)
        int valleyT = darkPeak;
        double minVal = 1e18;
        for (int i = darkPeak; i <= lightPeak; i++)
        {
            if (smooth[i] < minVal)
            {
                minVal = smooth[i];
                valleyT = i;
            }
        }

        return (byte)valleyT;
    }

    /// <summary>
    /// Exact connected-component digit segmenter from FFZik.dll @ 0x5b610:
    /// 8-connected BFS on dark pixels (gray &lt; thresh), size &amp; median filtering, row grouping.
    /// </summary>
    public static List<DigitBox> SegmentDigits(byte[] gray, int w, int h, byte thresh)
    {
        int n = w * h;
        bool[] bin = new bool[n];
        for (int i = 0; i < n; i++)
            bin[i] = gray[i] < thresh;

        bool[] visited = new bool[n];
        int minPixels = Math.Max(4, n / 4000);
        var rawBoxes = new List<DigitBox>();
        var queue = new Queue<(int x, int y)>();

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = y * w + x;
                if (!bin[idx] || visited[idx]) continue;

                visited[idx] = true;
                queue.Clear();
                queue.Enqueue((x, y));

                int minX = x, maxX = x, minY = y, maxY = y;
                int count = 0;

                while (queue.Count > 0)
                {
                    var (cx, cy) = queue.Dequeue();
                    count++;
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;

                    for (int d = 0; d < 8; d++)
                    {
                        int nx = cx + Dx8[d];
                        int ny = cy + Dy8[d];
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int nIdx = ny * w + nx;
                        if (bin[nIdx] && !visited[nIdx])
                        {
                            visited[nIdx] = true;
                            queue.Enqueue((nx, ny));
                        }
                    }
                }

                if (count < minPixels) continue;
                int bw = maxX - minX + 1;
                int bh = maxY - minY + 1;
                if (bw > w * 0.7 || bh > h * 0.7) continue;

                rawBoxes.Add(new DigitBox(minX, minY, maxX, maxY));
            }
        }

        if (rawBoxes.Count == 0)
            return rawBoxes;

        // Median height & width filtering (@ 0x5c259..0x5ca46)
        int[] hs = rawBoxes.Select(b => b.Height).OrderBy(v => v).ToArray();
        int[] ws = rawBoxes.Select(b => b.Width).OrderBy(v => v).ToArray();
        double medH = hs[hs.Length / 2];
        double medW = ws[ws.Length / 2];

        var filtered = new List<DigitBox>();
        foreach (var b in rawBoxes)
        {
            double bh = b.Height;
            double bw = b.Width;
            if (bh < medH * 0.45 || bh > medH * 2.2) continue;
            if (bw > medW * 3.0) continue;
            double aspect = bw / Math.Max(bh, 1.0);
            if (aspect < 0.125 || aspect > 6.0) continue;
            filtered.Add(b);
        }

        List<DigitBox> boxes = filtered.Count > 0 ? filtered : rawBoxes;

        // Row clustering (@ 0x5ca71..0x5d557): group by Y-center proximity <= avgH * 0.6
        double avgH = boxes.Average(b => (double)b.Height);
        double rowTol = avgH * 0.6;

        // Sort initially by Y0 so rows build top-to-bottom
        var byY = boxes.OrderBy(b => b.CenterY).ToList();
        var rows = new List<List<DigitBox>>();
        var rowCenters = new List<double>();

        foreach (var b in byY)
        {
            int bestRow = -1;
            double bestDist = double.MaxValue;
            for (int r = 0; r < rows.Count; r++)
            {
                double dist = Math.Abs(b.CenterY - rowCenters[r]);
                if (dist <= rowTol && dist < bestDist)
                {
                    bestDist = dist;
                    bestRow = r;
                }
            }
            if (bestRow >= 0)
            {
                rows[bestRow].Add(b);
                rowCenters[bestRow] = rows[bestRow].Average(x => x.CenterY);
            }
            else
            {
                rows.Add(new List<DigitBox> { b });
                rowCenters.Add(b.CenterY);
            }
        }

        var ordered = new List<DigitBox>(boxes.Count);
        foreach (var row in rows.OrderBy(r => r.Average(b => b.CenterY)))
        {
            ordered.AddRange(row.OrderBy(b => b.X0));
        }

        return ordered;
    }

    /// <summary>
    /// Exact 16x16 + bias feature extractor from FFZik.dll @ 0x58000.
    /// </summary>
    public static double[] ExtractFeatures(byte[] gray, int w, int h, DigitBox box, byte thresh)
    {
        const int norm = DigitOcrModel.NormSize;
        double[] feat = new double[DigitOcrModel.FeatCount];
        int bw = box.Width;
        int bh = box.Height;

        for (int gy = 0; gy < norm; gy++)
        {
            int sy0 = box.Y0 + (gy * bh) / norm;
            int sy1 = box.Y0 + ((gy + 1) * bh) / norm;
            if (sy1 <= sy0) sy1 = sy0 + 1;

            for (int gx = 0; gx < norm; gx++)
            {
                int sx0 = box.X0 + (gx * bw) / norm;
                int sx1 = box.X0 + ((gx + 1) * bw) / norm;
                if (sx1 <= sx0) sx1 = sx0 + 1;

                int dark = 0;
                int total = 0;
                for (int py = sy0; py < sy1 && py < h; py++)
                {
                    int rowOff = py * w;
                    for (int px = sx0; px < sx1 && px < w; px++)
                    {
                        total++;
                        if (gray[rowOff + px] < thresh)
                            dark++;
                    }
                }

                feat[gy * norm + gx] = total > 0 ? (double)dark / total : 0.0;
            }
        }

        feat[DigitOcrModel.FeatCount - 1] = 1.0;
        return feat;
    }

    public static double[] ScoreDigit(double[] feat)
    {
        double[] scores = new double[10];
        for (int c = 0; c < 10; c++)
        {
            double[] w = DigitOcrModel.Weights[c];
            double s = 0.0;
            for (int i = 0; i < DigitOcrModel.FeatCount; i++)
                s += w[i] * feat[i];
            scores[c] = s;
        }
        return scores;
    }

    /// <summary>
    /// Recognizes the 2x5 FC Online PIN2 keypad from a captured ROI bitmap.
    /// Uses exact FFZik.dll pipeline plus Hungarian 1-to-1 bijection validation for 0..9.
    /// </summary>
    public static KeypadOcrResult RecognizeKeypad(Bitmap roiBitmap)
    {
        int w = roiBitmap.Width;
        int h = roiBitmap.Height;
        byte[] gray = BitmapToGray(roiBitmap);
        byte thresh = ComputeThreshold(gray);
        List<DigitBox> boxes = SegmentDigits(gray, w, h, thresh);

        int n = boxes.Count;
        int[] rawDigits = new int[n];
        double[] margins = new double[n];
        double[,] scoreMatrix = new double[n, 10];

        for (int i = 0; i < n; i++)
        {
            double[] feat = ExtractFeatures(gray, w, h, boxes[i], thresh);
            double[] scores = ScoreDigit(feat);

            int bestC = 0;
            double best1 = double.NegativeInfinity;
            double best2 = double.NegativeInfinity;

            for (int c = 0; c < 10; c++)
            {
                scoreMatrix[i, c] = scores[c];
                if (scores[c] > best1)
                {
                    best2 = best1;
                    best1 = scores[c];
                    bestC = c;
                }
                else if (scores[c] > best2)
                {
                    best2 = scores[c];
                }
            }

            rawDigits[i] = bestC;
            margins[i] = best1 - best2;
        }

        if (n != 10)
        {
            return new KeypadOcrResult
            {
                Width = w,
                Height = h,
                Threshold = thresh,
                Boxes = boxes,
                RawDigits = rawDigits,
                AssignedDigits = rawDigits,
                Margins = margins,
                IsValidKeypad = false,
                Reason = $"Tìm thấy {n}/10 chữ số"
            };
        }

        // Validate 2-row x 5-col grid geometry
        double row0Y = boxes.Take(5).Average(b => b.CenterY);
        double row1Y = boxes.Skip(5).Average(b => b.CenterY);
        double rowGap = row1Y - row0Y;
        bool rowsDistinct = rowGap > h * 0.20 && rowGap < h * 0.70;
        bool row0Aligned = boxes.Take(5).All(b => Math.Abs(b.CenterY - row0Y) < h * 0.16);
        bool row1Aligned = boxes.Skip(5).All(b => Math.Abs(b.CenterY - row1Y) < h * 0.16);
        bool colsOrdered = true;
        for (int r = 0; r < 2; r++)
        {
            for (int c = 0; c < 4; c++)
            {
                if (boxes[r * 5 + c + 1].CenterX - boxes[r * 5 + c].CenterX < w * 0.08)
                    colsOrdered = false;
            }
        }

        if (!rowsDistinct || !row0Aligned || !row1Aligned || !colsOrdered)
        {
            return new KeypadOcrResult
            {
                Width = w,
                Height = h,
                Threshold = thresh,
                Boxes = boxes,
                RawDigits = rawDigits,
                AssignedDigits = rawDigits,
                Margins = margins,
                IsValidKeypad = false,
                Reason = "Bố cục không khớp lưới 2x5"
            };
        }

        int uniqueRaw = rawDigits.Distinct().Count();
        int[] assigned = SolveMaxWeightAssignment10(scoreMatrix);

        // Require at least 8 unique raw argmax predictions so non-keypad UI never false-triggers
        bool valid = uniqueRaw >= 8 && margins.Average() > 0.05;

        return new KeypadOcrResult
        {
            Width = w,
            Height = h,
            Threshold = thresh,
            Boxes = boxes,
            RawDigits = rawDigits,
            AssignedDigits = assigned,
            Margins = margins,
            IsValidKeypad = valid,
            Reason = valid
                ? (uniqueRaw == 10 ? "OK (10/10 khớp tuyệt đối)" : $"OK (khớp 1-1, raw {uniqueRaw}/10)")
                : $"Độ tin cậy thấp (unique={uniqueRaw}/10)"
        };
    }

    /// <summary>
    /// Exact Kuhn-Munkres (Hungarian) algorithm for 10x10 maximum-weight bipartite matching,
    /// guaranteeing a bijection between the 10 keypad buttons and digits 0..9.
    /// </summary>
    private static int[] SolveMaxWeightAssignment10(double[,] score)
    {
        const int N = 10;
        double maxVal = double.NegativeInfinity;
        for (int i = 0; i < N; i++)
            for (int j = 0; j < N; j++)
                if (score[i, j] > maxVal) maxVal = score[i, j];

        // Convert maximization to minimization
        double[,] cost = new double[N + 1, N + 1];
        for (int i = 1; i <= N; i++)
            for (int j = 1; j <= N; j++)
                cost[i, j] = maxVal - score[i - 1, j - 1];

        double[] u = new double[N + 1];
        double[] v = new double[N + 1];
        int[] p = new int[N + 1];
        int[] way = new int[N + 1];

        for (int i = 1; i <= N; i++)
        {
            p[0] = i;
            int j0 = 0;
            double[] minv = new double[N + 1];
            bool[] used = new bool[N + 1];
            Array.Fill(minv, double.PositiveInfinity);

            do
            {
                used[j0] = true;
                int i0 = p[j0];
                double delta = double.PositiveInfinity;
                int j1 = 0;

                for (int j = 1; j <= N; j++)
                {
                    if (used[j]) continue;
                    double cur = cost[i0, j] - u[i0] - v[j];
                    if (cur < minv[j])
                    {
                        minv[j] = cur;
                        way[j] = j0;
                    }
                    if (minv[j] < delta)
                    {
                        delta = minv[j];
                        j1 = j;
                    }
                }

                for (int j = 0; j <= N; j++)
                {
                    if (used[j])
                    {
                        u[p[j]] += delta;
                        v[j] -= delta;
                    }
                    else
                    {
                        minv[j] -= delta;
                    }
                }

                j0 = j1;
            } while (p[j0] != 0);

            do
            {
                int j1 = way[j0];
                p[j0] = p[j1];
                j0 = j1;
            } while (j0 != 0);
        }

        int[] result = new int[N];
        for (int j = 1; j <= N; j++)
        {
            if (p[j] >= 1 && p[j] <= N)
                result[p[j] - 1] = j - 1;
        }
        return result;
    }
}
