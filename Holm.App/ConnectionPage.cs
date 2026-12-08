using System;
using Avalonia;
using Avalonia.Controls;

namespace Holm.App;

/// <summary>Wi-Fi, speed test and VPN in one place: two tabs over <see cref="VpnPage"/> and <see cref="NetworkPage"/>.</summary>
internal sealed class ConnectionPage : HubView
{
    /// <summary>Which tab opens: the one used last, or the one asked for.</summary>
    public static bool SpeedWanted;

    readonly Func<Action, VpnPage> _vpn;
    readonly Func<NetworkPage> _network;
    readonly Border _body = new();
    readonly Button _first = HubTheme.Action("VPN & location"), _second = HubTheme.Action("Speed test & Wi-Fi");
    HubView? _shown;

    public ConnectionPage(Func<Action, VpnPage> vpn, Func<NetworkPage> network)
    {
        (_vpn, _network) = (vpn, network);
        _second.Margin = new Thickness(8, 0, 0, 0);
        _first.Click += (_, _) => Show(false);
        _second.Click += (_, _) => Show(true);
        var tabs = new WrapPanel { Margin = new Thickness(0, 0, 0, 10), Children = { _first, _second } };
        DockPanel.SetDock(tabs, Dock.Top);
        Child = new DockPanel { Children = { tabs, _body } };
        Show(SpeedWanted);
    }

    void Show(bool speed)
    {
        SpeedWanted = speed;
        _shown?.Detach();
        _shown = speed ? _network() : _vpn(() => Show(true));
        _body.Child = _shown;
        Mark(_first, !speed);
        Mark(_second, speed);
        Anim.In(_shown, 0, 18, 320);
    }

    static void Mark(Button tab, bool on)
    {
        tab.Background = on ? HubTheme.Accent : Look.InkA(0x14);
        tab.Foreground = on ? HubTheme.OnAccent : Look.Ink;
        tab.Resources["ButtonForegroundPointerOver"] = tab.Foreground;
        tab.Resources["ButtonForegroundPressed"] = tab.Foreground;
    }

    public override void Detach() => _shown?.Detach();
}
