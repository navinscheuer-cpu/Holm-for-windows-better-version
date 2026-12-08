using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Avalonia.Threading;
using WinNotch;
#if HOLM_WINDOWS
using NAudio.Wave;
#endif

namespace Holm.App;

/// <summary>
/// Listens with the microphone and writes down what is said. The sound is only ever held in memory, piece by piece, until
/// it has been turned into text; no recording is saved or sent anywhere. All members are used on the UI thread.
/// </summary>
internal sealed class ListenController
{
#if HOLM_WINDOWS
    public static bool Supported => true;
#else
    public static bool Supported => false;
#endif
    static readonly TimeSpan Longest = TimeSpan.FromHours(3);

    readonly ModelStore _models;
    readonly string _notesFolder, _choiceFile;
    readonly StringBuilder _transcript = new();
    readonly SpeechChunker _chunker = new();
    Channel<float[]>? _pieces;
    Task? _worker;
    CancellationTokenSource? _abort;
    DateTime _started;
    int _waiting;
#if HOLM_WINDOWS
    WaveInEvent? _microphone;
#endif

    public ListenController(string modelFolder, string notesFolder)
    {
        _models = new ModelStore(modelFolder);
        _notesFolder = notesFolder;
        _choiceFile = Path.Combine(modelFolder, "speech-choice.txt");
        try
        {
            if (File.Exists(_choiceFile))
            {
                string name = File.ReadAllText(_choiceFile).Trim();
                Model = Models.FirstOrDefault(m => m.Info.Name == name).Info ?? ModelInfo.Speech;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diag.Log("Speech model choice: " + ex.Message); }
        CheckModel();
    }

    public static readonly IReadOnlyList<(ModelInfo Info, string Title)> Models = new[]
    {
        (ModelInfo.Speech, "Fast (488 MB): light on the PC, more mistakes"),
        (ModelInfo.SpeechAccurate, "Accurate (547 MB): fewer mistakes, much more work"),
        (ModelInfo.SpeechSwiss, "Swiss German (547 MB): trained on dialect, much more work"),
    };

    public ModelInfo Model { get; private set; } = ModelInfo.Speech;

    public bool Downloaded(ModelInfo model)
    {
        var file = new FileInfo(_models.PathOf(model));
        return file.Exists && file.Length == model.Size;
    }

    void CheckModel()
    {
        var file = new FileInfo(_models.PathOf(Model));
        ModelReady = file.Exists && file.Length == Model.Size;
    }

    public void Choose(ModelInfo model)
    {
        if (Listening || Finishing || Download != null || model == Model) return;
        Model = model;
        CheckModel();
        try
        {
            if (!AppSettings.ReadOnly)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_choiceFile)!);
                File.WriteAllText(_choiceFile, model.Name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diag.Log("Speech model choice: " + ex.Message); }
        Raise(ModelReady ? "Ready." : "This model has to be downloaded first.");
    }

    public event Action? Changed;

    public bool ModelReady { get; private set; }
    public double? Download { get; private set; }
    public bool Listening { get; private set; }
    /// <summary>Stopped, but pieces are still being turned into text.</summary>
    public bool Finishing { get; private set; }
    public float Level => Listening ? _chunker.Level : 0;
    public TimeSpan Duration => Listening ? DateTime.Now - _started : TimeSpan.Zero;
    public int Waiting => _waiting;
    public string Transcript => _transcript.ToString();
    public string Status { get; private set; } = "Ready.";
    public string? SavedTo { get; private set; }
    public string Language { get; set; } = "de";
    public string NotesFolder => _notesFolder;
    /// <summary>Which microphone: its name, or empty for the one Windows uses as standard.</summary>
    public string Microphone { get; set; } = "";

    public static IReadOnlyList<string> Microphones()
    {
        var names = new List<string>();
#if HOLM_WINDOWS
        try { for (int i = 0; i < WaveInEvent.DeviceCount; i++) names.Add(WaveInEvent.GetCapabilities(i).ProductName); }
        catch (Exception ex) { Diag.Log("Microphones: " + ex.Message); }
#endif
        return names;
    }
    public DateTime Started => _started;

    void Raise(string? status = null)
    {
        if (status != null) Status = status;
        Changed?.Invoke();
    }

    public async Task DownloadModelAsync()
    {
        if (Download != null || ModelReady) return;
        Download = 0;
        Raise("Downloading the speech model…");
        int shown = 0;
        var progress = new Progress<double>(p =>
        {
            if (Download == null || (int)(p * 200) == shown) return;
            shown = (int)(p * 200);
            Download = p;
            Raise();
        });
        string? error = await Task.Run(() => _models.EnsureAsync(Model, progress));
        Download = null;
        ModelReady = error == null;
        Raise(error ?? "The model is ready.");
    }

