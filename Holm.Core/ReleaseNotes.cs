using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WinNotch;

// Own addition: what is new in a version (the notes of its GitHub release), and a "report a problem" link that has the
// version and Windows already filled in (and nothing about you).

public sealed record ReleaseNote(string Version, string Title, string Text, string Url);

public static class ReleaseNotes
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>The notes in GitHub's answer for a release; Markdown is made plain. Null if it isn't one.</summary>
    public static ReleaseNote? Read(string json, string version)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            string body = root.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString()! : "";
            string title = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "Holm " + version;
            string url = root.TryGetProperty("html_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString()! : "";
            if (!url.StartsWith("https://github.com/", StringComparison.Ordinal)) url = $"https://github.com/{ModelInfo.Repository}/releases";
            return new ReleaseNote(version, title.Length > 80 ? title[..80] : title, Plain(body), url);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Markdown for reading in a window: no marks, bullets as dots, at most a page.</summary>
    public static string Plain(string markdown)
    {
        var text = markdown.Replace("\r\n", "\n");
        text = Regex.Replace(text, @"!\[[^\]]*\]\([^)]*\)", "");                 // pictures
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1");               // links keep their words
        text = Regex.Replace(text, @"^#{1,6}\s*", "", RegexOptions.Multiline);     // headings
        text = Regex.Replace(text, @"^\s*[-*]\s+", "• ", RegexOptions.Multiline);
        text = text.Replace("**", "").Replace("__", "").Replace("`", "");
        text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
        return text.Length > 3000 ? text[..3000].TrimEnd() + "…" : text;
    }

    /// <summary>The notes of a version from GitHub, or null if they aren't there or there is no connection.</summary>
    public static async Task<ReleaseNote?> FetchAsync(string version, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{ModelInfo.Repository}/releases/tags/v{version}");
            request.Headers.UserAgent.ParseAdd("Holm-Updater/1.0");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            return Read(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), version);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return null; }
    }

    /// <summary>
    /// A link that opens a new GitHub issue with the version and Windows version filled in. Nothing else about you or the
    /// PC goes into it; the text can be changed before it is sent.
    /// </summary>
    public static string ReportLink(string version, string windows)
    {
        string body = $"**What happened?**\n\n\n**What did you expect?**\n\n\n---\nHolm {version}, {windows}";
        return $"https://github.com/{ModelInfo.Repository}/issues/new?title={Uri.EscapeDataString("Problem: ")}&body={Uri.EscapeDataString(body)}";
    }
}
