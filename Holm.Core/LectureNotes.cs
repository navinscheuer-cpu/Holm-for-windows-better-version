using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WinNotch;

// Own addition: turns what was heard in a lesson into notes: the important sentences, a summary made of the most central
// sentences, and dates that could go into the calendar. All of it is worked out on this PC, by rules.

public sealed record Highlight(string Kind, string Sentence);

public sealed record DateHint(DateOnly Day, TimeOnly? Time, string Title, string Sentence);

public static class LectureNotes
{
    static readonly (string Kind, string Pattern)[] Marks =
    {
        ("Exam", @"\b(pr(ü|ue)fung\w*|klausur\w*|schulaufgabe\w*|abschlusstest|test|lernkontrolle\w*|exam\w*|quiz)\b|\bkommt (an der|in der)? ?\w* ?dran\b"),
        ("Homework", @"\b(hausaufgabe\w*|\w*aufgaben? (bis|f(ü|ue)r)|homework|bis (zum )?n(ä|ae)chste[nsr]? (mal|woche|stunde|lektion))\b"),
        ("Deadline", @"\b(abgabe\w*|abgeben|abzugeben|einreichen|termin\w*|deadline|sp(ä|ae)testens|vortrag|vortr(ä|ae)ge|pr(ä|ae)sentation\w*|mitbringen)\b"),
        ("Important", @"\b(wichtig\w*|merkt euch|merken sie sich|aufpassen|nicht vergessen|vergesst nicht|auswendig|zusammengefasst|das hei(ß|ss)t also|definition|important|remember)\b"),
    };

