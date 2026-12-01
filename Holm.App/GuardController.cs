using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Threading;
using WinNotch;
#if HOLM_WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Devices;
using Windows.Media.FaceAnalysis;
using Windows.Media.MediaProperties;
#endif

namespace Holm.App;

/// <summary>What happens when somebody else comes into the picture.</summary>
internal enum GuardAction { BringWindow, ShowDesktop, AltTab }

/// <summary>
/// Watches the camera and switches away when somebody else comes into the picture: another face (found by Windows),
/// or a big change in the background. The camera runs as one steady stream; the pictures are small and grey, kept in
/// memory only, and never saved or sent.
/// </summary>
internal sealed class GuardController
{
    public sealed class Options
    {
        public double Sensitivity { get; set; } = 0.5;
        public bool OnlyEdges { get; set; }
        public GuardAction Action { get; set; } = GuardAction.BringWindow;
        public string WindowTitle { get; set; } = "";
        /// <summary>The camera's whole picture (16:9, about 1280 x 720). Off picks the smallest mode, which many cameras crop.</summary>
        public bool WideView { get; set; } = true;
        /// <summary>A camera mode picked by hand as "1280x720"; empty lets Holm choose.</summary>
        public string Mode { get; set; } = "";
        /// <summary>Switch when a face other than yours is in the picture.</summary>
        public bool ReactToFaces { get; set; } = true;
        /// <summary>Switch when the background changes a lot (people you don't see from the front, too).</summary>
        public bool ReactToChange { get; set; } = true;
        /// <summary>Switch when a whole person other than you is in the picture (found by the model inside Holm).</summary>
        public bool ReactToPersons { get; set; } = true;
        /// <summary>The larger model for finding people: more precise, but it uses more of the PC.</summary>
        public bool PreciseDetection { get; set; } = true;
        /// <summary>When the other person has gone, switch back to the window you were in.</summary>
        public bool ReturnBack { get; set; } = true;
    }

    /// <summary>Seconds you sit and work as usual while the background is learned.</summary>
    public const int LearnSeconds = 6;
    static readonly TimeSpan FrameEvery = TimeSpan.FromMilliseconds(130); // about 7 pictures a second
    /// <summary>A camera needs a moment after it starts: brightness and colour settle in.</summary>
    static readonly TimeSpan WarmUp = TimeSpan.FromMilliseconds(1500);
    public const int PreviewWidth = 320;
    const int FaceWidth = 512; // faces are looked for in a picture this wide: small faces far back need the pixels, but it has to be quick

    readonly SceneGuard _scene = new();
    readonly FaceGuard _faces = new();
    readonly ModelStore _models = new(Path.Combine(Diag.Folder, "models"));
    // People are bigger than faces: smaller boxes than this are not somebody.
    readonly FaceGuard _persons = new() { MinWidthCalm = 0.10, MinWidthSensitive = 0.04 };
    readonly string _file;
    List<byte[]>? _learning;
    List<IReadOnlyList<Face>>? _learningFaces, _learningPersons;
    DateTime _lastFrame = DateTime.MinValue, _openedAt = DateTime.MaxValue;
    bool _busy;
    int _detecting; // 1 while a face search runs: the next picture doesn't wait for it
#if HOLM_WINDOWS
    MediaCapture? _camera;
    MediaFrameReader? _reader;
    FaceDetector? _detector;
    PersonDetector? _personDetector;
#endif

    public Options Settings { get; private set; } = new();
    public bool Watching { get; private set; }
    public bool Learning => _learning != null;
    public bool HasBackground => _scene.HasBackground;
    public double LastChange => _scene.LastChange;
    public double Limit => _scene.Limit;
    public double WatchedShare => _scene.WatchedShare;
    public bool KnowsYourFace => _faces.You != null;
    public bool KnowsYourBody => _persons.You != null;
    /// <summary>The model file that finds people, for the quick or precise setting.</summary>
    public ModelInfo WantedModel => Settings.PreciseDetection ? ModelInfo.Precise : ModelInfo.Quick;
    /// <summary>Whether that file is there and checked. Worked out now and then (it reads the file), not with every picture.</summary>
    public bool ModelReady { get; private set; }
    /// <summary>How far the download is (0..1), or -1 when none runs.</summary>
    public double ModelProgress { get; private set; } = -1;

