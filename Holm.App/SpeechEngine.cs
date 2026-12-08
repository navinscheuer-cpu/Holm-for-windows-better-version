using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Whisper.net;
using Whisper.net.LibraryLoader;
using WinNotch;

namespace Holm.App;

/// <summary>Speech to text with Whisper, entirely on this PC.</summary>
internal sealed class SpeechEngine : IAsyncDisposable
{
    readonly WhisperFactory _factory;
    readonly WhisperProcessor _processor;

    SpeechEngine(WhisperFactory factory, WhisperProcessor processor) { _factory = factory; _processor = processor; }

    /// <summary>
    /// In the one-file program the native libraries are unpacked to a temporary folder, which Whisper.net doesn't look
    /// into by itself: it is told where they are.
    /// </summary>
    static void FindNativeLibrary()
    {
        if (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") is not string folders) return;
        foreach (var folder in folders.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Directory.Exists(Path.Combine(folder, "runtimes"))) continue;
            RuntimeOptions.LibraryPath = Path.Combine(folder, "whisper.dll");
            return;
        }
    }

    /// <param name="language">"de", "en" … or "auto".</param>
    public static SpeechEngine Load(string modelFile, string language)
    {
        FindNativeLibrary();
        var factory = WhisperFactory.FromPath(modelFile);
        try
        {
            // Half the processor, so the PC stays usable while it listens.
            var builder = factory.CreateBuilder()
                .WithLanguage(language)
                .WithProbabilities()
                .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 2, 8))
                .WithNoContext();
            // Several readings of each sentence are compared, not only the first guess: slower, but fewer wrong words.
            builder.WithBeamSearchSamplingStrategy();
            var processor = builder.Build();
            return new SpeechEngine(factory, processor);
        }
        catch { factory.Dispose(); throw; }
    }

    public async Task<string> TranscribeAsync(float[] samples, CancellationToken ct = default)
    {
        var text = new StringBuilder();
        await foreach (var part in _processor.ProcessAsync(samples, ct).ConfigureAwait(false))
        {
            // What is probably no speech at all is left out.
            if (part.NoSpeechProbability > 0.9f) continue;
            // So is what the model itself hardly believes: better a gap than made-up words.
            if (part.Probability is > 0 and < 0.4f) continue;
            string clean = LectureNotes.Clean(part.Text);
            if (clean.Length > 0) text.Append(clean).Append(' ');
        }
        return text.ToString().Trim();
    }

    public async ValueTask DisposeAsync()
    {
        await _processor.DisposeAsync().ConfigureAwait(false);
        _factory.Dispose();
    }
}