    static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "aber","alle","also","auch","auf","aus","bei","bin","bis","bitte","damit","dann","das","dass","dein","dem","den","denn","der","des","die","dies","diese","dieser","doch","dort","durch",
        "eben","ein","eine","einem","einen","einer","eines","einmal","etwas","euch","euer","für","ganz","gibt","habe","haben","hat","hatte","heute","hier","ich","ihr","ihre","immer","ist",
        "jetzt","kann","kein","keine","können","machen","macht","mal","man","mehr","mein","mit","muss","müssen","nach","nicht","noch","nun","nur","oder","okay","ohne","schon","sehr","sein","seine",
        "sich","sie","sind","soll","über","und","uns","unter","viel","vom","von","vor","wann","war","warum","was","weil","wenn","wer","werden","wie","wieder","will","wir","wird","wo","worden","würde","zum","zur",
        "the","and","for","that","this","with","you","are","was","have","not","but","can","will","what","your","from",
    };

    static readonly string[] Weekdays = { "montag", "dienstag", "mittwoch", "donnerstag", "freitag", "samstag", "sonntag" };
    static readonly string[] Months = { "januar", "februar", "märz", "april", "mai", "juni", "juli", "august", "september", "oktober", "november", "dezember" };

    /// <summary>Whether a piece of recognised text is something somebody said, and not what Whisper makes up from noise.</summary>
    public static string Clean(string? text)
    {
        string s = (text ?? "").Trim();
        s = Regex.Replace(s, @"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*|♪+", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        if (Regex.IsMatch(s, @"^(untertitel\w*\b|vielen dank f(ü|ue)rs zuschauen|copyright\b|swr \d{4})", RegexOptions.IgnoreCase)) return "";
        return s.Any(char.IsLetterOrDigit) ? s : "";
    }

    /// <summary>Splits text into sentences; a dot after a number or a short form doesn't end one.</summary>
    public static IReadOnlyList<string> Sentences(string? text)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        foreach (var word in (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Length > 0) current.Append(' ');
            current.Append(word);
            if (word[^1] is not ('.' or '!' or '?')) continue;
            if (word[^1] == '.' && Regex.IsMatch(word, @"^(\d{1,2}\.|\d{1,2}\.\d{1,2}\.|z\.|B\.|z\.B\.|d\.h\.|bzw\.|ca\.|Dr\.|Nr\.|S\.)$")) continue;
            result.Add(current.ToString());
            current.Clear();
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }

    public static IReadOnlyList<Highlight> Highlights(string? text)
    {
        var result = new List<Highlight>();
        foreach (var sentence in Sentences(text))
        {
            string lower = sentence.ToLowerInvariant();
            foreach (var (kind, pattern) in Marks)
                if (Regex.IsMatch(lower, pattern)) { result.Add(new(kind, sentence)); break; }
        }
        return result.DistinctBy(h => h.Sentence.ToLowerInvariant()).ToList();
    }

    static IEnumerable<string> Words(string sentence)
        => Regex.Matches(sentence.ToLowerInvariant(), @"\p{L}{3,}").Select(m => m.Value).Where(w => !Common.Contains(w));

    /// <summary>The most central sentences (those with the words that keep coming up), in the order they were said.</summary>
    public static IReadOnlyList<string> Summary(string? text, int most = 6)
    {
        var sentences = Sentences(text).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var count = sentences.SelectMany(s => Words(s).Distinct()).GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        int wanted = Math.Min(most, Math.Max(1, (sentences.Count + 2) / 3));
        var chosen = new List<(int Index, HashSet<string> Words)>();
        var ranked = sentences.Select((s, i) =>
            {
                var words = Words(s).ToHashSet();
                double score = words.Count < 3 ? 0 : words.Sum(w => count[w] - 1) / Math.Pow(words.Count, 0.6);
                return (Index: i, Words: words, Score: score);
            })
            .Where(r => r.Words.Count >= 3).OrderByDescending(r => r.Score).ThenBy(r => r.Index);
        foreach (var r in ranked)
        {
            if (chosen.Count >= wanted) break;
            // Not two sentences that say nearly the same.
            if (chosen.Any(c => c.Words.Intersect(r.Words).Count() > 0.7 * Math.Min(c.Words.Count, r.Words.Count))) continue;
            chosen.Add((r.Index, r.Words));
        }
        return chosen.OrderBy(c => c.Index).Select(c => sentences[c.Index]).ToList();
    }

    /// <summary>Appointments in what was said: sentences about an exam, homework or a deadline that name a day.</summary>
    public static IReadOnlyList<DateHint> Dates(string? text, DateOnly today)
    {
        var result = new List<DateHint>();
        foreach (var h in Highlights(text))
        {
            if (h.Kind == "Important") continue;
            string lower = h.Sentence.ToLowerInvariant();
            if (FindDay(lower, today) is not { } day) continue;
            string label = h.Kind switch { "Exam" => "Exam", "Homework" => "Homework", _ => "Deadline" };
            string title = $"{label}: {h.Sentence.TrimEnd('.', '!', '?')}";
            if (title.Length > CalendarBook.MaxTitle) title = title[..(CalendarBook.MaxTitle - 1)].TrimEnd() + "…";
            result.Add(new(day, FindTime(lower), title, h.Sentence));
        }
        return result.DistinctBy(d => (d.Day, d.Title)).ToList();
    }

    static readonly Dictionary<string, int> Counts = new()
    {
        ["einer"] = 1, ["eine"] = 1, ["zwei"] = 2, ["drei"] = 3, ["vier"] = 4, ["fünf"] = 5, ["sechs"] = 6,
    };

    public static DateOnly? FindDay(string sentence, DateOnly today)
    {
        string s = sentence.ToLowerInvariant();
        var m = Regex.Match(s, @"\b(\d{1,2})\.\s*(" + string.Join("|", Months) + @")\b");
        if (m.Success) return Calendar(int.Parse(m.Groups[1].Value), Array.IndexOf(Months, m.Groups[2].Value) + 1, today);
        m = Regex.Match(s, @"\b(\d{1,2})\.(\d{1,2})\.");
        if (m.Success) return Calendar(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), today);
        if (Regex.IsMatch(s, @"\bübermorgen\b")) return today.AddDays(2);
        // "Guten Morgen" and "am Morgen" are not tomorrow.
        if (Regex.IsMatch(s, @"(?<!\b(guten|am|jeden|heute) )\bmorgen\b")) return today.AddDays(1);
        m = Regex.Match(s, @"\bin (\d{1,2}|einer|eine|zwei|drei|vier|fünf|sechs) (tag|tagen|woche|wochen)\b");
        if (m.Success)
        {
            int n = Counts.TryGetValue(m.Groups[1].Value, out var c) ? c : int.Parse(m.Groups[1].Value);
            return today.AddDays(m.Groups[2].Value.StartsWith("woche", StringComparison.Ordinal) ? 7 * n : n);
        }
        for (int i = 0; i < Weekdays.Length; i++)
        {
            if (!Regex.IsMatch(s, $@"\b{Weekdays[i]}\b")) continue;
            int ahead = (i - ((int)today.DayOfWeek + 6) % 7 + 7) % 7;
            return today.AddDays(ahead == 0 ? 7 : ahead);
        }
        if (Regex.IsMatch(s, @"\bnächste[nr]? woche\b")) return today.AddDays(7);
        return null;
    }

    static DateOnly? Calendar(int day, int month, DateOnly today)
    {
        if (month is < 1 or > 12 || day < 1) return null;
        for (int year = today.Year; year <= today.Year + 1; year++)
        {
            if (day > DateTime.DaysInMonth(year, month)) continue;
            var date = new DateOnly(year, month, day);
            if (date >= today) return date;
        }
        return null;
    }

    static TimeOnly? FindTime(string s)
    {
        var m = Regex.Match(s, @"\bum (\d{1,2})(?:[:.](\d{2}))? uhr(?: (\d{1,2}))?\b|\bum (\d{1,2}):(\d{2})\b");
        if (!m.Success) return null;
        int hour = int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[4].Value);
        string minutes = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[5].Success ? m.Groups[5].Value : "0";
        int minute = int.Parse(minutes, CultureInfo.InvariantCulture);
        return hour < 24 && minute < 60 ? new TimeOnly(hour, minute) : null;
    }

    /// <summary>The notes as a text file (Markdown). The word-for-word transcript is not part of it.</summary>
    public static string Document(string? transcript, DateTime when)
    {
        var text = new StringBuilder($"# Lesson notes, {when.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}\n\n## Important\n\n");
        var marks = Highlights(transcript);
        if (marks.Count == 0) text.Append("Nothing was marked.\n");
        foreach (var h in marks) text.Append($"- **{h.Kind}:** {h.Sentence}\n");
        text.Append("\n## Summary\n\n");
        foreach (var s in Summary(transcript)) text.Append($"- {s}\n");
        var dates = Dates(transcript, DateOnly.FromDateTime(when));
        if (dates.Count > 0)
        {
            text.Append("\n## Dates\n\n");
            foreach (var d in dates) text.Append($"- {d.Day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}: {d.Sentence}\n");
        }
        return text.ToString();
    }
}