    void CheckModel() => ModelReady = _models.IsReady(WantedModel);

    /// <summary>Downloads the model for the current setting from GitHub (once; it is checked against its checksum).</summary>
    public async Task DownloadModelAsync()
    {
        if (ModelProgress >= 0) return;
        var model = WantedModel;
        ModelProgress = 0;
        Say($"Downloading the {model.Title.ToLowerInvariant()} ({model.Size / 1_000_000} MB) from GitHub\u2026");
        string? error = await _models.EnsureAsync(model, new Progress<double>(p => { ModelProgress = p; Changed?.Invoke(); }));
        ModelProgress = -1;
        await Task.Run(CheckModel);
        if (error != null) { Say(error); return; }
#if HOLM_WINDOWS
        if (_reader != null && Settings.ReactToPersons)
        {
            _personDetector?.Dispose();
            _personDetector = await Task.Run(() => PersonDetector.TryCreate(_models.PathOf(model)));
        }
#endif
        Say("The model is ready.");
    }
    /// <summary>The people (whole bodies) in the last picture, told apart: you and the others.</summary>
    public FaceReading? People { get; private set; }
    /// <summary>Whether the model that finds people is loaded.</summary>
    public bool PersonAiReady
    {
        get
        {
#if HOLM_WINDOWS
            return _personDetector != null;
#else
            return false;
#endif
        }
    }
    /// <summary>Set by the page while it is open.</summary>
    public bool PreviewOn { get; set; }
    /// <summary>The newest small grey picture (96 x 72) that is compared, or null.</summary>
    public byte[]? Frame { get; private set; }
    /// <summary>The same picture a bit sharper for the preview.</summary>
    public byte[]? Preview { get; private set; }
    /// <summary>The height of the preview, so that it keeps the camera's proportions.</summary>
    public int PreviewHeight { get; private set; } = 180;
    /// <summary>What the last picture showed of the background: where you are, what else is new.</summary>
    public SceneReading? Reading { get; private set; }
    /// <summary>The faces in the last picture, told apart: yours and the others'.</summary>
    public FaceReading? Faces { get; private set; }
    /// <summary>The camera mode in use, e.g. "1280 x 720 at 15 pictures a second".</summary>
    public string FormatText { get; private set; } = "";
    /// <summary>The picture sizes this camera offers, widest first, as "1280x720". Known once the camera has been opened.</summary>
    public List<string> Modes { get; } = new();
    /// <summary>What was done about the camera's zoom.</summary>
    public string ZoomText { get; private set; } = "";
    public string Status { get; private set; } = "Not watching.";
    public event Action? Changed;

    public bool CameraOn
    {
        get
        {
#if HOLM_WINDOWS
            return _reader != null;
#else
            return false;
#endif
        }
    }

    /// <summary>Whether Windows can find faces on this PC.</summary>
    public static bool FacesSupported
    {
        get
        {
#if HOLM_WINDOWS
            try { return FaceDetector.IsSupported; } catch (Exception) { return false; }
#else
            return false;
#endif
        }
    }

    public GuardController(string file)
    {
        _file = file;
        try { if (File.Exists(file)) Settings = JsonSerializer.Deserialize<Options>(File.ReadAllText(file)) ?? new(); }
        catch (Exception ex) when (ex is JsonException or IOException) { Diag.Log("Guard settings unreadable: " + ex.Message); }
        Apply();
        _ = Task.Run(CheckModel); // not now, on the screen's thread: it reads the whole file
    }

    public static bool Supported =>
#if HOLM_WINDOWS
        OperatingSystem.IsWindows();
#else
        false;
#endif

