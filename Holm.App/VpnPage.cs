using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using WinNotch;

namespace Holm.App;

/// <summary>Switches Cloudflare WARP on and off and says whether it is on.</summary>
internal sealed class VpnPage : HubView
{
    readonly TextBlock _state = PageParts.Text("Looking…", 20);
    readonly TextBlock _hint = PageParts.Text("", 12, HubTheme.Dim);
    readonly Button _switch = HubTheme.Action("Switch on", primary: true);
    readonly Button _get = HubTheme.Action("Get Cloudflare WARP", primary: true);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly TextBlock _address = PageParts.Text("…", 15), _country = PageParts.Text("…", 15), _center = PageParts.Text("…", 15), _through = PageParts.Text("…", 15);
    readonly Action<bool> _switched;
    WarpState _now = WarpState.Unknown;
    WarpState? _traced;
    DateTime _tracedAt;
    int? _tracedPort;
    bool _busy;
    readonly TorLocations? _locations;
    readonly TorControls _tor;

    static Control Fact(string name, TextBlock value) => new StackPanel
    {
        Spacing = 2, Margin = new Avalonia.Thickness(0, 4, 28, 4), MinWidth = 130,
        Children = { PageParts.Text(name, 11.5, HubTheme.Dim), value },
    };

    public VpnPage(Action<string> open, Action<bool> switched, TorControls tor, Action speedTest)
    {
        (_switched, _tor) = (switched, tor);
        _switch.IsVisible = _get.IsVisible = false;
        _get.Click += (_, _) => open(Warp.Download);
        _switch.Click += async (_, _) =>
        {
            _switch.IsEnabled = false;
            bool on = _now is not (WarpState.On or WarpState.Connecting);
            // Two ways out at once get in each other's way: a chosen location ends first.
            if (on) tor.Disconnect();
            await Warp.SetAsync(on);
            // Connecting takes a moment: wait for it before saying how it went.
            for (int i = 0; i < 10; i++)
            {
                await Task.Delay(500);
                await RefreshAsync();
                if (_now == (on ? WarpState.On : WarpState.Off)) { _switched(on); break; }
            }
            _switch.IsEnabled = true;
        };
        var column = new StackPanel();
        // On top: what is going on, with the one big switch beside it.
        var words = new StackPanel { Spacing = 4, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Children = { _state, _hint } };
        var buttons = new StackPanel { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Avalonia.Thickness(14, 0, 0, 0), Children = { _switch, _get } };
        foreach (var button in new[] { _switch, _get })
        {
            button.MinHeight = 44;
            button.MinWidth = 130;
            button.FontSize = 14;
            button.CornerRadius = new Avalonia.CornerRadius(22);
            button.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        }
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 56 };
        Grid.SetColumn(buttons, 1);
        top.Children.Add(words);
        top.Children.Add(buttons);
        column.Children.Add(PageParts.Heading("VPN"));
        column.Children.Add(PageParts.Card(top));
        if (OperatingSystem.IsWindows())
        {
            _locations = new TorLocations(tor);
            column.Children.Add(PageParts.Heading("Location"));
            column.Children.Add(PageParts.Card(_locations));
        }
        column.Children.Add(PageParts.Heading("How the internet sees you"));
        var copy = HubTheme.Action("Copy IP");
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard || _address.Text is not { Length: > 3 } address) return;
            try { await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, address); copy.Content = "Copied"; }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { copy.Content = "Not copied"; }
        };
        var test = HubTheme.Action("Speed test");
        test.Margin = new Avalonia.Thickness(8, 0, 0, 0);
        test.Click += (_, _) => speedTest();
        column.Children.Add(PageParts.Card(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new Avalonia.Controls.Primitives.UniformGrid
                {
                    Columns = 2,
                    Children = { Fact("Your IP address", _address), Fact("Country", _country), Fact("Cloudflare location", _center), Fact("Through WARP", _through) },
                },
                new WrapPanel { Children = { copy, test } },
            },
        }));
        column.Children.Add(PageParts.Heading("Good to know"));
        column.Children.Add(PageParts.Card(PageParts.Text(
            "Holm uses the free WARP app from Cloudflare. It encrypts your connection, for example on public Wi-Fi. " +
            "WARP can't choose a country: for that, use a location. Neither makes you fully anonymous. The details under \"How the internet sees you\" come from cloudflare.com while this page is open. Follow the rules of the network you are on.", 12.5)));
        Child = HubTheme.Scroller(column);
        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
        _ = RefreshAsync();
        Anim.Cascade(column);
    }

    public override void Detach()
    {
        _timer.Stop();
        _locations?.Stop();
        StopGlow();
    }

    static DateTime? _since;
    System.Threading.CancellationTokenSource? _glow;

    void StopGlow()
    {
        _glow?.Cancel();
        _glow = null;
    }

    async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        _now = await Warp.StateAsync();
        _busy = false;
        (_state.Text, _hint.Text) = _now switch
        {
            WarpState.On => ("● VPN is on", "Your connection goes through Cloudflare WARP."),
            WarpState.Off => ("VPN is off", ""),
            WarpState.Connecting => ("Connecting…", ""),
            WarpState.NotSetUp => ("Not set up yet", "Open the Cloudflare WARP app once and accept its terms. Then come back."),
            WarpState.NotInstalled => ("WARP isn't installed", "Install the free app once, open it and accept its terms. Then this page can switch it."),
            _ => ("No answer from WARP", "Check that the Cloudflare WARP app is running."),
        };
        // A chosen location counts as on, too: the top says where you are.
        if (_tor.Session() is { } location && _now != WarpState.On)
            (_state.Text, _hint.Text) = ("● Location: " + location.Country.Name, "Browsers go through Tor. The VPN comes back if it was on before.");
        _state.Foreground = _now == WarpState.On || _tor.Session() != null ? HubTheme.Green : Look.Ink;
        // Counted from when this page or an earlier one first saw it on.
        if (_now == WarpState.On || _tor.Session() != null)
        {
            _since ??= DateTime.UtcNow;
            var length = DateTime.UtcNow - _since.Value;
            if (length >= TimeSpan.FromMinutes(1)) _hint.Text += $" On for at least {(int)length.TotalHours}:{length.Minutes:00} h.";
        }
        else _since = null;
        if (_now == WarpState.On && _glow == null) Anim.Breathe(_state, (_glow = new System.Threading.CancellationTokenSource()).Token);
        else if (_now != WarpState.On) StopGlow();
        _hint.IsVisible = _hint.Text.Length > 0;
        _get.IsVisible = _now == WarpState.NotInstalled;
        _switch.IsVisible = _now is WarpState.On or WarpState.Off or WarpState.Connecting;
        _switch.Content = _now is WarpState.On or WarpState.Connecting ? "Switch off" : "Switch on";
        await TraceAsync();
    }

    /// <summary>Asks again after a change, and otherwise once a minute.</summary>
    async Task TraceAsync()
    {
        int? port = _tor.Session()?.Port;
        if (_now == WarpState.Connecting || (_traced == _now && _tracedPort == port && DateTime.UtcNow - _tracedAt < TimeSpan.FromMinutes(1))) return;
        (_traced, _tracedPort, _tracedAt) = (_now, port, DateTime.UtcNow);
        var trace = await Warp.TraceAsync(port);
        _address.Text = trace?.Address ?? "No answer";
        // Cloudflare calls every Tor exit "T1": then the chosen country says more.
        _country.Text = trace == null ? "–" : trace.Country == "T1" ? (_tor.Session()?.Country.Name ?? "Hidden") + " (Tor)" : CountryName(trace.Country);
        _center.Text = trace?.Center ?? "–";
        _through.Text = trace == null ? "–" : trace.ThroughWarp ? "Yes" : "No";
        _through.Foreground = trace?.ThroughWarp == true ? HubTheme.Green : Look.Ink;
    }

    static string CountryName(string code)
    {
        try { return new System.Globalization.RegionInfo(code).EnglishName; }
        catch (ArgumentException) { return code; }
    }
}
