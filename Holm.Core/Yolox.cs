using System;
using System.Collections.Generic;
using System.Linq;

namespace WinNotch;

// Own addition: reads the answer of the YOLOX person-finding model (Megvii, Apache-2.0). The model itself runs in the
// app (ONNX Runtime); this class only turns its numbers into boxes of people, so it can be tested without a camera.

public static class Yolox
{
    /// <summary>The picture the small model (YOLOX-Tiny) looks at is this many pixels on each side; the larger one uses 640.</summary>
    public const int Input = 416;

    /// <summary>Numbers per candidate: x, y, width, height, "is something there", then 80 classes ("person" is the first).</summary>
    public const int Row = 85;

    static readonly int[] Strides = { 8, 16, 32 };

    /// <summary>How many candidates the model gives for its input size.</summary>
    public static int Candidates => CandidatesFor(Input);

    public static int CandidatesFor(int input) => Strides.Sum(s => (input / s) * (input / s));

    /// <summary>
    /// The people in a model answer, as boxes in 0..1 of the original picture.
    /// <paramref name="output"/> is the answer ([candidates x 85]); the picture was shrunk to fit and put in the top left
    /// corner of the model's square, by <paramref name="ratio"/>.
    /// </summary>
    public static List<Face> Persons(ReadOnlySpan<float> output, double ratio, int imageWidth, int imageHeight, int input = Input, double minScore = 0.35, double overlap = 0.45)
    {
        var found = new List<(Face Box, double Score)>();
        int i = 0;
        foreach (int stride in Strides)
        {
            int size = input / stride;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++, i++)
                {
                    int at = i * Row;
                    if (at + Row > output.Length) return Merge(found, overlap);
                    double score = output[at + 4] * output[at + 5]; // something there, and it is a person
                    if (score < minScore) continue;
                    double cx = (output[at] + x) * stride, cy = (output[at + 1] + y) * stride;
                    double w = Math.Exp(output[at + 2]) * stride, h = Math.Exp(output[at + 3]) * stride;
                    double x0 = Math.Clamp((cx - w / 2) / ratio / imageWidth, 0, 1), y0 = Math.Clamp((cy - h / 2) / ratio / imageHeight, 0, 1);
                    double x1 = Math.Clamp((cx + w / 2) / ratio / imageWidth, 0, 1), y1 = Math.Clamp((cy + h / 2) / ratio / imageHeight, 0, 1);
                    if (x1 - x0 > 0.01 && y1 - y0 > 0.01) found.Add((new Face(x0, y0, x1 - x0, y1 - y0), score));
                }
        }
        return Merge(found, overlap);
    }

    /// <summary>Keeps the best box of each group of boxes that mostly cover each other.</summary>
    static List<Face> Merge(List<(Face Box, double Score)> found, double overlap)
    {
        var kept = new List<Face>();
        foreach (var (box, _) in found.OrderByDescending(f => f.Score))
            if (kept.All(k => Iou(k, box) < overlap)) kept.Add(box);
        return kept;
    }

    public static double Iou(Face a, Face b)
    {
        double w = Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X), h = Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y);
        if (w <= 0 || h <= 0) return 0;
        double inter = w * h;
        return inter / (a.Area + b.Area - inter);
    }
}
