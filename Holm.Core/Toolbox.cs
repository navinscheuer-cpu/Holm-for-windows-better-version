using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WinNotch;

// Own additions: small tools that run on this PC only (nothing is sent anywhere).

/// <summary>Encrypts a text with a password. The result is a line of text you can paste anywhere.</summary>
public static class Secrets
{
    const string Prefix = "hv1.";
    const int Iterations = 600_000, SaltSize = 16, NonceSize = 12, TagSize = 16;

    public static string Seal(string text, string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize), nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] plain = Encoding.UTF8.GetBytes(text), cipher = new byte[plain.Length], tag = new byte[TagSize];
        using (var aes = new AesGcm(Key(password, salt), TagSize)) aes.Encrypt(nonce, plain, cipher, tag, salt);
        CryptographicOperations.ZeroMemory(plain);
        return Prefix + Convert.ToBase64String(salt.Concat(nonce).Concat(tag).Concat(cipher).ToArray()).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    /// <summary>The text, or null if the password is wrong or the text isn't one of ours or was changed.</summary>
    public static string? Open(string sealedText, string password)
    {
        try
        {
            string t = sealedText.Trim();
            if (!t.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            string b = t[Prefix.Length..].Replace('-', '+').Replace('_', '/');
            byte[] all = Convert.FromBase64String(b.PadRight(b.Length + (4 - b.Length % 4) % 4, '='));
            if (all.Length < SaltSize + NonceSize + TagSize) return null;
            var salt = all[..SaltSize]; var nonce = all[SaltSize..(SaltSize + NonceSize)];
            var tag = all[(SaltSize + NonceSize)..(SaltSize + NonceSize + TagSize)]; var cipher = all[(SaltSize + NonceSize + TagSize)..];
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(Key(password, salt), TagSize)) aes.Decrypt(nonce, cipher, tag, plain, salt);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException) { return null; }
    }

    static byte[] Key(string password, byte[] salt) => Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
}

public static class PasswordMaker
{
    const string Lower = "abcdefghijkmnopqrstuvwxyz", Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", Digits = "23456789", Symbols = "!@#$%&*?-_+=";

    /// <summary>A random password; every kind of character asked for is in it. Look-alikes (0 O 1 l I) are left out.</summary>
    public static string Make(int length, bool symbols)
    {
        length = Math.Clamp(length, 8, 64);
        var sets = new List<string> { Lower, Upper, Digits };
        if (symbols) sets.Add(Symbols);
        string all = string.Concat(sets);
        var chars = sets.Select(s => s[RandomNumberGenerator.GetInt32(s.Length)]).ToList();
        while (chars.Count < length) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        for (int i = chars.Count - 1; i > 0; i--) // shuffle, so the required ones aren't always first
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }

    /// <summary>Rough strength in bits for a password made of the character kinds it uses.</summary>
    public static double Bits(string password)
    {
        int pool = (password.Any(char.IsLower) ? 26 : 0) + (password.Any(char.IsUpper) ? 26 : 0) + (password.Any(char.IsDigit) ? 10 : 0)
                   + (password.Any(c => !char.IsLetterOrDigit(c)) ? 24 : 0);
        return pool == 0 ? 0 : password.Length * Math.Log2(pool);
    }
}

public static class Units
{
    public static readonly IReadOnlyDictionary<string, string[]> Kinds = new Dictionary<string, string[]>
    {
        ["Length"] = new[] { "mm", "cm", "m", "km", "in", "ft", "yd", "mi" },
        ["Weight"] = new[] { "g", "kg", "oz", "lb" },
        ["Volume"] = new[] { "ml", "l", "fl oz", "gal" },
        ["Temperature"] = new[] { "°C", "°F", "K" },
    };

    static readonly Dictionary<string, double> ToBase = new()
    {
        ["mm"] = 0.001, ["cm"] = 0.01, ["m"] = 1, ["km"] = 1000, ["in"] = 0.0254, ["ft"] = 0.3048, ["yd"] = 0.9144, ["mi"] = 1609.344,
        ["g"] = 1, ["kg"] = 1000, ["oz"] = 28.349523125, ["lb"] = 453.59237,
        ["ml"] = 1, ["l"] = 1000, ["fl oz"] = 29.5735295625, ["gal"] = 3785.411784,
    };

    public static double? Convert(double value, string from, string to)
    {
        if (from == to) return value;
        if (from is "°C" or "°F" or "K" && to is "°C" or "°F" or "K")
        {
            double c = from switch { "°F" => (value - 32) * 5 / 9, "K" => value - 273.15, _ => value };
            return to switch { "°F" => c * 9 / 5 + 32, "K" => c + 273.15, _ => c };
        }
        return ToBase.TryGetValue(from, out double a) && ToBase.TryGetValue(to, out double b) && Kinds.Values.Any(k => k.Contains(from) && k.Contains(to))
            ? value * a / b : null;
    }

