using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using WinNotch;

namespace Holm.App;

/// <summary>
/// Finds people in a camera picture with a YOLOX model (Megvii, Apache License 2.0) that is inside the program: the
/// small Tiny (quick) or the larger S (more precise). It runs on this PC with ONNX Runtime; the picture never leaves it.
/// </summary>
internal sealed class PersonDetector : IDisposable
{
    readonly InferenceSession _session;
    readonly string _input;
    readonly int _size;
    readonly float[] _tensor;

    PersonDetector(InferenceSession session)
    {
        _session = session;
        _input = session.InputMetadata.Keys.First();
        _size = (int)session.InputMetadata.Values.First().Dimensions[2]; // 416 for Tiny, 640 for S
        _tensor = new float[3 * _size * _size];
    }

    /// <summary>The detector for a model file (checked when it was downloaded), or null if it couldn't be loaded.</summary>
    public static PersonDetector? TryCreate(string modelFile)
    {
        try
        {
            var options = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                IntraOpNumThreads = 2, // the camera watch is meant to run in the background, so it doesn't take the whole PC
                InterOpNumThreads = 1,
            };
            return new PersonDetector(new InferenceSession(File.ReadAllBytes(modelFile), options));
        }
        catch (Exception ex)
        {
            Diag.Log("Person detector: " + ex.Message);
            return null;
        }
    }

    /// <summary>The people in a picture (BGRA, width x height), as boxes in 0..1 of the picture.</summary>
    public IReadOnlyList<Face> Find(byte[] bgra, int width, int height)
    {
        int size = _size;
        double ratio = Math.Min((double)size / height, (double)size / width);
        int w = Math.Max(1, (int)(width * ratio)), h = Math.Max(1, (int)(height * ratio));
        int plane = size * size;
        Array.Fill(_tensor, 114f); // the grey the model was trained to see around a picture
        for (int y = 0; y < h; y++)
        {
            int sy = Math.Min(height - 1, (int)(y / ratio));
            for (int x = 0; x < w; x++)
            {
                int i = (sy * width + Math.Min(width - 1, (int)(x / ratio))) * 4;
                int at = y * size + x;
                _tensor[at] = bgra[i];                 // blue, green, red: the order the model was made with
                _tensor[plane + at] = bgra[i + 1];
                _tensor[2 * plane + at] = bgra[i + 2];
            }
        }
        var input = new DenseTensor<float>(_tensor.AsMemory(), new[] { 1, 3, size, size });
        using var results = _session.Run(new[] { NamedOnnxValue.CreateFromTensor(_input, input) });
        var output = results.First().AsTensor<float>().ToArray();
        return Yolox.Persons(output, ratio, width, height, size);
    }

    public void Dispose() => _session.Dispose();
}
