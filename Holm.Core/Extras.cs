using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WinNotch;

// Own additions: links in texts, the translator and the quick launch list.

public static class TextLinks
{
    static readonly Regex Link = new(@"(?<![\w@/.])(https?://|www\.)[^\s<>""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The web links in a text, each once; only http and https ever come out.</summary>
    public static List<Uri> Find(string? text)
    {
        var links = new List<Uri>();
        foreach (Match match in Link.Matches(text ?? ""))
        {
            string value = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']');
            if (value.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) value = "https://" + value;
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
                && uri.Host.Contains('.') && !links.Contains(uri)) links.Add(uri);
        }
        return links;
    }
}

/// <summary>Translation by MyMemory (mymemory.translated.net): free, no account, the text goes to their server.</summary>
public static class Translator
{
    /// <summary>The most UTF-8 bytes the service takes at once.</summary>
    public const int MaxBytes = 500;

    public static readonly IReadOnlyList<(string Code, string Name)> Languages = new[]
    {
        ("Autodetect", "Auto"), ("de", "Deutsch"), ("en", "English"), ("fr", "Français"), ("it", "Italiano"), ("es", "Español"),
    };

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static Uri Address(string text, string from, string to)
        => new($"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={Uri.EscapeDataString(from + "|" + to)}");

    /// <summary>The translation in an answer of the service; null if it says it couldn't.</summary>
    public static string? Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("responseStatus", out var status) || status.ToString() != "200") return null;
            string? text = root.GetProperty("responseData").GetProperty("translatedText").GetString();
            return string.IsNullOrWhiteSpace(text) ? null : WebUtility.HtmlDecode(text);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <returns>The translation, or what went wrong.</returns>
    public static async Task<(string? Text, string? Error)> TranslateAsync(string text, string from, string to, CancellationToken ct = default)
    {
        text = text.Trim();
        if (text.Length == 0) return (null, "Nothing to translate");
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes) return (null, $"Too long: at most about {MaxBytes} characters");
        if (from == to) return (text, null);
        try
        {
            string json = await Http.GetStringAsync(Address(text, from, to), ct).ConfigureAwait(false);
            return Read(json) is { } done ? (done, null) : (null, "The service couldn't translate this (daily limit?)");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return (null, "Couldn't reach the translation service");
        }
    }
}

/// <summary>A button of your own: a program, file, folder or web page.</summary>
public sealed record QuickLaunch(string Name, string Target)
{
    public const int Max = 8;

    public static QuickLaunch? Make(string? name, string? target)
    {
        string where = (target ?? "").Trim().Trim('"');
        if (where.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) where = "https://" + where;
        string label = (name ?? "").Trim();
        return label.Length is > 0 and <= 30 && where.Length is > 0 and <= 500 ? new QuickLaunch(label, where) : null;
    }

    public static List<QuickLaunch> Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            return (JsonSerializer.Deserialize<List<QuickLaunch>>(File.ReadAllText(path)) ?? new()).Take(Max).ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public static void Save(string path, IReadOnlyList<QuickLaunch> list)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(list)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diag.Log("Couldn't save quick launch: " + ex.Message); }
    }
}
