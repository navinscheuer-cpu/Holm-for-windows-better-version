using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WinNotch;

namespace Holm.App;

/// <summary>Lesson notes: a big microphone button, what is important, a summary, dates for the calendar, and the text.</summary>
internal sealed class ListenPage : HubView
{
    readonly ListenController _listen;
    readonly CalendarBook _calendar;
    readonly Func<string, Task> _copy;
    readonly Action<string> _open;
    readonly Button _mic = new() { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0) };
    readonly TextBlock _micGlyph = HubTheme.Glyph("\uE720", 26, Brushes.White);
    readonly Border _stopSquare = new() { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), Background = Brushes.White };
    readonly TextBlock _headline = Text("", 15);
    readonly TextBlock _status = Text("", 12, HubTheme.Dim);
    readonly ProgressBar _level = new() { Minimum = 0, Maximum = 1, Height = 6, Margin = new Thickness(0, 4, 0, 0) };
    readonly ComboBox _language = new() { ItemsSource = new[] { "German (and Swiss German)", "English", "French", "Recognise by itself" }, Width = 250 };
    readonly ComboBox _microphone = new() { Width = 250 };
    readonly List<(ModelInfo Info, Border Row, TextBlock Mark, TextBlock State)> _choices = new();
    readonly StackPanel _modelBox = new() { Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
    readonly ProgressBar _modelBar = new() { Minimum = 0, Maximum = 1, Height = 6 };
    readonly Button _download = HubTheme.Action("Download", primary: true);
    readonly StackPanel _important = new() { Spacing = 8 }, _summary = new() { Spacing = 8 }, _dates = new() { Spacing = 8 };
    readonly SelectableTextBlock _transcript = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Look.Ink };
    readonly List<Button> _tabs = new();
    readonly List<Control> _views = new();
    readonly StackPanel _notes = new() { Spacing = 6 };
    readonly Control _empty;
    readonly Button _copyNotes = HubTheme.Action("Copy the notes"), _copyText = HubTheme.Action("Copy the full text"), _folder = HubTheme.Action("Open the notes folder");
    int _tab;
    readonly HashSet<string> _added = new();
    static readonly string[] Codes = { "de", "en", "fr", "auto" };
    string? _shown;

    public ListenPage(ListenController listen, CalendarBook calendar, Func<string, Task> copy, Action<string> open)
    {
        (_listen, _calendar, _copy, _open) = (listen, calendar, copy, open);

        _mic.Content = _micGlyph;
        _mic.Click += async (_, _) => { if (_listen.Listening) await _listen.StopAsync(); else await _listen.StartAsync(); };
        _language.SelectedIndex = Math.Max(0, Array.IndexOf(Codes, _listen.Language));
        _language.SelectionChanged += (_, _) => _listen.Language = Codes[Math.Max(0, _language.SelectedIndex)];
        const string Standard = "Windows standard";
        var microphones = new List<string> { Standard };
        microphones.AddRange(ListenController.Microphones());
        _microphone.ItemsSource = microphones;
        _microphone.SelectedIndex = Math.Max(0, microphones.IndexOf(_listen.Microphone));
        _microphone.SelectionChanged += (_, _) => _listen.Microphone = _microphone.SelectedIndex > 0 ? (string)_microphone.SelectedItem! : "";

        // The big button with what it is doing beside it.
        var side = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Children = { _headline, _status, _level } };
        _headline.FontWeight = FontWeight.SemiBold;
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        head.Children.Add(_mic);
        Grid.SetColumn(side, 1);
        head.Children.Add(side);
        var record = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                head,
                Text("Only record when the people in the room agree: without that it is against the law. The sound is never saved, only text.", 11.5, HubTheme.Dim),
            },
        };

        // Which model: three plain choices, each saying what it is good for.
        var models = new StackPanel { Spacing = 6 };
        models.Children.Add(Choice(ModelInfo.Speech, "Quick", "For standard German on a quiet desk. Text after about 15 s. Makes the most mistakes."));
        models.Children.Add(Choice(ModelInfo.SpeechAccurate, "Accurate", "For standard German in a noisy room. Much better, but text after 30 s or more."));
        models.Children.Add(Choice(ModelInfo.SpeechSwiss, "Swiss German", "For people speaking dialect. Writes standard German. As slow as Accurate."));
        _download.Click += async (_, _) => await _listen.DownloadModelAsync();
        _modelBox.Children.Add(_modelBar);
        _modelBox.Children.Add(_download);
        models.Children.Add(_modelBox);
        models.Children.Add(Text("All three are free and run on this PC. Swiss German model by Flurin17 (CC BY-NC 4.0, not for commercial use).", 11, HubTheme.Faint));

        var input = new StackPanel { Spacing = 10, Children = { Setting("Microphone", _microphone), Setting("Language", _language) } };

        // What came out: one card with tabs instead of four boxes under each other.
        var tabs = new WrapPanel();
        var body = new Panel();
        foreach (var (title, view) in new (string, Control)[]
                 {
                     ("Important", _important), ("Dates", _dates), ("Summary", _summary),
                     ("Full text", new ScrollViewer { Content = _transcript, MaxHeight = 260 }),
                 })
        {
            int index = _tabs.Count;
            var tab = HubTheme.Action(title);
            tab.Margin = new Thickness(0, 0, 8, 8);
            tab.Click += (_, _) => { _tab = index; ShowTab(); };
            _tabs.Add(tab);
            tabs.Children.Add(tab);
            _views.Add(view);
            body.Children.Add(view);
        }
        var results = new StackPanel { Spacing = 6, Children = { tabs, body } };

        _copyNotes.Click += async (_, _) => await _copy(LectureNotes.Document(_listen.Transcript, _listen.Started == default ? DateTime.Now : _listen.Started));
        _copyText.Click += async (_, _) => await _copy(_listen.Transcript);
        _folder.Click += (_, _) => { System.IO.Directory.CreateDirectory(_listen.NotesFolder); _open(_listen.NotesFolder); };
        var buttons = new WrapPanel { Children = { _copyNotes, _copyText, _folder } };
        foreach (var b in buttons.Children) b.Margin = new Thickness(0, 0, 8, 8);

        _empty = Card(Text("Press the microphone. Exams, homework, dates and a summary then show up here.", 12.5, HubTheme.Dim));
        _notes.Children.Add(Card(results));

        var column = new StackPanel();
        column.Children.Add(Heading("Record"));
        column.Children.Add(Card(record));
        column.Children.Add(Heading("Your notes"));
        column.Children.Add(_empty);
        column.Children.Add(_notes);
        column.Children.Add(Heading("Speech model"));
        column.Children.Add(Card(models));
        column.Children.Add(Heading("Sound"));
        column.Children.Add(Card(input));
        column.Children.Add(new Border { Margin = new Thickness(0, 12, 0, 0), Child = buttons });
        Child = HubTheme.Scroller(column);

        _listen.Changed += Refresh;
        ShowTab();
        Refresh();
        Anim.Cascade(column);
    }

    Control Choice(ModelInfo model, string title, string help)
    {
        var mark = Text("", 15, HubTheme.Accent);
        mark.Width = 22;
        var name = Text(title, 13.5);
        name.FontWeight = FontWeight.SemiBold;
        var state = Text("", 11.5, HubTheme.Dim);
        var words = new StackPanel { Spacing = 2, Children = { name, Text(help, 11.5, HubTheme.Dim) } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,10,Auto") };
        grid.Children.Add(mark);
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);
        Grid.SetColumn(state, 3);
        grid.Children.Add(state);
        var row = new Border
        {
            Child = grid, Padding = new Thickness(12, 10), CornerRadius = new CornerRadius(HubTheme.Round(10)), BorderThickness = new Thickness(1),
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
        };
        row.PointerReleased += (_, _) => { _listen.Choose(model); Refresh(); };
        _choices.Add((model, row, mark, state));
        return row;
    }

    static Control Setting(string label, Control control)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(Text(label));
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return grid;
    }

    void ShowTab()
    {
        for (int i = 0; i < _tabs.Count; i++)
        {
            _views[i].IsVisible = i == _tab;
            _tabs[i].Opacity = i == _tab ? 1 : 0.55;
            _tabs[i].BorderBrush = i == _tab ? HubTheme.Accent : HubTheme.Line;
        }
    }
    public override void Detach() => _listen.Changed -= Refresh;

    static TextBlock Text(string text, double size = 13, IBrush? color = null) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Look.Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
    };

    static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = HubTheme.Dim, Margin = new Thickness(4, 14, 0, 6),
    };

    static Border Card(Control content) => new()
    {
        Background = HubTheme.Card, CornerRadius = new CornerRadius(HubTheme.Round(12)), Padding = new Thickness(16),
        BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1), Child = content,
    };

    void Refresh()
    {
        bool on = _listen.Listening, busy = _listen.Finishing;
        _mic.Content = on ? _stopSquare : _micGlyph;
        _mic.Background = on ? HubTheme.Red : HubTheme.Accent;
        _mic.IsEnabled = on || (!busy && ListenController.Supported && _listen.ModelReady);
        ToolTip.SetTip(_mic, on ? "Stop" : "Start listening");
        _language.IsEnabled = _microphone.IsEnabled = !on && !busy;
        _empty.IsVisible = _listen.Transcript.Length == 0;
        _notes.IsVisible = _listen.Transcript.Length > 0;
        _headline.Text = on ? "Listening  " + _listen.Duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : busy ? "One moment…" : !_listen.ModelReady ? "Download a speech model first"
            : "Press to start";
        _status.Text = (!ListenController.Supported ? "Listening works on Windows only." : _listen.Status)
                       + (_listen.Waiting > 0 ? $"  ({_listen.Waiting} piece(s) still to be written down)" : "");
        _level.Value = _listen.Level;
        _level.IsVisible = on;
        foreach (var (info, row, mark, state) in _choices)
        {
            bool chosen = info == _listen.Model;
            mark.Text = chosen ? "●" : "○";
            row.BorderBrush = chosen ? HubTheme.Accent : HubTheme.Line;
            row.IsEnabled = !on && !busy && _listen.Download == null;
            state.Text = _listen.Downloaded(info) ? "✓ on this PC" : $"{info.Size / 1048576} MB";
        }
        _modelBox.IsVisible = !_listen.ModelReady;
        _modelBar.IsVisible = _listen.Download != null;
        _modelBar.Value = _listen.Download ?? 0;
        _download.IsEnabled = _listen.Download == null;
        _download.Content = _listen.Download is { } done ? $"Downloading… {done:P0}" : "Download the chosen model (once)";
        // The notes only change when the text does, not with every tick of the level bar.
        if (_shown == _listen.Transcript) return;
        _shown = _listen.Transcript;
        _transcript.Text = _shown.Length == 0 ? "Nothing yet." : _shown;
        _copyNotes.IsEnabled = _copyText.IsEnabled = _shown.Length > 0;

        _important.Children.Clear();
        foreach (var h in LectureNotes.Highlights(_shown))
            _important.Children.Add(Text($"{h.Kind}  ·  {h.Sentence}"));
        if (_important.Children.Count == 0) _important.Children.Add(Text("Exams, homework, deadlines and \"this is important\" show up here.", 12.5, HubTheme.Dim));

        _summary.Children.Clear();
        foreach (var s in LectureNotes.Summary(_shown)) _summary.Children.Add(Text("•  " + s));
        if (_summary.Children.Count == 0) _summary.Children.Add(Text("Comes as soon as there is some text.", 12.5, HubTheme.Dim));
        FillDates();
    }

    void FillDates()
    {
        _dates.Children.Clear();
        var day = DateOnly.FromDateTime(_listen.Started == default ? DateTime.Now : _listen.Started);
        foreach (var hint in LectureNotes.Dates(_shown, day))
        {
            string key = $"{hint.Day}|{hint.Title}";
            var add = HubTheme.Action(_added.Contains(key) ? "Added" : "Add to calendar");
            add.IsEnabled = !_added.Contains(key);
            add.Click += (_, _) =>
            {
                if (_calendar.Add(hint.Day, hint.Time?.ToString("HH:mm", CultureInfo.InvariantCulture), hint.Title) == null) { add.Content = "Couldn't add"; return; }
                _added.Add(key);
                add.Content = "Added";
                add.IsEnabled = false;
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,Auto") };
            string when = hint.Day.ToString("ddd d MMM", CultureInfo.InvariantCulture) + (hint.Time is { } t ? " " + t.ToString("HH:mm", CultureInfo.InvariantCulture) : "");
            row.Children.Add(Text($"{when}  ·  {hint.Sentence}"));
            Grid.SetColumn(add, 2);
            row.Children.Add(add);
            _dates.Children.Add(row);
        }
        if (_dates.Children.Count == 0) _dates.Children.Add(Text("When an exam or deadline is said with a day (\"on Friday\"), you can add it here with one click. Check the date.", 12.5, HubTheme.Dim));
    }
}
