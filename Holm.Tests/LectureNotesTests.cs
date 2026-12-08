using System;
using System.Linq;
using WinNotch;
using Xunit;

namespace Holm.Tests;

public class LectureNotesTests
{
    static readonly DateOnly Wednesday = new(2026, 12, 2);

    const string Lesson = "Guten Morgen zusammen. Heute geht es um die Fotosynthese in der Pflanze. " +
        "Bei der Fotosynthese macht die Pflanze aus Licht, Wasser und Kohlendioxid Zucker. " +
        "Die Fotosynthese passiert in den Chloroplasten der Pflanze. Wer hat das Fenster offen gelassen? " +
        "Am Freitag schreiben wir eine Prüfung über die Fotosynthese. " +
        "Die Hausaufgaben sind bis nächste Woche zu lösen. Merkt euch, dass dabei Sauerstoff entsteht.";

    [Fact]
    public void MarksExamsHomeworkAndImportantThings()
    {
        var marks = LectureNotes.Highlights(Lesson);
        Assert.Equal(new[] { "Exam", "Homework", "Important" }, marks.Select(m => m.Kind));
    }

    [Fact]
    public void SummaryKeepsTheTopicAndTheOrder()
    {
        var summary = LectureNotes.Summary(Lesson, 3);
        Assert.Equal(3, summary.Count);
        Assert.All(summary, s => Assert.Contains("Fotosynthese", s));
        Assert.Equal(summary.OrderBy(s => Lesson.IndexOf(s, StringComparison.Ordinal)), summary);
    }

    [Theory]
    [InlineData("Die Prüfung ist am Freitag.", 4)]
    [InlineData("Abgabe ist morgen.", 3)]
    [InlineData("Der Test ist übermorgen.", 4)]
    [InlineData("Abgabe in zwei Wochen.", 16)]
    [InlineData("Die Prüfung ist am Mittwoch.", 9)]
    [InlineData("Die Prüfung ist am 15. Dezember.", 15)]
    [InlineData("Abgabe bis 18.12. bitte.", 18)]
    public void FindsTheDay(string sentence, int day)
        => Assert.Equal(new DateOnly(2026, 12, day), LectureNotes.FindDay(sentence, Wednesday));

    [Fact]
    public void APastDateMeansNextYear_AndGoodMorningIsNoDate()
    {
        Assert.Equal(new DateOnly(2027, 3, 4), LectureNotes.FindDay("am 4. März", Wednesday));
        Assert.Null(LectureNotes.FindDay("Guten Morgen zusammen", Wednesday));
        Assert.Null(LectureNotes.FindDay("am 31.2. vielleicht", Wednesday));
    }

    [Fact]
    public void DatesBecomeCalendarSuggestionsThatFit()
    {
        var dates = LectureNotes.Dates("Die Prüfung über alles, was wir in diesem langen Semester behandelt haben, ist am Freitag um 10:15.", Wednesday);
        var hint = Assert.Single(dates);
        Assert.Equal(new DateOnly(2026, 12, 4), hint.Day);
        Assert.Equal(new TimeOnly(10, 15), hint.Time);
        Assert.True(hint.Title.Length <= CalendarBook.MaxTitle);
        Assert.NotNull(new CalendarBook(null).Add(hint.Day, hint.Time?.ToString("HH:mm"), hint.Title));
    }

    [Theory]
    [InlineData("[Musik]", "")]
    [InlineData("Untertitel der Amara.org-Community", "")]
    [InlineData("  ...  ", "")]
    [InlineData("(Husten) Also weiter.", "Also weiter.")]
    public void NoiseIsRemoved(string heard, string kept) => Assert.Equal(kept, LectureNotes.Clean(heard));

    [Fact]
    public void ChunkerCutsAtAPauseAndDropsSilence()
    {
        var chunker = new SpeechChunker();
        Assert.Empty(chunker.Add(new float[SpeechChunker.Rate * 30]));
        Assert.Null(chunker.Take());
        var speech = Enumerable.Range(0, SpeechChunker.Rate * 15).Select(i => (float)(0.05 * Math.Sin(i * 0.2))).ToArray();
        Assert.Empty(chunker.Add(speech));
        var piece = Assert.Single(chunker.Add(new float[SpeechChunker.Rate]));
        Assert.InRange(piece.Length, SpeechChunker.Rate * 15, SpeechChunker.Rate * 16);
        Assert.True(piece.Max() > 0.3f); // made louder
    }

    [Fact]
    public void ChunkerNeverGrowsBeyondTheLongestPiece()
    {
        var speech = Enumerable.Range(0, SpeechChunker.Rate * 60).Select(i => (float)(0.2 * Math.Sin(i * 0.2))).ToArray();
        var pieces = new SpeechChunker().Add(speech);
        Assert.Equal(2, pieces.Count);
        Assert.All(pieces, p => Assert.Equal(SpeechChunker.Rate * 28, p.Length));
    }
}
