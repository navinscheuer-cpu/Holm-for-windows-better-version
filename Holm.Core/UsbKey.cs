using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace WinNotch;

// Own addition: any USB stick can become a "Holm key". Holm writes a small file with a random number on it. What then
// happens is chosen and kept on the PC only: nothing on the stick is ever run, and a stick can't tell Holm what to do.

public sealed class UsbKeySettings
{
    public string Id { get; set; } = "";
    public bool Greet { get; set; } = true;
    public bool PlayMusic { get; set; }
    public bool LockWhenPulled { get; set; }
    /// <summary>A folder, program or website to open, or empty.</summary>
    public string Open { get; set; } = "";
}

public static class UsbKey
{
    public const string FileName = "holm-key.txt";

    /// <summary>Makes the drive at <paramref name="root"/> the key. Returns its new number, or null if it can't be written.</summary>
    public static string? Write(string root)
    {
        string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        try
        {
            File.WriteAllText(Path.Combine(root, FileName), "Holm key\n" + id + "\n");
            return id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static bool Matches(string root, string id)
    {
        if (id.Length == 0) return false;
        try
        {
            var file = new FileInfo(Path.Combine(root, FileName));
            return file.Exists && file.Length < 200 && File.ReadAllLines(file.FullName).Contains(id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static UsbKeySettings Load(string path)
    {
        try { if (File.Exists(path)) return JsonSerializer.Deserialize<UsbKeySettings>(File.ReadAllText(path)) ?? new(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { Diag.Log("USB key settings: " + ex.Message); }
        return new();
    }

    public static void Save(string path, UsbKeySettings settings)
    {
        if (AppSettings.ReadOnly) return;
        try { SecurityGuards.WritePrivateFile(path, JsonSerializer.Serialize(settings)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diag.Log("Couldn't save the USB key: " + ex.Message); }
    }
}
