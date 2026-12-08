using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using WinNotch;
#if HOLM_WINDOWS
using System.Runtime.InteropServices;
using Microsoft.Win32;
#endif

namespace Holm.App;

/// <summary>
/// The chosen Tor location lives here, so it stays when the Holm window closes. While it runs, Windows' proxy points to
/// Tor; what was set before is written down first and put back when it ends, or at the next start after a crash.
/// </summary>
public sealed partial class NotchWindow
{
    TorSession? _tor;
    CancellationTokenSource? _torStarting;
    string _torStatus = "";
    TorCountry? _torWanted;

    static string TorFolder => Path.Combine(Diag.Folder, "tor");
    static string ProxyBackup => Path.Combine(TorFolder, "proxy-before.json");

    sealed record ProxyBefore(int Enable, string? Server, string? Override);

    async Task ConnectTorAsync(TorCountry country)
    {
        // A second click on the country that is on its way must not start it all over.
        if (_torWanted == country) return;
        // Already connected: only the exit changes, which takes seconds instead of a whole new start.
        if (_tor is { } running)
        {
            _torStatus = "Switching to " + country.Name + "…";
            if (await running.ChangeCountryAsync(country))
            {
                if (_tor != running) return;
                var answer = await running.MeasureAsync();
                if (_tor != running || running.Country != country) return;
                _torStatus = answer is { } a ? $"Connected. A page answers in {a.TotalSeconds:0.0} s." : "No answer from this country yet. Try New route or another one.";
                ShowPeek("", "Location: " + country.Name, "", null, seconds: 3);
                return;
            }
        }
        StopTor();
        var stop = _torStarting = new CancellationTokenSource();
        _torWanted = country;
        if (!TorSession.Installed(TorFolder))
        {
            _torStatus = "Downloading Tor (24 MB, once)…";
            if (await TorSession.InstallAsync(TorFolder, percent => _torStatus = $"Downloading Tor (once)… {percent} %", stop.Token) is { } failed)
            {
                if (!stop.IsCancellationRequested) (_torStatus, _torWanted) = (failed, null);
                return;
            }
        }
        // Two ways out at once get in each other's way: the VPN pauses, and comes back when the location ends or fails.
        if (await Warp.StateAsync() is WarpState.On or WarpState.Connecting)
        {
            _warpPaused = true;
            _torStatus = "Pausing the VPN…";
            await Warp.SetAsync(false);
        }
        if (stop.IsCancellationRequested) return;
        TorSession? session = null;
        string? problem = null;
        // A try that got part of the way is worth repeating by itself: Tor keeps what it already fetched.
        // One that reached nothing is not: this network doesn't let Tor through.
        for (int attempt = 1, furthest = 100; attempt <= 3 && session == null && furthest > 5; attempt++)
        {
            string again = attempt == 1 ? "" : $" (try {attempt} of 3)";
            furthest = 0;
            _torStatus = $"Connecting to {country.Name}…{again}";
            (session, problem) = await TorSession.StartAsync(TorFolder, country, percent =>
            {
                furthest = Math.Max(furthest, percent);
                if (!stop.IsCancellationRequested) _torStatus = $"Connecting to {country.Name}… {percent} %{again}";
            }, stop.Token);
            if (stop.IsCancellationRequested) { session?.Dispose(); return; }
        }
        _torWanted = null;
        if (session == null)
        {
            _torStatus = problem! + (_warpPaused ? " Your VPN is on again." : "");
            ResumeWarp();
            return;
        }
        if (!UseProxy(session.Port))
        {
            session.Dispose();
            ResumeWarp();
            _torStatus = "Windows' proxy setting couldn't be changed.";
            return;
        }
        _tor = session;
        _ = WatchTorAsync(session);
        session.Lost += () => Dispatcher.UIThread.Post(() =>
        {
            if (_tor != session) return;
            DisconnectTor();
            _torStatus = "Tor stopped. You are on your normal connection again.";
            ShowPeek("", "Location off: Tor stopped", "", null, seconds: 6);
        });
        ShowPeek("", "Location: " + country.Name, "", null, seconds: 3);
        _torStatus = "Looking for a quick route…";
        var time = await session.ImproveAsync();
        if (_tor == session)
            _torStatus = time is { } t ? $"Connected. A page answers in {t.TotalSeconds:0.0} s." : "Connected, but very slow. Try New route or another country.";
    }

