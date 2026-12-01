using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace WinNotch;

// Own addition: the person-finding models are not inside the program (that made every update over 120 MB). They are
// release files on GitHub, fetched once when needed, checked against their SHA-256 and kept in the data folder.

public sealed record ModelInfo(string Name, string Title, long Size, string Sha256)
{
    public const string Repository = "navinscheuer-cpu/Holm-for-windows-better-version";

    public string Url => $"https://github.com/{Repository}/releases/download/models-1/{Name}";

    public static readonly ModelInfo Quick = new("yolox_tiny.onnx", "Quick model", 20_219_662, "427cc366d34e27ff7a03e2899b5e3671425c262ea2291f88bb942bc1cc70b0f7");
    public static readonly ModelInfo Precise = new("yolox_s.onnx", "Precise model", 35_858_002, "c5c2d13e59ae883e6af3b45daea64af4833a4951c92d116ec270d9ddbe998063");
}

public sealed class ModelStore
{
    readonly string _folder;
    readonly HttpClient _http;

    /// <param name="folder">Where the models are kept.</param>
    /// <param name="http">For tests; the program uses its own client.</param>
    public ModelStore(string folder, HttpClient? http = null)
    {
        _folder = folder;
        _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    public string PathOf(ModelInfo model) => Path.Combine(_folder, model.Name);

    /// <summary>Whether the model is there and is the file it should be (size first, then the checksum).</summary>
    public bool IsReady(ModelInfo model)
    {
        string path = PathOf(model);
        try { return File.Exists(path) && new FileInfo(path).Length == model.Size && Hash(path) == model.Sha256; }
        catch (IOException) { return false; }
    }

    static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>
    /// Downloads the model if it isn't there. The file is kept only if it is exactly the expected one; a wrong or cut
    /// off download is thrown away.
    /// </summary>
    /// <returns>Null if all went well, or what went wrong.</returns>
    public async Task<string?> EnsureAsync(ModelInfo model, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (IsReady(model)) return null;
        string path = PathOf(model), temp = path + ".part";
        try
        {
            Directory.CreateDirectory(_folder);
            using var response = await _http.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return $"The download failed ({(int)response.StatusCode}).";
            long total = response.Content.Headers.ContentLength ?? model.Size;
            if (total != model.Size) return "The file on GitHub isn't the expected one.";
            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var target = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, true))
            {
                var buffer = new byte[64 * 1024];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    done += read;
                    if (done > model.Size) { return "The file on GitHub is bigger than expected."; }
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    progress?.Report((double)done / model.Size);
                }
            }
            if (new FileInfo(temp).Length != model.Size || Hash(temp) != model.Sha256) return "The checksum is wrong: the download was thrown away.";
            File.Move(temp, path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return ex is OperationCanceledException ? "Cancelled." : "No connection, or the file couldn't be saved.";
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
        }
    }
}
