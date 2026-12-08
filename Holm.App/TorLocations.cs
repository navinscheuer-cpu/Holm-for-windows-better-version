using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WinNotch;

namespace Holm.App;

/// <summary>What the Location card needs from the notch.</summary>
internal sealed record TorControls(Func<TorSession?> Session, Func<string> Status, Func<TorCountry, Task> Connect, Func<Task> NewRoute, Action Disconnect, Func<TorCountry?> Wanted);

/// <summary>The "Location" card of the VPN page: one tile per continent, through Tor.</summary>
internal sealed class TorLocations : StackPanel
{
    readonly TorControls _tor;
    readonly TextBlock _status = PageParts.Text("", 12.5, HubTheme.Dim);
    readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 100, Height = 5, MinWidth = 0, CornerRadius = new CornerRadius(3), Foreground = HubTheme.Accent };
    readonly List<(TorCountry Country, Border Tile)> _tiles = new();
    readonly Button _route = HubTheme.Action("New route");
    readonly Button _off = HubTheme.Action("Disconnect");
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    public TorLocations(TorControls tor)
    {
        _tor = tor;
        Spacing = 12;
        Children.Add(PageParts.Text("Free, through the Tor network. Browsers use it, many other programs don't. The VPN pauses meanwhile.", 12, HubTheme.Dim));
        var fastest = Tile(TorSession.Fastest);
        _tiles.Add((TorSession.Fastest, fastest));
        Children.Add(fastest);
        var grid = new UniformGrid { Columns = 3 };
        foreach (var country in TorSession.Countries)
        {
            var tile = Tile(country);
            _tiles.Add((country, tile));
            grid.Children.Add(tile);
        }
        Children.Add(grid);
        Children.Add(_bar);
        Children.Add(_status);
        _route.Click += async (_, _) => await _tor.NewRoute();
        _off.Click += (_, _) => { _tor.Disconnect(); Refresh(); };
        _off.Margin = new Thickness(8, 0, 0, 0);
        Children.Add(new WrapPanel { Children = { _route, _off } });
        Children.Add(PageParts.Text(
            "Slow, and some websites block Tor. Don't log in anywhere while it is on, and use it only on networks that allow it.", 11.5, HubTheme.Faint));
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
    }

    Border Tile(TorCountry country)
    {
        Control badge = country.Code.Length > 0 ? new Flag(country.Code) : new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = Look.InkA(0x1A),
            Child = new TextBlock
            {
                Text = "⚡", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Look.Ink,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var words = new StackPanel
        {
            Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = country.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = country.Continent, FontSize = 11, Foreground = HubTheme.Dim, TextTrimming = TextTrimming.CharacterEllipsis },
            },
        };
        var row = new DockPanel { Children = { badge, words } };
        DockPanel.SetDock(badge, Dock.Left);
        var tile = new Border
        {
            Padding = new Thickness(10), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(HubTheme.Round(12)),
            Background = Look.InkA(0x10), BorderThickness = new Thickness(1.5), BorderBrush = HubTheme.Line,
            Cursor = new Cursor(StandardCursorType.Hand), Child = row,
        };
        ToolTip.SetTip(tile, country.Code.Length > 0 ? "Connect through " + country.Name : "No country forced: usually the quickest");
        tile.PointerReleased += async (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left || _tor.Session()?.Country == country) return;
            await _tor.Connect(country);
        };
        Anim.Springy(tile, 1.03, 0.96);
        return tile;
    }

    public void Stop() => _timer.Stop();

    void Refresh()
    {
        var session = _tor.Session();
        string status = _tor.Status();
        bool starting = session == null && (status.StartsWith("Connecting", StringComparison.Ordinal)
                                            || status.StartsWith("Pausing", StringComparison.Ordinal) || status.StartsWith("Downloading", StringComparison.Ordinal));
        _status.Text = session != null ? "● " + session.Country.Name + " · " + status : status;
        _status.Foreground = session != null ? HubTheme.Green : HubTheme.Dim;
        _status.IsVisible = _status.Text.Length > 0;
        var percent = Regex.Match(status, @"(\d{1,3}) %");
        _bar.IsVisible = starting;
        _bar.IsIndeterminate = starting && !percent.Success;
        if (percent.Success) _bar.Value = double.Parse(percent.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (country, tile) in _tiles)
            tile.BorderBrush = session?.Country == country ? HubTheme.Green : _tor.Wanted() == country ? HubTheme.Accent : HubTheme.Line;
        _route.IsVisible = session != null;
        _off.IsVisible = session != null || starting;
        _off.Content = session != null ? "Disconnect" : "Cancel";
    }
}
