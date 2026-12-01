using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using WinNotch;

namespace Holm.App;

/// <summary>
/// The camera watch: a live picture, your face in a green frame and anybody else in a red one, three steps beside it
/// (learn, choose where to switch, watch).
/// </summary>
internal sealed class GuardPage : HubView
{
    const double PictureWidth = 320;

    static readonly IBrush Good = HubTheme.Green, Alarm = HubTheme.Red;

    readonly GuardController _guard;
    readonly Image _preview = new() { Width = PictureWidth, Height = 180, Stretch = Stretch.Fill };
    readonly Canvas _drawing = new() { Width = PictureWidth, Height = 180, IsHitTestVisible = false };
    readonly TextBlock _status = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center };
    readonly Ellipse _dot = new() { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 8, 0) };
    readonly Border _live = new();
    readonly TextBlock _liveText = new() { FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brushes.White };
    readonly TextBlock _hint = new() { FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = Avalonia.Media.TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(30, 0) };
    readonly TextBlock _meterLabel = new() { Text = "How much changed behind you", FontSize = 11, Foreground = HubTheme.Dim };
    readonly TextBlock _mode = new() { FontSize = 11, Foreground = HubTheme.Faint };
    readonly ProgressBar _change = new() { Minimum = 0, Maximum = 1, Height = 6 };
    readonly Button _start;
    readonly StackPanel _modelBox = new() { Spacing = 6, IsVisible = false };
    readonly TextBlock _modelText = new() { FontSize = 12, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
    readonly Button _modelButton = HubTheme.Action("Download", primary: true);
    readonly ProgressBar _modelBar = new() { Minimum = 0, Maximum = 1, Height = 6, IsVisible = false };
    readonly Button _learn, _quick;
    readonly Button _show = HubTheme.Action("Show camera");
    readonly ComboBox _modes = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox _windows = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly DispatcherTimer _refreshWindows = new() { Interval = TimeSpan.FromSeconds(2) };
    WriteableBitmap? _bitmap;
    byte[] _pixels = new byte[PictureWidth > 0 ? (int)PictureWidth * 360 * 4 : 0];
    List<string> _knownTitles = new(), _knownModes = new();
    Grid _pictureGrid = null!;
    double _pictureHeight = 180;
    bool _fillingModes;

    public GuardPage(GuardController guard)
    {
        _guard = guard;
        _guard.PreviewOn = true;
        _start = HubTheme.Action("Start watching", primary: true);
        _start.FontSize = 14;
        _start.HorizontalAlignment = HorizontalAlignment.Stretch;
        _start.HorizontalContentAlignment = HorizontalAlignment.Center;
        _start.Padding = new Thickness(14, 10);
        _start.Click += async (_, _) => { if (_guard.Watching) _guard.Stop(); else await _guard.StartAsync(); Refresh(); };
        _learn = Stretched(HubTheme.Action("Step out, then sit down (best)", primary: true));
        _learn.Click += async (_, _) => await _guard.LearnAsync(stepOut: true);
        _quick = Stretched(HubTheme.Action("Quick: just sit and look (6 s)"));
        _quick.Click += async (_, _) => await _guard.LearnAsync(stepOut: false);

        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,18,*") };
        layout.Children.Add(LeftColumn());
        var right = RightColumn();
        Grid.SetColumn(right, 2);
        layout.Children.Add(right);
        Child = HubTheme.Scroller(layout);

        _guard.Changed += OnChanged;
        _refreshWindows.Tick += (_, _) => FillWindows();
        _refreshWindows.Start();
        FillWindows();
        Refresh();
        Anim.Cascade((Panel)right, 60, 5);
    }

    static Button Stretched(Button button)
    {
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        return button;
    }

    public override void Detach()
    {
        _guard.Changed -= OnChanged;
        _guard.PreviewOn = false;
        _refreshWindows.Stop();
        _guard.HideCamera(); // a camera that was only being looked at goes off with the page
    }

    void OnChanged() => Dispatcher.UIThread.Post(Refresh);

    // ───────────── the left side: the live picture ─────────────

    Control LeftColumn()
    {
        _live.CornerRadius = new CornerRadius(8);
        _live.Padding = new Thickness(8, 3);
        _live.Margin = new Thickness(12);
        _live.HorizontalAlignment = HorizontalAlignment.Left;
        _live.VerticalAlignment = VerticalAlignment.Top;
        _live.Child = _liveText;

        var picture = new Grid { Width = PictureWidth, Height = 180, Background = Brushes.Black };
        _pictureGrid = picture;
        picture.Children.Add(_preview);
        picture.Children.Add(_drawing);
        picture.Children.Add(_hint);
        picture.Children.Add(_live);
        var frame = new Border
        {
            CornerRadius = new CornerRadius(HubTheme.Round(16)), ClipToBounds = true, Child = picture, HorizontalAlignment = HorizontalAlignment.Left,
            BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1),
        };
        RenderOptions.SetBitmapInterpolationMode(_preview, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        row.Children.Add(_dot);
        Grid.SetColumn(_status, 1);
        row.Children.Add(_status);
        var pill = new Border
        {
            Background = HubTheme.Card, CornerRadius = new CornerRadius(HubTheme.Round(12)), Padding = new Thickness(14, 10),
            BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1), Child = row,
        };
        var meter = new StackPanel { Spacing = 4, Children = { _meterLabel, _change } };

        _show.Click += async (_, _) => { if (_guard.CameraOn) _guard.HideCamera(); else await _guard.ShowCameraAsync(); Refresh(); };
        _modes.SelectionChanged += async (_, _) =>
        {
            if (_fillingModes || _modes.SelectedItem is not string choice) return;
            await _guard.ChangeModeAsync(choice.StartsWith("Auto", StringComparison.Ordinal) ? "" : choice.Split(' ')[0]);
        };
        var cameraRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
        cameraRow.Children.Add(_modes);
        Grid.SetColumn(_show, 2);
        cameraRow.Children.Add(_show);
        var viewTip = new TextBlock
        {
            Text = "Too narrow? Pick another camera mode: the one with the widest view depends on your camera. Show camera lets you compare.",
            FontSize = 11, Foreground = HubTheme.Dim, TextWrapping = TextWrapping.Wrap,
        };
        return new StackPanel { Width = PictureWidth, Spacing = 10, Children = { frame, _mode, cameraRow, viewTip, pill, meter, _start } };
    }

    // ───────────── the right side: three steps ─────────────

    Control RightColumn()
    {
        var steps = new StackPanel { Spacing = 12 };
        steps.Children.Add(Step("1", "Learn the room and your face",
            "First you leave the picture for 4 seconds, then you sit down and look at the screen. Holm learns the empty room (people and faces on a wall are ignored), you and your face. Short on room? Use the quick way.",
            new StackPanel { Spacing = 8, Children = { _learn, _quick } }));
        steps.Children.Add(Step("2", "Where to switch", "When somebody else comes into the picture, Holm switches here.", Actions()));
        steps.Children.Add(Step("3", "What it watches for", "You get a green frame. A person or a face that isn't you, or a big change behind you, gets a red frame, and then Holm switches.", Tuning()));
        steps.Children.Add(new TextBlock
        {
            Text = "The pictures stay on this PC, small and grey, in memory only; nothing is saved or sent. Windows finds the faces on this PC; Holm doesn't know who anybody is. " +
                   "Please don't use it where a test or a rule says you must not.",
            FontSize = 11, Foreground = HubTheme.Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 4, 0, 0),
        });
        return steps;
    }

    static Control Step(string number, string title, string help, Control body)
    {
        var badge = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = HubTheme.Accent, VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = number, FontWeight = FontWeight.Bold, FontSize = 13, Foreground = HubTheme.OnAccent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var inner = new StackPanel { Spacing = 8, Margin = new Thickness(12, 0, 0, 0) };
        inner.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink });
        inner.Children.Add(new TextBlock { Text = help, FontSize = 12, Foreground = HubTheme.Dim, TextWrapping = TextWrapping.Wrap });
        inner.Children.Add(body);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        row.Children.Add(badge);
        Grid.SetColumn(inner, 1);
        row.Children.Add(inner);
        return new Border
        {
            Background = HubTheme.Card, CornerRadius = new CornerRadius(HubTheme.Round(14)), Padding = new Thickness(16),
            BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1), Child = row,
        };
    }

    Control Actions()
    {
        var kind = new ComboBox { ItemsSource = new[] { "Bring a window to the front", "Show the desktop", "Alt + Tab (the last window)" }, SelectedIndex = (int)_guard.Settings.Action, HorizontalAlignment = HorizontalAlignment.Stretch };
        var title = HubTheme.Field("or part of its title");
        title.Text = _guard.Settings.WindowTitle;
        void ShowRows() { _windows.IsVisible = title.IsVisible = kind.SelectedIndex == 0; }
        kind.SelectionChanged += (_, _) => { _guard.Settings.Action = (GuardAction)kind.SelectedIndex; _guard.Save(); ShowRows(); };
        _windows.SelectionChanged += (_, _) => { if (_windows.SelectedItem is string chosen && chosen != title.Text) title.Text = chosen; };
        _windows.DropDownOpened += (_, _) => FillWindows(force: true); // the list is made fresh each time it opens
        title.TextChanged += (_, _) => { _guard.Settings.WindowTitle = title.Text ?? ""; _guard.Save(); };
        ShowRows();
        var test = HubTheme.Action("Try it now");
        var result = new TextBlock { FontSize = 12, Foreground = HubTheme.Dim, VerticalAlignment = VerticalAlignment.Center };
        test.Click += (_, _) => result.Text = _guard.Switch() ? "Done." : "No window with that title is open.";
        var tip = new TextBlock
        {
            Text = "The list follows what you open. A browser tab can't be switched from outside: drag it into its own browser window, then it shows up here.",
            FontSize = 11.5, Foreground = HubTheme.Dim, TextWrapping = TextWrapping.Wrap,
        };
        return new StackPanel { Spacing = 8, Children = { kind, _windows, title, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { test, result } }, tip } };
    }

    Control Tuning()
    {
        _modelBox.Children.Add(_modelText);
        _modelBox.Children.Add(_modelBar);
        _modelBox.Children.Add(_modelButton);
        _modelButton.Click += async (_, _) => await _guard.DownloadModelAsync();
        var persons = new CheckBox { Content = "Another person (the whole body, from any side)", IsChecked = _guard.Settings.ReactToPersons };
        persons.IsCheckedChanged += (_, _) => { _guard.Settings.ReactToPersons = persons.IsChecked == true; _guard.Save(); };
        var precise = new CheckBox { Content = "Precise detection (a bigger model: better, but uses more of your PC)", IsChecked = _guard.Settings.PreciseDetection };
        precise.IsCheckedChanged += async (_, _) => await _guard.ChangePrecisionAsync(precise.IsChecked == true);
        var back = new CheckBox { Content = "When they've gone, switch back to my window", IsChecked = _guard.Settings.ReturnBack };
        back.IsCheckedChanged += (_, _) => { _guard.Settings.ReturnBack = back.IsChecked == true; _guard.Save(); };
        var faces = new CheckBox { Content = "Another face in the picture", IsChecked = _guard.Settings.ReactToFaces };
        faces.IsCheckedChanged += (_, _) => { _guard.Settings.ReactToFaces = faces.IsChecked == true; _guard.Save(); };
        var change = new CheckBox { Content = "A big change in the background (also people you don't see from the front)", IsChecked = _guard.Settings.ReactToChange };
        change.IsCheckedChanged += (_, _) => { _guard.Settings.ReactToChange = change.IsChecked == true; _guard.Save(); };
        var slider = new Slider { Minimum = 0, Maximum = 1, Value = _guard.Settings.Sensitivity, HorizontalAlignment = HorizontalAlignment.Stretch };
        slider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { _guard.Settings.Sensitivity = slider.Value; _guard.Save(); } };
        var words = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        words.Children.Add(new TextBlock { Text = "Calmer", FontSize = 11.5, Foreground = HubTheme.Dim });
        var more = new TextBlock { Text = "More sensitive", FontSize = 11.5, Foreground = HubTheme.Dim, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(more, 1);
        words.Children.Add(more);
        var edges = new CheckBox { Content = "Also: watch only the left and right edges", IsChecked = _guard.Settings.OnlyEdges };
        edges.IsCheckedChanged += (_, _) => { _guard.Settings.OnlyEdges = edges.IsChecked == true; _guard.Save(); };
        var wide = new CheckBox { Content = "Wide view: the whole camera picture", IsChecked = _guard.Settings.WideView };
        wide.IsCheckedChanged += async (_, _) =>
        {
            _guard.Settings.WideView = wide.IsChecked == true;
            _guard.Save();
            if (_guard.Watching) { _guard.Stop(); await _guard.StartAsync(); }
        };
        string faceNote = GuardController.FacesSupported ? "" : "\nThis PC can't find faces, so only changes in the background count.";
        var note = new TextBlock { Text = "More sensitive also finds smaller faces far back in the room." + faceNote, FontSize = 11, Foreground = HubTheme.Dim, TextWrapping = TextWrapping.Wrap };
        return new StackPanel { Spacing = 8, Children = { _modelBox, persons, faces, change, slider, words, note, back, precise, edges, wide } };
    }

    /// <summary>
    /// The open windows, kept up to date while the page is open: every two seconds, and fresh when the list opens.
    /// What is picked stays picked; the list isn't touched while it is open.
    /// </summary>
    void FillWindows(bool force = false)
    {
        if (!force && _windows.IsDropDownOpen) return;
        var titles = GuardController.WindowTitles();
        string wanted = _guard.Settings.WindowTitle;
        if (wanted.Length > 0 && !titles.Contains(wanted)) titles.Insert(0, wanted);
        if (titles.SequenceEqual(_knownTitles)) return;
        _knownTitles = titles;
        _windows.ItemsSource = titles;
        _windows.SelectedItem = wanted.Length > 0 && titles.Contains(wanted) ? wanted : null;
    }

    /// <summary>The camera's modes in the list: "Auto" first, then the sizes it offers.</summary>
    void FillModes()
    {
        var wanted = new List<string> { "Auto (wide, about 1280 × 720)" };
        wanted.AddRange(_guard.Modes.Select(mode => mode.Split('x') is { Length: 2 } p ? $"{mode}  ({p[0]} × {p[1]})" : mode));
        if (wanted.SequenceEqual(_knownModes)) return;
        _knownModes = wanted;
        _fillingModes = true;
        _modes.ItemsSource = wanted;
        string chosen = _guard.Settings.Mode;
        _modes.SelectedIndex = chosen.Length == 0 ? 0 : Math.Max(0, wanted.FindIndex(w => w.StartsWith(chosen + " ", StringComparison.Ordinal)));
        _fillingModes = false;
    }

    // ───────────── drawing the picture ─────────────

    void Refresh()
    {
        bool watching = _guard.Watching, learning = _guard.Learning;
        var faces = _guard.Faces;
        bool someoneElse = watching && (faces is { Others.Count: > 0 } || _guard.People is { Others.Count: > 0 } || _guard.Reading is { Others.Count: > 0 } or { MeTooBig: true });
        _status.Text = _guard.Status;
        _dot.Fill = someoneElse ? Alarm : watching || learning ? Good : HubTheme.Faint;
        _start.Content = watching ? "Stop watching" : "Start watching";
        _learn.IsEnabled = _quick.IsEnabled = !learning;
        _change.Value = Math.Min(1, _guard.LastChange / Math.Max(0.01, _guard.Limit * 2));
        _change.IsVisible = _meterLabel.IsVisible = watching;
        _live.IsVisible = watching || learning;
        _live.Background = learning ? HubTheme.Accent : someoneElse ? Alarm : Good;
        _liveText.Text = learning ? "●  LEARNING" : someoneElse ? "●  SOMEONE ELSE" : "●  WATCHING";
        _mode.Text = _guard.FormatText.Length > 0 ? "Camera mode: " + _guard.FormatText + (_guard.ZoomText.Length > 0 ? " · " + _guard.ZoomText : "") : "";
        _show.Content = _guard.CameraOn ? "Hide camera" : "Show camera";
        FillModes();
        bool needModel = _guard.Settings.ReactToPersons && !_guard.ModelReady;
        _modelBox.IsVisible = needModel || _guard.ModelProgress >= 0;
        if (_modelBox.IsVisible)
        {
            var model = _guard.WantedModel;
            _modelText.Text = _guard.ModelProgress >= 0 ? $"Downloading the {model.Title.ToLowerInvariant()}\u2026 {_guard.ModelProgress:P0}"
                : $"To find whole people Holm needs the {model.Title.ToLowerInvariant()} ({model.Size / 1_000_000} MB). It is downloaded once from GitHub (Apache licence) and checked; nothing else is sent. Without it, faces and background changes still work.";
            _modelBar.IsVisible = _guard.ModelProgress >= 0;
            _modelBar.Value = Math.Max(0, _guard.ModelProgress);
            _modelButton.IsVisible = _guard.ModelProgress < 0;
            _modelButton.Content = $"Download ({model.Size / 1_000_000} MB)";
        }
        FitPicture();
        _hint.IsVisible = _guard.Frame == null;
        _hint.Text = "No picture yet.\nClick “Show camera”, or learn the room to switch the camera on.";

        _drawing.Children.Clear();
        if (_guard.Preview is { } preview) ShowFrame(preview);
        if (_guard.Frame == null || learning && faces == null) return;
        if (faces != null)
        {
            if (faces.You is { } you) DrawFace(you, Good, "YOU", thin: true);
            foreach (var other in faces.Others) DrawFace(other, Alarm, "?", thin: true);
        }
        if (_guard.People is { } people)
        {
            if (people.You is { } body) DrawFace(body, Good, "YOU");
            foreach (var other in people.Others) DrawFace(other, Alarm, "PERSON");
        }
        if (watching && _guard.Reading is { } reading)
            foreach (var box in reading.Others) DrawBox(box);
    }

    /// <summary>The picture box keeps the camera's proportions (wide for 16:9).</summary>
    void FitPicture()
    {
        double height = Math.Round(PictureWidth * _guard.PreviewHeight / GuardController.PreviewWidth);
        if (_guard.Frame == null || Math.Abs(height - _pictureHeight) < 1) return;
        _pictureHeight = height;
        _preview.Height = _drawing.Height = _pictureGrid.Height = height;
    }

    /// <summary>The picture in grey, mirrored like a mirror: your left is the picture's left.</summary>
    void ShowFrame(byte[] grey)
    {
        int w = GuardController.PreviewWidth, h = _guard.PreviewHeight;
        if (grey.Length != w * h) return;
        if (_bitmap == null || _bitmap.PixelSize.Width != w || _bitmap.PixelSize.Height != h)
        {
            _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            _pixels = new byte[w * h * 4];
        }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte g = grey[y * w + (w - 1 - x)];
                int i = (y * w + x) * 4;
                _pixels[i] = _pixels[i + 1] = _pixels[i + 2] = g;
                _pixels[i + 3] = 255;
            }
        using (var buffer = _bitmap.Lock())
            for (int y = 0; y < h; y++) Marshal.Copy(_pixels, y * w * 4, buffer.Address + y * buffer.RowBytes, w * 4);
        _preview.Source = null; // the same bitmap again wouldn't repaint
        _preview.Source = _bitmap;
    }

    /// <summary>A frame round a face: green for you, red for somebody else.</summary>
    void DrawFace(Face face, IBrush brush, string label, bool thin = false)
    {
        double x = (1 - (face.X + face.W)) * PictureWidth, y = face.Y * _pictureHeight, w = face.W * PictureWidth, h = face.H * _pictureHeight;
        var frame = new Rectangle { Width = w, Height = h, Stroke = brush, StrokeThickness = thin ? 2 : 3, RadiusX = 8, RadiusY = 8, Opacity = thin ? 0.8 : 1 };
        Canvas.SetLeft(frame, x);
        Canvas.SetTop(frame, y);
        _drawing.Children.Add(frame);
        if (thin && label == "YOU") return; // the face needs no tag when the whole body has one
        var tag = new Border
        {
            Background = brush, CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1),
            Child = new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
        };
        Canvas.SetLeft(tag, x);
        Canvas.SetTop(tag, Math.Max(0, y - 20));
        _drawing.Children.Add(tag);
    }

    /// <summary>Something new in the background that isn't a face: a red box.</summary>
    void DrawBox(Box box)
    {
        double sy = _pictureHeight / SceneGuard.Height, sx = PictureWidth / SceneGuard.Width;
        double x = (SceneGuard.Width - 1 - box.X1) * sx, y = box.Y0 * sy;
        var rectangle = new Rectangle
        {
            Width = box.Width * sx, Height = box.Height * sy, Stroke = Alarm, StrokeThickness = 3, RadiusX = 6, RadiusY = 6,
            Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0x45, 0x3A)),
        };
        Canvas.SetLeft(rectangle, x);
        Canvas.SetTop(rectangle, y);
        _drawing.Children.Add(rectangle);
    }
}
