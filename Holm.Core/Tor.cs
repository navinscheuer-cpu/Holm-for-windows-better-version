using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WinNotch;

// Own addition: choosing a location through the Tor network. Holm downloads the Tor Project's own program once, checks it
// against the size and SHA-256 written here (taken from a copy whose signature was verified), and runs it with an exit in
// the chosen country. Only programs that use the computer's proxy go this way. A network that blocks Tor stays blocking:
// Holm uses no bridges to get around that.

public sealed record TorCountry(string Code, string Name, string Continent);

public sealed class TorSession : IDisposable
{
    public const string Version = "16.0.3";
    const string File_ = "tor-expert-bundle-windows-x86_64-" + Version + ".tar.gz";
    const long Size = 23_806_019;
    const string Sha256 = "b70cabe2b93b5b1fd144466e42afaabe7a1a470228912657b3b5776e9cb7a9f1";
    static readonly string[] Sources =
    {
        "https://dist.torproject.org/torbrowser/" + Version + "/" + File_,
        "https://archive.torproject.org/tor-package-archive/torbrowser/" + Version + "/" + File_,
    };

    public static readonly IReadOnlyList<TorCountry> Countries = new TorCountry[]
    {
        new("nl", "Netherlands", "Europe"), new("us", "United States", "North America"), new("cl", "Chile", "South America"),
        new("za", "South Africa", "Africa"), new("sg", "Singapore", "Asia"), new("au", "Australia", "Oceania"),
    };

    /// <summary>No country forced: Tor picks among all its exits, which is the quickest and most reliable way.</summary>
    public static readonly TorCountry Fastest = new("", "Fastest", "Any country");

    readonly Process _process;
    readonly string _cookie;
    readonly int _control;
    volatile int _percent;
    bool _disposed;

    /// <summary>The local port programs send their traffic to.</summary>
    public int Port { get; }
    public TorCountry Country { get; private set; }
    /// <summary>Tor ended by itself (not because it was asked to).</summary>
    public event Action? Lost;

    TorSession(Process process, TorCountry country, int port, int control, string cookie)
        => (_process, Country, Port, _control, _cookie) = (process, country, port, control, cookie);

    static string Program(string folder) => Path.Combine(folder, Version, "tor", "tor.exe");

    public static bool Installed(string folder) => System.IO.File.Exists(Program(folder));

