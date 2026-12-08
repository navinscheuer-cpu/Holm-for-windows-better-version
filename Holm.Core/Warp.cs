using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace WinNotch;

// Own addition: the VPN switch. Holm has no VPN of its own; it drives Cloudflare's free WARP app through its command line
// tool. Signing up and accepting Cloudflare's terms happens in that app, by the person, never from here.

public enum WarpState { NotInstalled, NotSetUp, Off, Connecting, On, Unknown }

/// <summary>How the internet sees this computer, as Cloudflare's own check page tells it.</summary>
public sealed record WarpTrace(string Address, string Country, string Center, bool ThroughWarp);

public static class Warp
{
    public const string TraceUrl = "https://www.cloudflare.com/cdn-cgi/trace";

    /// <summary>Reads the "name=value" lines of the check page; null if there is no address in them.</summary>
    public static WarpTrace? ReadTrace(string text)
    {
        var values = new System.Collections.Generic.Dictionary<string, string>();
        foreach (string line in text.Split('\n'))
            if (line.IndexOf('=') is var at and > 0) values[line[..at]] = line[(at + 1)..].Trim();
        string Get(string name) => values.TryGetValue(name, out var value) ? value : "";
        return Get("ip").Length == 0 ? null : new WarpTrace(Get("ip"), Get("loc"), Get("colo"), Get("warp") is "on" or "plus");
    }

    public static async Task<WarpTrace?> TraceAsync(int? proxyPort = null)
    {
        try
        {
            // A new client each time: a kept connection would still go the way it went before switching.
            using var handler = new System.Net.Http.SocketsHttpHandler();
            if (proxyPort is { } port) handler.Proxy = new System.Net.WebProxy("http://127.0.0.1:" + port);
            using var http = new System.Net.Http.HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 16 * 1024 };
            return ReadTrace(await http.GetStringAsync(TraceUrl).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException) { return null; }
    }

    public const string Download = "https://one.one.one.one/";

    /// <summary>The command line tool, or null if WARP isn't installed.</summary>
    public static string? Find()
    {
        string[] places = OperatingSystem.IsWindows()
            ? new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Cloudflare", "Cloudflare WARP", "warp-cli.exe") }
            : new[] { "/usr/bin/warp-cli", "/usr/local/bin/warp-cli" };
        return Array.Find(places, File.Exists);
    }

    /// <summary>What the answer of "warp-cli status" means.</summary>
    public static WarpState Read(string output)
    {
        bool Has(string word) => output.Contains(word, StringComparison.OrdinalIgnoreCase);
        if (Has("Registration Missing") || Has("registration new") || Has("Terms of Service")) return WarpState.NotSetUp;
        // "Disconnected" contains "connected", so the order matters.
        if (Has("Disconnected")) return WarpState.Off;
        if (Has("Connecting")) return WarpState.Connecting;
        if (Has("Connected")) return WarpState.On;
        return WarpState.Unknown;
    }

    public static async Task<WarpState> StateAsync()
        => Find() is { } tool ? Read(await RunAsync(tool, "status").ConfigureAwait(false)) : WarpState.NotInstalled;

    public static async Task SetAsync(bool on)
    {
        if (Find() is { } tool) await RunAsync(tool, on ? "connect" : "disconnect").ConfigureAwait(false);
    }

    static async Task<string> RunAsync(string tool, string command)
    {
        try
        {
            var start = new ProcessStartInfo(tool, command) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(start);
            if (process == null) return "";
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            try { return await output.ConfigureAwait(false) + await errors.ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                process.Kill();
                return "";
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            Diag.Log("WARP: " + ex.Message);
            return "";
        }
    }
}