    public void Save()
    {
        Apply();
        try { File.WriteAllText(_file, JsonSerializer.Serialize(Settings)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diag.Log("Couldn't save guard settings: " + ex.Message); }
    }

    void Apply()
    {
        _scene.Sensitivity = _faces.Sensitivity = _persons.Sensitivity = Settings.Sensitivity;
        _scene.OnlyEdges = Settings.OnlyEdges;
    }

    void Say(string status) { Status = status; Changed?.Invoke(); }

    // ───────────── the camera: one steady stream ─────────────

    async Task<bool> OpenCameraAsync()
    {
#if HOLM_WINDOWS
        if (_reader != null) return true;
        try
        {
            // Exclusive control lets Holm turn the camera's zoom right out; if another app holds the camera, read-only still works.
            var camera = new MediaCapture();
            bool exclusive = true;
            try
            {
                await camera.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    StreamingCaptureMode = StreamingCaptureMode.Video,
                    SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                    MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                });
            }
            catch (Exception ex) when (ex is not UnauthorizedAccessException)
            {
                exclusive = false;
                camera.Dispose();
                camera = new MediaCapture();
                await camera.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    StreamingCaptureMode = StreamingCaptureMode.Video,
                    SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                    MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                });
            }
            ZoomText = "";
            try
            {
                var zoom = camera.VideoDeviceController.ZoomControl;
                if (zoom.Supported && exclusive)
                {
                    zoom.Configure(new ZoomSettings { Mode = ZoomTransitionMode.Auto, Value = zoom.Min });
                    ZoomText = "Zoom turned right out";
                }
            }
            catch (Exception ex) { Diag.Log("Camera zoom: " + ex.Message); }
            var source = camera.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color);
            if (source == null) { camera.Dispose(); Say("This camera gives no colour pictures."); return false; }
            // Wide view: the camera's whole picture (16:9 around 1280 x 720, a calm 15 pictures a second). The smallest
            // modes are often a crop of the middle, which looks zoomed in.
            static double Rate(MediaFrameFormat format) => format.FrameRate.Numerator / (double)Math.Max(1u, format.FrameRate.Denominator);
            var formats = source.SupportedFormats.Where(format => format.VideoFormat.Width >= 320).ToList();
            Modes.Clear();
            Modes.AddRange(formats.OrderByDescending(format => format.VideoFormat.Width * format.VideoFormat.Height)
                                  .Select(format => $"{format.VideoFormat.Width}x{format.VideoFormat.Height}").Distinct());
            var chosen = Settings.Mode.Length == 0 ? null
                : formats.Where(format => $"{format.VideoFormat.Width}x{format.VideoFormat.Height}" == Settings.Mode)
                         .OrderBy(format => Rate(format) < 14 ? 1000 : Rate(format)).FirstOrDefault();
            MediaFrameFormat? pick = chosen ?? (Settings.WideView
                ? formats.Where(format => format.VideoFormat.Width is >= 640 and <= 1280 && Math.Abs(format.VideoFormat.Width / (double)format.VideoFormat.Height - 16.0 / 9) < 0.05)
                         .OrderByDescending(format => format.VideoFormat.Width).ThenBy(format => Rate(format) < 14 ? 1000 : Rate(format)).FirstOrDefault()
                  ?? formats.Where(format => format.VideoFormat.Width <= 1280).OrderByDescending(format => format.VideoFormat.Width * format.VideoFormat.Height).FirstOrDefault()
                : formats.OrderBy(format => format.VideoFormat.Width * format.VideoFormat.Height).ThenBy(format => Rate(format)).FirstOrDefault());
            if (pick != null)
            {
                try { await source.SetFormatAsync(pick); }
                catch (Exception ex) { Diag.Log("Camera format: " + ex.Message); }
            }
            var current = source.CurrentFormat;
            FormatText = current == null ? "" : $"{current.VideoFormat.Width} × {current.VideoFormat.Height} · {Rate(current):0} per second";
            var reader = await camera.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            reader.FrameArrived += OnFrame;
            if (await reader.StartAsync() != MediaFrameReaderStartStatus.Success)
            {
                reader.FrameArrived -= OnFrame;
                reader.Dispose();
                camera.Dispose();
                Say("The camera couldn't be started.");
                return false;
            }
            try { _detector = FaceDetector.IsSupported ? await FaceDetector.CreateAsync() : null; }
            catch (Exception ex) { Diag.Log("Face detector: " + ex.Message); _detector = null; }
            // The model that finds whole people takes a moment to load; it is done off the screen's thread.
            await Task.Run(CheckModel);
            if (Settings.ReactToPersons && ModelReady) _personDetector ??= await Task.Run(() => PersonDetector.TryCreate(_models.PathOf(WantedModel)));
            (_camera, _reader) = (camera, reader);
            _openedAt = DateTime.UtcNow;
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            Say("No access to the camera. Turn on “Let desktop apps access your camera” in Windows Settings › Privacy & security › Camera.");
        }
        catch (Exception ex)
        {
            Diag.Log("Camera: " + ex.Message);
            Say("No camera found, or another app is using it.");
        }
        return false;