/// <summary>
/// Cuts a running recording (16 kHz, one channel) into pieces for the recogniser: at a pause once there is enough, or
/// after the longest length. Pieces with only silence are dropped.
/// </summary>
public sealed class SpeechChunker
{
    public const int Rate = 16000;
    const int Step = Rate / 10;
    // Below this there is nothing but the hiss of the microphone; a far-away voice is well above it.
    const float Silence = 0.0012f;
    const int Longest = Rate * 28, Pause = 8;
    readonly List<float> _samples = new();
    int _checked, _quietSteps, _loudSteps;
    float _peak;

    /// <summary>
    /// How long a piece is at least. A big model needs the same time for a short piece as for a long one, so it gets
    /// longer ones to keep up.
    /// </summary>
    public int ShortestSeconds { get; set; } = 14;

    /// <summary>How loud the last tenth of a second was, 0 to 1, for a level bar.</summary>
    public float Level { get; private set; }

    /// <summary>The loudest tenth of a second since <see cref="Reset"/>: tells a dead microphone from a quiet one.</summary>
    public float Loudest { get; private set; }

    public void Reset()
    {
        Take();
        Loudest = Level = 0;
    }

    public IReadOnlyList<float[]> Add(ReadOnlySpan<float> samples)
    {
        var pieces = new List<float[]>();
        foreach (var sample in samples)
        {
            _samples.Add(sample);
            if (_samples.Count - _checked < Step) continue;
            double sum = 0;
            for (int i = _checked; i < _samples.Count; i++) sum += _samples[i] * _samples[i];
            float loud = (float)Math.Sqrt(sum / Step);
            _checked = _samples.Count;
            Level = (float)Math.Min(1, Math.Sqrt(loud * 8));
            _peak = Math.Max(_peak, loud);
            Loudest = Math.Max(Loudest, loud);
            // A pause is quiet compared with the voice in this piece, however loud the room and the microphone are.
            if (loud < Math.Clamp(_peak * 0.15f, Silence, 0.02f)) _quietSteps++;
            else { _quietSteps = 0; _loudSteps++; }
            if (_samples.Count >= Longest || (_samples.Count >= Rate * ShortestSeconds && _quietSteps >= Pause))
                if (Take() is { } piece) pieces.Add(piece);
        }
        return pieces;
    }

    /// <summary>Takes out hum and desk bumps below the voice (a first-order high-pass at about 80 Hz).</summary>
    static float[] WithoutRumble(List<float> samples)
    {
        var result = new float[samples.Count];
        float last = samples.Count > 0 ? samples[0] : 0, output = 0;
        for (int i = 0; i < result.Length; i++)
        {
            output = 0.97f * (output + samples[i] - last);
            last = samples[i];
            result[i] = output;
        }
        return result;
    }

    /// <summary>What is left at the end, or null if nobody said anything in it.</summary>
    public float[]? Take()
    {
        var piece = _loudSteps >= 5 ? WithoutRumble(_samples) : null;
        _samples.Clear();
        _checked = _quietSteps = _loudSteps = 0;
        _peak = 0;
        if (piece == null) return null;
        // A quiet room is made louder for the recogniser, but not by more than fifteen times (more would turn hiss into "words").
        float peak = piece.Max(Math.Abs);
        float gain = peak > 0 ? Math.Clamp(0.7f / peak, 1, 15) : 1;
        if (gain > 1) for (int i = 0; i < piece.Length; i++) piece[i] *= gain;
        return piece;
    }
}