    /// <summary>Looks every 45 seconds whether the route still answers; after two misses it builds a new one.</summary>
    async Task WatchTorAsync(TorSession session)
    {
        int missed = 0;
        while (_tor == session)
        {
            await Task.Delay(TimeSpan.FromSeconds(45));
            if (_tor != session) return;
            var country = session.Country;
            var time = await session.MeasureAsync();
            if (_tor != session || session.Country != country) continue;
            if (time is { } t)
            {
                missed = 0;
                _torStatus = $"Connected. A page answers in {t.TotalSeconds:0.0} s.";
            }
            else if (++missed >= 2)
            {
                missed = 0;
                _torStatus = "The route stopped answering. Building a new one…";
                await session.NewRouteAsync();
            }
        }
    }

    async Task NewTorRouteAsync()
    {
        if (_tor is not { } session) return;
        _torStatus = "Building a new route…";
        await session.NewRouteAsync();
        var time = await session.MeasureAsync();
        if (_tor == session)
            _torStatus = time is { } t ? $"New route. A page answers in {t.TotalSeconds:0.0} s." : "This route doesn't answer. Try again in ten seconds.";
    }

    bool _warpPaused;

    void ResumeWarp()
    {
        if (!_warpPaused) return;
        _warpPaused = false;
        _ = Warp.SetAsync(true);
    }

    void DisconnectTor()
    {
        StopTor();
        ResumeWarp();
    }

    void StopTor()
    {
        _torStarting?.Cancel();
        _torStarting = null;
        _torWanted = null;
        _tor?.Dispose();
        _tor = null;
        _torStatus = "";
        RestoreProxy();
    }

#if HOLM_WINDOWS
    const string InternetKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    static bool UseProxy(int port)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InternetKey, writable: true);
            if (key == null) return false;
            if (!File.Exists(ProxyBackup))
                SecurityGuards.WritePrivateFile(ProxyBackup, JsonSerializer.Serialize(new ProxyBefore(
                    key.GetValue("ProxyEnable") as int? ?? 0, key.GetValue("ProxyServer") as string, key.GetValue("ProxyOverride") as string)));
            key.SetValue("ProxyServer", "127.0.0.1:" + port, RegistryValueKind.String);
            key.SetValue("ProxyOverride", "<local>", RegistryValueKind.String);
            key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            ProxyChanged();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Diag.Log("Proxy: " + ex.Message);
            return false;
        }
    }

    /// <summary>Puts the proxy setting back as it was, if Holm changed it.</summary>
    static void RestoreProxy()
    {
        try
        {
            if (!File.Exists(ProxyBackup)) return;
            var before = JsonSerializer.Deserialize<ProxyBefore>(File.ReadAllText(ProxyBackup)) ?? new ProxyBefore(0, null, null);
            using var key = Registry.CurrentUser.OpenSubKey(InternetKey, writable: true);
            if (key == null) return;
            key.SetValue("ProxyEnable", before.Enable, RegistryValueKind.DWord);
            foreach (var (name, value) in new[] { ("ProxyServer", before.Server), ("ProxyOverride", before.Override) })
            {
                if (value == null) key.DeleteValue(name, throwOnMissingValue: false);
                else key.SetValue(name, value, RegistryValueKind.String);
            }
            File.Delete(ProxyBackup);
            ProxyChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException)
        {
            Diag.Log("Proxy not restored: " + ex.Message);
        }
    }

    [DllImport("wininet.dll")]
    static extern bool InternetSetOption(IntPtr handle, int option, IntPtr buffer, int length);

    static void ProxyChanged()
    {
        InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); // settings changed
        InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); // read them again
    }
#else
    static bool UseProxy(int port) => false;
    static void RestoreProxy() { }
#endif
}