    public static string Format(double value) => value.ToString("0.######", CultureInfo.CurrentCulture);
}

/// <summary>Checksums of a file, to compare with what a download page says.</summary>
public static class FileSum
{
    public static async System.Threading.Tasks.Task<string> Sha256Async(string path)
    {
        await using var stream = System.IO.File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
    }
}

/// <summary>Grades: an average with weights, and the grade you still need. Swiss scale 1 to 6, pass at 4.</summary>
public static class Grades
{
    /// <summary>The weighted average of "grade weight" pairs; null if there is nothing valid.</summary>
    public static double? Average(IEnumerable<(double Grade, double Weight)> marks)
    {
        var list = marks.Where(m => m.Grade is >= 1 and <= 6 && m.Weight > 0).ToList();
        return list.Count == 0 ? null : list.Sum(m => m.Grade * m.Weight) / list.Sum(m => m.Weight);
    }

    /// <summary>The grade the next test (with <paramref name="weight"/>) has to be to reach <paramref name="target"/>; null if it can't be reached.</summary>
    public static double? Needed(IEnumerable<(double Grade, double Weight)> marks, double weight, double target)
    {
        var list = marks.Where(m => m.Grade is >= 1 and <= 6 && m.Weight > 0).ToList();
        if (weight <= 0 || target is < 1 or > 6) return null;
        double need = (target * (list.Sum(m => m.Weight) + weight) - list.Sum(m => m.Grade * m.Weight)) / weight;
        return need > 6.0001 ? null : Math.Max(1, need);
    }

    /// <summary>The grade on the Swiss scale for points: 5 x points / maximum + 1, rounded to a half or a tenth.</summary>
    public static double FromPoints(double points, double maximum, bool half = false)
    {
        double grade = Math.Clamp(5 * points / Math.Max(maximum, 0.0001) + 1, 1, 6);
        return half ? Math.Round(grade * 2, MidpointRounding.AwayFromZero) / 2 : Math.Round(grade, 1, MidpointRounding.AwayFromZero);
    }
}

public static class DateMath
{
    /// <summary>"in 12 days", "today", "3 days ago".</summary>
    public static string Relative(DateOnly day, DateOnly today)
    {
        int d = day.DayNumber - today.DayNumber;
        return d == 0 ? "today" : d == 1 ? "tomorrow" : d == -1 ? "yesterday" : d > 0 ? $"in {d} days" : $"{-d} days ago";
    }

    /// <summary>Whole weeks and days between two days, and how many are working days (Monday to Friday), the end day not counted.</summary>
    public static (int Days, int Weeks, int Leftover, int Working) Between(DateOnly from, DateOnly to)
    {
        if (to < from) (from, to) = (to, from);
        int days = to.DayNumber - from.DayNumber, working = 0;
        for (var day = from; day < to; day = day.AddDays(1)) if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) working++;
        return (days, days / 7, days % 7, working);
    }
}

public static class Picker
{
    /// <summary>The lines of a text, trimmed, without empty ones or repeats.</summary>
    public static List<string> Lines(string? text)
        => (text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();

    public static T Pick<T>(IReadOnlyList<T> items) => items[RandomNumberGenerator.GetInt32(items.Count)];

    /// <summary>The names shuffled and dealt into the given number of groups, as even as possible.</summary>
    public static List<List<string>> Teams(IReadOnlyList<string> names, int groups)
    {
        groups = Math.Clamp(groups, 1, Math.Max(1, names.Count));
        var shuffled = names.ToList();
        for (int i = shuffled.Count - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
        }
        var result = Enumerable.Range(0, groups).Select(_ => new List<string>()).ToList();
        for (int i = 0; i < shuffled.Count; i++) result[i % groups].Add(shuffled[i]);
        return result;
    }
}

public static class TextTools
{
    public static string Stats(string text)
    {
        int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        int lines = text.Length == 0 ? 0 : text.Replace("\r\n", "\n").Split('\n').Length;
        return $"{text.Length} characters \u00b7 {words} words \u00b7 {lines} lines \u00b7 about {Math.Max(words > 0 ? 1 : 0, (int)Math.Round(words / 200.0))} min to read";
    }

    public static string SortLines(string text) => string.Join("\n", text.Replace("\r\n", "\n").Split('\n').Order(StringComparer.CurrentCultureIgnoreCase));
    public static string UniqueLines(string text) => string.Join("\n", text.Replace("\r\n", "\n").Split('\n').Distinct());
    public static string Title(string text) => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(text.ToLower(System.Globalization.CultureInfo.CurrentCulture));

    public static string Percent(double part, double whole) => whole == 0 ? "" : (part / whole * 100).ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + " %";
}