    /// <summary>How far Tor is with connecting, from a line of its log; null for other lines.</summary>
    public static int? Progress(string line)
        => Regex.Match(line, @"Bootstrapped (\d{1,3})%") is { Success: true } m ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>Downloads Tor into <paramref name="folder"/>. Returns why not, or null.</summary>
    public static async Task<string?> InstallAsync(string folder, Action<int> progress, CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        string archive = Path.Combine(folder, File_);
        try
        {
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            using var got = new MemoryStream();
            byte[]? data = null;
            // A shaky connection often breaks a try off: the next one goes on where it stopped.
            for (int attempt = 0; attempt < 4 * Sources.Length && data == null; attempt++)
            {
                try
                {
                    using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    quiet.CancelAfter(TimeSpan.FromSeconds(30));
                    using var ask = new HttpRequestMessage(HttpMethod.Get, Sources[attempt % Sources.Length]);
                    if (got.Length > 0) ask.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(got.Length, null);
                    using var answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, quiet.Token).ConfigureAwait(false);
                    answer.EnsureSuccessStatusCode();
                    // The whole file again instead of the rest: start over.
                    if (answer.StatusCode != HttpStatusCode.PartialContent || answer.Content.Headers.ContentRange?.From != got.Length) got.SetLength(0);
                    got.Position = got.Length;
                    using var from = await answer.Content.ReadAsStreamAsync(quiet.Token).ConfigureAwait(false);
                    var piece = new byte[64 * 1024];
                    int read;
                    while (got.Length <= Size && (read = await from.ReadAsync(piece, quiet.Token).ConfigureAwait(false)) > 0)
                    {
                        got.Write(piece, 0, read);
                        progress((int)Math.Min(100, got.Length * 100 / Size));
                        quiet.CancelAfter(TimeSpan.FromSeconds(30));
                    }
                    if (got.Length >= Size) data = got.ToArray();
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !stop.IsCancellationRequested))
                {
                    Diag.Log("Tor download: " + ex.Message);
                    await Task.Delay(TimeSpan.FromSeconds(2), stop).ConfigureAwait(false);
                }
            }
            if (data == null) return "Tor couldn't be downloaded. This network may block it.";
            if (data.Length != Size || !Convert.ToHexString(SHA256.HashData(data)).Equals(Sha256, StringComparison.OrdinalIgnoreCase))
                return "The download isn't the expected file, so Holm won't use it.";
            await System.IO.File.WriteAllBytesAsync(archive, data, stop).ConfigureAwait(false);
            Unpack(archive, Path.Combine(folder, Version));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            Diag.Log("Tor install: " + ex.Message);
            return "Tor couldn't be installed.";
        }
        finally
        {
            try { System.IO.File.Delete(archive); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // Only the three files Holm needs, under names fixed here.
    static void Unpack(string archive, string into)
    {
        var wanted = new[] { "tor/tor.exe", "data/geoip", "data/geoip6" };
        using var tar = new TarReader(new GZipStream(System.IO.File.OpenRead(archive), CompressionMode.Decompress));
        while (tar.GetNextEntry() is { } entry)
        {
            string name = entry.Name.StartsWith("./", StringComparison.Ordinal) ? entry.Name[2..] : entry.Name;
            if (Array.IndexOf(wanted, name) < 0) continue;
            string target = Path.Combine(into, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>Starts Tor and waits until it is connected; null with the reason if it doesn't get there.</summary>
    public static async Task<(TorSession? Session, string? Problem)> StartAsync(string folder, TorCountry country, Action<int> progress, CancellationToken stop)
    {
        int port = FreePort(), control = FreePort();
        string state = Path.Combine(folder, "state");
        string cookie = Path.Combine(state, "control_auth_cookie");
        Process process;
        try
        {
            Directory.CreateDirectory(state);
            var start = new ProcessStartInfo(Program(folder)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (string part in new[]
                     {
                         "-f", "none", "--ignore-missing-torrc", "--DataDirectory", state,
                         "--GeoIPFile", Path.Combine(folder, Version, "data", "geoip"), "--GeoIPv6File", Path.Combine(folder, Version, "data", "geoip6"),
                         "--SocksPort", "0", "--HTTPTunnelPort", "127.0.0.1:" + port,
                         "--ControlPort", "127.0.0.1:" + control, "--CookieAuthentication", "1",

                         // Tor ends when Holm does, even if Holm crashes.
                         "--__OwningControllerProcess", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                         "--Log", "notice stdout",
                     })
                start.ArgumentList.Add(part);
            if (country.Code.Length > 0)
                foreach (string part in new[] { "--ExitNodes", "{" + country.Code + "}", "--StrictNodes", "1" }) start.ArgumentList.Add(part);
            process = Process.Start(start) ?? throw new InvalidOperationException("not started");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Diag.Log("Tor: " + ex.Message);
            return (null, "Tor couldn't be started.");
        }

        var session = new TorSession(process, country, port, control, cookie);
        process.OutputDataReceived += (_, e) => { if (e.Data != null && Progress(e.Data) is { } p) session._percent = p; };
        process.BeginOutputReadLine();
        // As long as it gets further it may take its time (up to four minutes); it gives up only after 45 seconds standing still.
        int reached = 0, still = 0;
        for (int i = 0; i < 480 && still < 90 && !process.HasExited && !stop.IsCancellationRequested; i++)
        {
            if (session._percent > reached) (reached, still) = (session._percent, 0);
            else still++;
            progress(session._percent);
            if (session._percent >= 100)
            {
                process.EnableRaisingEvents = true;
                process.Exited += (_, _) => { if (!session._disposed) session.Lost?.Invoke(); };
                return (session, null);
            }
            // No server reached after 10 seconds: the network doesn't let Tor through, waiting longer won't help.
            if (i >= 20 && session._percent <= 5) break;
            await Task.Delay(500).ConfigureAwait(false);
        }
        session.Dispose();
        return (null, stop.IsCancellationRequested ? "Cancelled." : "No connection. This network may block Tor, or there is no server in that country right now.");
    }

    /// <summary>How long a page takes to answer through Tor, or null if it doesn't.</summary>
    public async Task<TimeSpan?> MeasureAsync()
    {
        try
        {
            using var handler = new SocketsHttpHandler { Proxy = new WebProxy("http://127.0.0.1:" + Port), UseProxy = true };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 16 * 1024 };
            var watch = Stopwatch.StartNew();
            await http.GetStringAsync(Warp.TraceUrl).ConfigureAwait(false);
            return watch.Elapsed;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return null; }
    }

    /// <summary>Asks Tor for new routes (Tor allows this about every ten seconds).</summary>
    public Task NewRouteAsync() => TellAsync("SIGNAL NEWNYM");

    /// <summary>Moves the exit to another country while Tor keeps running. False if Tor didn't take it.</summary>
    public async Task<bool> ChangeCountryAsync(TorCountry country)
    {
        string[] exits = country.Code.Length > 0
            ? new[] { "SETCONF ExitNodes={" + country.Code + "} StrictNodes=1" }
            : new[] { "RESETCONF ExitNodes StrictNodes" };
        if (!await TellAsync(exits[0], "SIGNAL NEWNYM").ConfigureAwait(false)) return false;
        Country = country;
        return true;
    }

    // Commands to Tor's control port, which only this computer can reach and which asks for the key in Tor's folder.
    async Task<bool> TellAsync(params string[] commands)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, _control).ConfigureAwait(false);
            var stream = client.GetStream();
            string key = Convert.ToHexString(await System.IO.File.ReadAllBytesAsync(_cookie).ConfigureAwait(false));
            var words = Encoding.ASCII.GetBytes("AUTHENTICATE " + key + "\r\n" + string.Join("\r\n", commands) + "\r\nQUIT\r\n");
            await stream.WriteAsync(words).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.ASCII);
            string reply = await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            // One "250" line for the key and one for each command.
            return Regex.Matches(reply, "^250 OK", RegexOptions.Multiline).Count >= commands.Length + 1;
        }
        catch (Exception ex) when (ex is IOException or SocketException or UnauthorizedAccessException or TimeoutException)
        {
            Diag.Log("Tor control: " + ex.Message);
            return false;
        }
    }

    /// <summary>Tries up to two more routes while the answer is slow, and returns the last time measured.</summary>
    public async Task<TimeSpan?> ImproveAsync()
    {
        var time = await MeasureAsync().ConfigureAwait(false);
        for (int i = 0; i < 2 && (time == null || time > TimeSpan.FromSeconds(2.5)); i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            await NewRouteAsync().ConfigureAwait(false);
            time = await MeasureAsync().ConfigureAwait(false);
        }
        return time;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { if (!_process.HasExited) _process.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        _process.Dispose();
    }
}