    public async Task StartAsync()
    {
        if (!Supported || Listening || Finishing || !ModelReady) return;
        Finishing = true; // nothing else may start while the model loads
        Raise("Loading the speech model…");
        SpeechEngine engine;
        try
        {
            // The checksum is looked at again before the file is handed to the native code.
            if (!await Task.Run(() => _models.IsReady(Model))) { ModelReady = false; Finishing = false; Raise("The model file is damaged. Download it again."); return; }
            string path = _models.PathOf(Model), language = Language;
            engine = await Task.Run(() => SpeechEngine.Load(path, language));
        }
        catch (Exception ex)
        {
            Diag.Log("Speech model didn't load: " + ex);
            Finishing = false;
            Raise("Speech recognition doesn't start on this PC.");
            return;
        }
        Finishing = false;
        _transcript.Clear();
        SavedTo = null;
        _chunker.ShortestSeconds = Model == ModelInfo.Speech ? 14 : 22;
        _chunker.Reset();
        _waiting = 0;
        _abort = new CancellationTokenSource();
        _pieces = Channel.CreateUnbounded<float[]>();
        _started = DateTime.Now;
        if (!OpenMicrophone()) { await engine.DisposeAsync(); Raise("No microphone, or Windows doesn't allow it (Settings › Privacy › Microphone)."); return; }
        Listening = true;
        _worker = WorkAsync(engine, _pieces.Reader, _abort.Token);
        Raise("Listening. The text appears piece by piece, a little behind.");
    }

    async Task WorkAsync(SpeechEngine engine, ChannelReader<float[]> pieces, CancellationToken ct)
    {
        try
        {
            await foreach (var piece in pieces.ReadAllAsync(ct))
            {
                string text = await Task.Run(() => engine.TranscribeAsync(piece, ct), ct);
                _waiting--;
                if (text.Length > 0) _transcript.Append(text).Append(' ');
                Raise();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Diag.Log("Speech recognition failed: " + ex);
            CloseMicrophone();
            Listening = false;
            Raise("Speech recognition stopped with an error.");
        }
        finally { await engine.DisposeAsync(); }
    }

    /// <summary>Stops the microphone, turns the rest into text and saves the notes.</summary>
    public async Task StopAsync()
    {
        if (!Listening) return;
        CloseMicrophone();
        Listening = false;
        Finishing = true;
        if (_chunker.Take() is { } rest) { _waiting++; _pieces?.Writer.TryWrite(rest); }
        _pieces?.Writer.TryComplete();
        Raise("Finishing the notes…");
        if (_worker != null) await _worker;
        Finishing = false;
        SavedTo = Save();
        Raise(_transcript.Length == 0 ? WhyNothing()
            : SavedTo != null ? "Done. The notes are saved." : "Done, but the notes couldn't be saved. Copy them.");
    }

    /// <summary>Ends at once (the program is closing); what is heard so far is saved.</summary>
    public void Shutdown()
    {
        if (!Listening && !Finishing) return;
        CloseMicrophone();
        Listening = false;
        _abort?.Cancel();
        SavedTo = Save();
    }

    string WhyNothing()
        => _chunker.Loudest < 0.0012f ? "The microphone delivered only silence. Choose another microphone below, or check that it isn't muted."
            : "Sound came in, but no words were understood. Speak a bit longer or closer, and check the language.";

    string? Save()
    {
        if (_transcript.Length == 0 || AppSettings.ReadOnly) return null;
        try
        {
            Directory.CreateDirectory(_notesFolder);
            string path = Path.Combine(_notesFolder, $"Lesson {_started.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture)}.md");
            File.WriteAllText(path, LectureNotes.Document(_transcript.ToString(), _started));
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diag.Log("Couldn't save the notes: " + ex.Message); return null; }
    }

    bool OpenMicrophone()
    {
#if HOLM_WINDOWS
        try
        {
            if (WaveInEvent.DeviceCount == 0) return false;
            // -1 is the standard microphone of Windows; plain 0 would be whichever happens to be listed first.
            int device = -1;
            var names = Microphones();
            for (int i = 0; i < names.Count; i++) if (names[i] == Microphone) device = i;
            var microphone = new WaveInEvent { DeviceNumber = device, WaveFormat = new WaveFormat(SpeechChunker.Rate, 16, 1), BufferMilliseconds = 100 };
            microphone.DataAvailable += (_, e) =>
            {
                var samples = new float[e.BytesRecorded / 2];
                for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
                Dispatcher.UIThread.Post(() => Heard(microphone, samples));
            };
            microphone.RecordingStopped += (_, e) =>
            {
                if (e.Exception == null) return;
                Diag.Log("Microphone stopped: " + e.Exception.Message);
                Dispatcher.UIThread.Post(async () => { if (_microphone == microphone) await StopAsync(); });
            };
            _microphone = microphone;
            microphone.StartRecording();
            return true;
        }
        catch (Exception ex)
        {
            Diag.Log("Microphone didn't open: " + ex.Message);
            CloseMicrophone();
        }
#endif
        return false;
    }

#if HOLM_WINDOWS
    void Heard(WaveInEvent from, float[] samples)
    {
        if (from != _microphone || !Listening) return;
        foreach (var piece in _chunker.Add(samples)) { _waiting++; _pieces?.Writer.TryWrite(piece); }
        if (Duration > Longest) _ = StopAsync();
        else Raise();
    }
#endif

    void CloseMicrophone()
    {
#if HOLM_WINDOWS
        var microphone = _microphone;
        _microphone = null;
        if (microphone == null) return;
        try { microphone.StopRecording(); microphone.Dispose(); }
        catch (Exception ex) { Diag.Log("Microphone didn't close: " + ex.Message); }
#endif
    }
}
