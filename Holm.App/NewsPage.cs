using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WinNotch;

namespace Holm.App;

/// <summary>What is new in this version (its release notes from GitHub), and a way to report a problem.</summary>
internal sealed class NewsPage : HubView
{
    readonly Func<ReleaseNote?> _known;
    readonly Func<Task<ReleaseNote?>> _fetch;
    readonly Action<string> _open;
    readonly string _report;
    readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink };
    readonly SelectableTextBlock _text = new() { FontSize = 13, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
    readonly Button _github = HubTheme.Action("Open on GitHub");

    public NewsPage(Func<ReleaseNote?> known, Func<Task<ReleaseNote?>> fetch, Action<string> open, string reportLink)
    {
        (_known, _fetch, _open, _report) = (known, fetch, open, reportLink);
        var report = HubTheme.Action("Report a problem");
        report.Click += (_, _) => _open(_report);
        var help = new TextBlock
        {
            Text = "“Report a problem” opens a new message on GitHub with only the version and Windows filled in. You can read and change it before you send it; you need a GitHub account for that.",
            FontSize = 11.5, Foreground = HubTheme.Dim, TextWrapping = TextWrapping.Wrap,
        };
        var inner = new StackPanel { Spacing = 10 };
        inner.Children.Add(_title);
        inner.Children.Add(_text);
        inner.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _github, report } });
        inner.Children.Add(help);
        Child = HubTheme.Scroller(new Border
        {
            Background = HubTheme.Card, CornerRadius = new CornerRadius(HubTheme.Round(14)), Padding = new Thickness(18),
            BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1), Child = inner,
        });
        Show(_known());
        if (_known() == null) _ = LoadAsync();
    }

    async Task LoadAsync()
    {
        _text.Text = "Looking for the notes on GitHub…";
        var note = await _fetch();
        Dispatcher.UIThread.Post(() => Show(note));
    }

    void Show(ReleaseNote? note)
    {
        _github.IsVisible = note != null;
        if (note == null)
        {
            _title.Text = "What's new";
            _text.Text = "The notes for this version aren't available (no connection, or none were written).";
            return;
        }
        _title.Text = note.Title;
        _text.Text = note.Text.Length > 0 ? note.Text : "No notes were written for this version.";
        _github.Click += (_, _) => _open(note.Url);
    }
}