#else
        await Task.CompletedTask;
        Say("The camera is only supported on Windows.");
        return false;
#endif
    }

    void CloseCamera()
    {
#if HOLM_WINDOWS
        if (_reader != null)
        {
            _reader.FrameArrived -= OnFrame;
            try { _reader.StopAsync().AsTask().Wait(2000); } catch (Exception ex) { Diag.Log("Camera stop: " + ex.Message); }
            _reader.Dispose();
        }
        _camera?.Dispose();
        (_reader, _camera, _detector) = (null, null, null);
        _personDetector?.Dispose();
        _personDetector = null;
        _openedAt = DateTime.MaxValue;
#endif
    }

#if HOLM_WINDOWS
    /// <summary>A frame from the camera, on a pool thread: made small and grey, faces looked for, then handed to the UI thread.</summary>
    void OnFrame(MediaFrameReader reader, MediaFrameArrivedEventArgs args)
    {
        var now = DateTime.UtcNow;
        if (now - _openedAt < WarmUp || now - _lastFrame < FrameEvery) { using var skipped = reader.TryAcquireLatestFrame(); return; }
        _lastFrame = now;
        try
        {
            using var frame = reader.TryAcquireLatestFrame();
            var bitmap = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (bitmap == null) return;
            var converted = bitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8 ? bitmap : SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
            int w = converted.PixelWidth, h = converted.PixelHeight;
            var bgra = new byte[w * h * 4];
            converted.CopyToBuffer(bgra.AsBuffer());
            if (!ReferenceEquals(converted, bitmap)) converted.Dispose();
            int previewHeight = Math.Clamp((int)Math.Round(PreviewWidth * (double)h / w), 60, 360);
            var (grey, preview) = Shrink(bgra, w, h, previewHeight);
            // The background is looked at at once; the faces are searched for on the side and arrive when they are found.
            Dispatcher.UIThread.Post(() => { PreviewHeight = previewHeight; Process(grey, preview); });
            if ((_detector != null || _personDetector != null) && System.Threading.Interlocked.CompareExchange(ref _detecting, 1, 0) == 0)
            {
                var copy = bgra;
                _ = Task.Run(() =>
                {
                    try
                    {
                        var faces = Settings.ReactToFaces ? FindFaces(copy, w, h) : Array.Empty<Face>();
                        var people = Settings.ReactToPersons ? FindPeopleThrottled(copy, w, h) : Array.Empty<Face>();
                        Dispatcher.UIThread.Post(() => ProcessFaces(faces, people));
                    }
                    finally { System.Threading.Interlocked.Exchange(ref _detecting, 0); }
                });
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Diag.Log("Camera frame: " + ex.Message);
        }
    }

    DateTime _lastPeople = DateTime.MinValue;
    IReadOnlyList<Face> _peopleBefore = Array.Empty<Face>();

    /// <summary>
    /// The precise model takes a good fraction of a second a picture: it is asked about four times a second, and in
    /// between the last answer counts (a person doesn't move that far).
    /// </summary>
    IReadOnlyList<Face> FindPeopleThrottled(byte[] bgra, int w, int h)
    {
        if (Settings.PreciseDetection && DateTime.UtcNow - _lastPeople < TimeSpan.FromMilliseconds(220)) return _peopleBefore;
        _lastPeople = DateTime.UtcNow;
        return _peopleBefore = FindPeople(bgra, w, h);
    }

    /// <summary>The whole people the model finds in the picture, as boxes in 0..1 of its width and height.</summary>
    IReadOnlyList<Face> FindPeople(byte[] bgra, int w, int h)
    {
        try { return _personDetector?.Find(bgra, w, h) ?? Array.Empty<Face>(); }
        catch (Exception ex)
        {
            Diag.Log("People: " + ex.Message);
            return Array.Empty<Face>();
        }
    }

    /// <summary>The faces Windows finds in the picture, as boxes in 0..1 of its width and height.</summary>
    IReadOnlyList<Face> FindFaces(byte[] bgra, int w, int h)
    {
        var detector = _detector;
        if (detector == null) return Array.Empty<Face>();
        try
        {
            int gw = Math.Min(FaceWidth, w), gh = Math.Max(1, (int)Math.Round(gw * (double)h / w));
            var grey = new byte[gw * gh];
            for (int y = 0; y < gh; y++)
                for (int x = 0; x < gw; x++)
                {
                    int i = (Math.Min(h - 1, y * h / gh) * w + Math.Min(w - 1, x * w / gw)) * 4;
                    grey[y * gw + x] = (byte)((bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8);
                }
            using var picture = SoftwareBitmap.CreateCopyFromBuffer(grey.AsBuffer(), BitmapPixelFormat.Gray8, gw, gh);
            var found = detector.DetectFacesAsync(picture).AsTask().GetAwaiter().GetResult();
            return found.Select(f => new Face(f.FaceBox.X / (double)gw, f.FaceBox.Y / (double)gh, f.FaceBox.Width / (double)gw, f.FaceBox.Height / (double)gh)).ToList();
        }
        catch (Exception ex)
        {
            Diag.Log("Faces: " + ex.Message);
            return Array.Empty<Face>();
        }
    }

    /// <summary>The picture twice: 96 x 72 grey to compare, and a sharper grey one to look at.</summary>
    static (byte[] Compare, byte[] Preview) Shrink(byte[] bgra, int w, int h, int previewHeight)
    {
        static int Luma(byte[] bgra, int i) => (bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8;
        var compare = new byte[SceneGuard.Width * SceneGuard.Height];
        for (int y = 0; y < SceneGuard.Height; y++)
            for (int x = 0; x < SceneGuard.Width; x++)
            {
                int sum = 0;
                for (int dy = 0; dy < 3; dy++)
                    for (int dx = 0; dx < 3; dx++)
                    {
                        int sx = Math.Min(w - 1, (x * 3 + dx) * w / (SceneGuard.Width * 3));
                        int sy = Math.Min(h - 1, (y * 3 + dy) * h / (SceneGuard.Height * 3));
                        sum += Luma(bgra, (sy * w + sx) * 4);
                    }
                compare[y * SceneGuard.Width + x] = (byte)(sum / 9);
            }
        var preview = new byte[PreviewWidth * previewHeight];
        for (int y = 0; y < previewHeight; y++)
            for (int x = 0; x < PreviewWidth; x++)
            {
                int sx = Math.Min(w - 1, (x * 2 + 1) * w / (PreviewWidth * 2));
                int sy = Math.Min(h - 1, (y * 2 + 1) * h / (previewHeight * 2));
                preview[y * PreviewWidth + x] = (byte)Luma(bgra, (sy * w + sx) * 4);
            }
        return (compare, preview);
    }
#endif

    // ───────────── what the pictures do ─────────────

    /// <summary>The next picture, on the UI thread: while learning it is collected, while watching the background is compared.</summary>
    void Process(byte[] picture, byte[] preview)
    {
        Frame = picture;
        Preview = preview;
        if (_learning is { } learning)
        {
            learning.Add(picture);
            Changed?.Invoke();
            return;
        }
        if (!Watching) { Changed?.Invoke(); return; }
        bool changed = _scene.Update(picture);
        Reading = _scene.Last;
        if (Settings.ReactToChange && (Reading is { Others.Count: > 0 } or { MeTooBig: true })) SomeoneElse(true);
        if (changed && Settings.ReactToChange) { Trigger("something changed behind you"); return; }
        Changed?.Invoke();
    }

    /// <summary>The faces and people of a picture, on the UI thread, when the search is done: they arrive a little after the picture.</summary>
    void ProcessFaces(IReadOnlyList<Face> faces, IReadOnlyList<Face> people)
    {
        if (_learning != null) { _learningFaces?.Add(faces); _learningPersons?.Add(people); }
        if (!Watching)
        {
            Faces = _faces.Read(faces);   // so you can see that you are found before you start
            People = _persons.Read(people);
            Changed?.Invoke();
            return;
        }
        bool strangerFace = _faces.Update(faces, out var faceReading);
        bool strangerBody = _persons.Update(people, out var peopleReading);
        Faces = faceReading;
        People = peopleReading;
        bool anyone = Settings.ReactToFaces && faceReading.Others.Count > 0 || Settings.ReactToPersons && peopleReading.Others.Count > 0
                      || Settings.ReactToChange && Reading is { Others.Count: > 0 } or { MeTooBig: true };
        SomeoneElse(anyone);
        if (strangerBody && Settings.ReactToPersons) { Trigger("another person"); return; }
        if (strangerFace && Settings.ReactToFaces) { Trigger("another face"); return; }
        Changed?.Invoke();
    }

    void Trigger(string why)
    {
        bool done = Switch();
        Say($"{DateTime.Now:HH:mm:ss}: {why}, " + (done ? "switched." : "no window with that title is open."));
    }

    /// <summary>The precise or the quick model was chosen: the model is loaded again.</summary>
    public async Task ChangePrecisionAsync(bool precise)
    {
        Settings.PreciseDetection = precise;
        Save();
        if (!CameraOn) { await Task.Run(CheckModel); Changed?.Invoke(); return; }
#if HOLM_WINDOWS
        if (_reader == null) return;
        var old = _personDetector;
        _personDetector = null;
        old?.Dispose();
        await Task.Run(CheckModel);
        if (Settings.ReactToPersons && ModelReady) _personDetector = await Task.Run(() => PersonDetector.TryCreate(_models.PathOf(WantedModel)));
        Changed?.Invoke();
#else
        await Task.CompletedTask;
#endif
    }

    /// <summary>Takes pictures for a number of seconds, saying what to do meanwhile.</summary>
    async Task<(List<byte[]> Pictures, List<IReadOnlyList<Face>> Faces, List<IReadOnlyList<Face>> People)> CollectAsync(string words, int seconds)
    {
        _learning = new List<byte[]>();
        _learningFaces = new List<IReadOnlyList<Face>>();
        _learningPersons = new List<IReadOnlyList<Face>>();
        for (int left = seconds; left > 0; left--)
        {
            Say($"{words} ({left})");
            await Task.Delay(1000);
        }
        var result = (_learning, _learningFaces, _learningPersons);
        _learning = null;
        _learningFaces = null;
        _learningPersons = null;
        return result;
    }

    async Task WaitAsync(string words, int seconds)
    {
        for (int left = seconds; left > 0; left--)
        {
            Say($"{words} ({left})");
            await Task.Delay(1000);
        }
    }

    /// <summary>
    /// Learns the room and you. With <paramref name="stepOut"/> you leave the picture first and then sit down, so Holm
    /// knows the empty room (and any faces on the wall) and then you; without, you just sit and work.
    /// </summary>
    public async Task LearnAsync(bool stepOut)
    {
        if (_busy || Learning) return;
        _busy = true;
        bool wasWatching = Watching;
        try
        {
            if (!await OpenCameraAsync()) return;
            await Task.Delay(WarmUp); // let the camera settle before the first picture counts
            if (stepOut)
            {
                await WaitAsync("Get ready, then step out of the picture", 3);
                var empty = await CollectAsync("Stay out of the picture", 4);
                await WaitAsync("Now sit down at your desk as usual", 3);
                var seated = await CollectAsync("Look at the screen as usual, move a little", 5);
                if (empty.Pictures.Count < 3 || seated.Pictures.Count < 3) { Say("Too few pictures came from the camera. Try again."); return; }
                _scene.Calibrate(empty.Pictures, seated.Pictures);
                _faces.Learn(empty.Faces, seated.Faces);
                _persons.Learn(empty.People, seated.People);
            }
            else
            {
                var taken = await CollectAsync("Look at the screen as usual and move a little", LearnSeconds);
                if (taken.Pictures.Count < 6) { Say("Too few pictures came from the camera. Try again."); return; }
                _scene.Calibrate(taken.Pictures);
                _faces.Learn(new List<IReadOnlyList<Face>>(), taken.Faces);
                _persons.Learn(new List<IReadOnlyList<Face>>(), taken.People);
            }
            Reading = null;
            string room = _faces.Room.Count > 0 ? $" {_faces.Room.Count} face(s) on the wall or in a photo are ignored." : "";
            Say((_faces.You != null
                    ? "Learned, and I found your face" + (_persons.You != null ? " and you." : ".")
                    : FacesSupported ? "Learned the room, but I couldn't see your face: sit facing the camera." : "Learned the room. This PC can't find faces, so only changes in the background count.")
                + room + (wasWatching ? "" : " Now start watching."));
        }
        finally
        {
            _learning = null;
            _learningFaces = _learningPersons = null;
            _busy = false;
            if (!Watching) CloseCamera();
        }
    }

    public async Task StartAsync()
    {
        if (Watching || _busy) return;
        if (!_scene.HasBackground) { Say("Learn the room first."); return; }
        if (!await OpenCameraAsync()) return;
        Watching = true;
        Say("Watching. The camera light is on.");
    }

    public void Stop()
    {
        if (!Watching) return;
        Watching = false;
        Reading = null;
        People = null;
        CloseCamera();
        Say("Stopped. The camera is off.");
    }

    /// <summary>Shows what the camera sees, without learning or watching: to aim it and compare modes.</summary>
    public async Task ShowCameraAsync()
    {
        if (_busy || CameraOn) return;
        _busy = true;
        try
        {
            if (!await OpenCameraAsync()) return;
            Say("The camera is on. Aim it so you sit in the picture, then learn.");
        }
        finally { _busy = false; }
    }

    /// <summary>Turns the camera off again if nothing needs it.</summary>
    public void HideCamera()
    {
        if (Watching || Learning || _busy) return;
        CloseCamera();
        Frame = null;
        Preview = null;
        Faces = null;
        People = null;
        Say("The camera is off.");
    }

    /// <summary>The camera mode changed: the camera starts again with it.</summary>
    public async Task ChangeModeAsync(string mode)
    {
        Settings.Mode = mode;
        Save();
        if (!CameraOn || _busy || Learning) return;
        CloseCamera();
        await OpenCameraAsync();
        Changed?.Invoke();
    }

    // ───────────── switching away ─────────────

    /// <summary>What was in front before Holm switched, and what it switched to: to go back when the other person has gone.</summary>
    IntPtr _cameFrom, _wentTo;
    GuardAction _wentBy;
    bool _awayFromHere;
    DateTime _lastOther = DateTime.MinValue;
    static readonly TimeSpan GoneAfter = TimeSpan.FromSeconds(4);

    public bool Switch()
    {
#if HOLM_WINDOWS
        _cameFrom = GetForegroundWindow();
        _wentBy = Settings.Action;
#endif
        bool done = Do(Settings.Action, Settings.WindowTitle);
#if HOLM_WINDOWS
        _wentTo = GetForegroundWindow();
        _awayFromHere = done;
        _lastOther = DateTime.UtcNow;
#endif
        return done;
    }

    /// <summary>
    /// Somebody else is in the picture right now: they are not gone yet. Called with every picture of the face, person and
    /// background checks; when it has been quiet for a few seconds, Holm goes back to where you were.
    /// </summary>
    void SomeoneElse(bool there)
    {
        if (there) { _lastOther = DateTime.UtcNow; return; }
        if (!_awayFromHere || !Settings.ReturnBack || DateTime.UtcNow - _lastOther < GoneAfter) return;
        _awayFromHere = false;
#if HOLM_WINDOWS
        bool back = _wentBy switch
        {
            // Only if you haven't gone somewhere else yourself meanwhile.
            GuardAction.BringWindow => GetForegroundWindow() == _wentTo && _cameFrom != IntPtr.Zero && IsWindow(_cameFrom) && ToFront(_cameFrom),
            GuardAction.ShowDesktop => OnDesktop() && Keys(0x5B, 0x44),
            _ => GetForegroundWindow() == _wentTo && Keys(0x12, 0x09),
        };
        if (back) Say($"{DateTime.Now:HH:mm:ss}: they've gone, back to your window.");
#endif
    }

    /// <summary>The titles of the open windows, to pick one from.</summary>
    public static List<string> WindowTitles()
    {
#if HOLM_WINDOWS
        var titles = new List<string>();
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle)) return true;
            var text = new StringBuilder(256);
            GetWindowText(handle, text, text.Capacity);
            string title = text.ToString().Trim();
            if (title.Length > 0 && title != "Program Manager" && title != "Holm" && !titles.Contains(title)) titles.Add(title);
            return true;
        }, IntPtr.Zero);
        return titles;
