using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WinNotch;

// Own addition: a calendar for each Holm account, kept on this PC only.

public sealed record CalendarEntry(string Id, DateOnly Day, TimeOnly? Time, string Title);

public sealed class CalendarBook
{
    public const int MaxEntries = 2000, MaxTitle = 80;
    readonly string? _path;
    readonly List<CalendarEntry> _entries = new();

    /// <summary>The file for an account (by a hash of its address), or for nobody signed in.</summary>
    public static string FileFor(string folder, string? email)
    {
        string who = string.IsNullOrWhiteSpace(email) ? ""
            : "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant())))[..16].ToLowerInvariant();
        return Path.Combine(folder, $"calendar{who}.json");
    }

    public CalendarBook(string? path)
    {
        _path = path;
        if (path == null || !File.Exists(path)) return;
        try { _entries.AddRange(JsonSerializer.Deserialize<List<CalendarEntry>>(File.ReadAllText(path)) ?? new()); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Diag.Log("Calendar unreadable: " + ex.Message);
            // Keep the unreadable file: saving over it would lose what was in it.
            _path = null;
        }
    }

    public IReadOnlyList<CalendarEntry> On(DateOnly day) => _entries.Where(e => e.Day == day).OrderBy(e => e.Time ?? TimeOnly.MinValue).ToList();

    public IReadOnlyList<CalendarEntry> From(DateOnly day, int count)
        => _entries.Where(e => e.Day >= day).OrderBy(e => e.Day).ThenBy(e => e.Time ?? TimeOnly.MinValue).Take(count).ToList();

    /// <summary>Adds an entry; the time is optional ("14:30" or "9.15"). Null if the title or time doesn't work.</summary>
    public CalendarEntry? Add(DateOnly day, string? time, string? title)
    {
        string name = (title ?? "").Trim();
        if (name.Length is 0 or > MaxTitle || _entries.Count >= MaxEntries) return null;
        TimeOnly? at = null;
        if (!string.IsNullOrWhiteSpace(time))
        {
            if (!TimeOnly.TryParseExact(time.Trim().Replace('.', ':'), "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return null;
            at = parsed;
        }
        var entry = new CalendarEntry(Guid.NewGuid().ToString("N"), day, at, name);
        _entries.Add(entry);
        Save();
        return entry;
    }

    public void Remove(string id)
    {
        if (_entries.RemoveAll(e => e.Id == id) > 0) Save();
    }

    void Save()
    {
        if (_path == null || AppSettings.ReadOnly) return;
        try { SecurityGuards.WritePrivateFile(_path, JsonSerializer.Serialize(_entries)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diag.Log("Couldn't save the calendar: " + ex.Message); }
    }
}