#else
        return new();
#endif
    }

    static bool Do(GuardAction action, string title)
    {
#if HOLM_WINDOWS
        switch (action)
        {
            case GuardAction.ShowDesktop:
                Keys(0x5B, 0x44); // Windows + D
                return true;
            case GuardAction.AltTab:
                Keys(0x12, 0x09); // Alt + Tab
                return true;
            default:
                if (title.Trim().Length == 0) return false;
                IntPtr found = IntPtr.Zero;
                EnumWindows((handle, _) =>
                {
                    if (!IsWindowVisible(handle)) return true;
                    var text = new StringBuilder(256);
                    GetWindowText(handle, text, text.Capacity);
                    if (!text.ToString().Contains(title.Trim(), StringComparison.CurrentCultureIgnoreCase)) return true;
                    found = handle;
                    return false;
                }, IntPtr.Zero);
                return found != IntPtr.Zero && ToFront(found);
        }
#else
        return false;
#endif
    }

#if HOLM_WINDOWS
    /// <summary>
    /// A window to the front without Windows refusing and flashing the taskbar button: this thread joins the input of
    /// the window that has the front for a moment, which is what makes SetForegroundWindow allowed.
    /// </summary>
    static bool ToFront(IntPtr window)
    {
        if (IsIconic(window)) ShowWindow(window, 9); // restore
        IntPtr front = GetForegroundWindow();
        uint frontThread = GetWindowThreadProcessId(front, out _), me = GetCurrentThreadId();
        bool attached = frontThread != 0 && frontThread != me && AttachThreadInput(me, frontThread, true);
        try
        {
            BringWindowToTop(window);
            return SetForegroundWindow(window);
        }
        finally
        {
            if (attached) AttachThreadInput(me, frontThread, false);
        }
    }

    /// <summary>The desktop is in front (after Windows + D).</summary>
    static bool OnDesktop()
    {
        var name = new StringBuilder(64);
        GetClassName(GetForegroundWindow(), name, name.Capacity);
        return name.ToString() is "Progman" or "WorkerW";
    }

    static bool Keys(byte modifier, byte key)
    {
        keybd_event(modifier, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, 2, UIntPtr.Zero);
        keybd_event(modifier, 0, 2, UIntPtr.Zero);
        return true;
    }

    delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr handle);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr handle, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr handle, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr handle);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint thread, uint other, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
#endif
}
