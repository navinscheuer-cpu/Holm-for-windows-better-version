using WinNotch;

namespace WinNotch.Tests;

public class ToolboxTests
{
    [Fact]
    public void A_locked_text_opens_only_with_the_right_password_and_unchanged()
    {
        string locked = Secrets.Seal("Geheim 🔒", "correct horse");
        Assert.Equal("Geheim 🔒", Secrets.Open(locked, "correct horse"));
        Assert.Null(Secrets.Open(locked, "wrong"));
        Assert.Null(Secrets.Open(locked[..^2] + (locked[^2] == 'A' ? "B" : "A") + locked[^1], "correct horse"));
        Assert.Null(Secrets.Open("hello", "x"));
        Assert.NotEqual(locked, Secrets.Seal("Geheim 🔒", "correct horse")); // fresh salt every time
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(16, true)]
    [InlineData(64, true)]
    public void Passwords_have_the_length_and_every_kind_of_character(int length, bool symbols)
    {
        string password = PasswordMaker.Make(length, symbols);
        Assert.Equal(length, password.Length);
        Assert.Contains(password, char.IsLower);
        Assert.Contains(password, char.IsUpper);
        Assert.Contains(password, char.IsDigit);
        Assert.Equal(symbols, password.Any(c => !char.IsLetterOrDigit(c)));
        Assert.DoesNotContain(password, c => "0O1lI".Contains(c));
    }

    [Fact]
    public void Units_convert_and_refuse_mixing_kinds()
    {
        Assert.Equal(1000, Units.Convert(1, "km", "m")!.Value, 6);
        Assert.Equal(212, Units.Convert(100, "°C", "°F")!.Value, 6);
        Assert.Equal(273.15, Units.Convert(0, "°C", "K")!.Value, 6);
        Assert.Equal(2.2046, Units.Convert(1, "kg", "lb")!.Value, 3);
        Assert.Null(Units.Convert(1, "kg", "m"));
    }

    [Fact]
    public void Grades_average_and_what_is_still_needed()
    {
        var marks = new[] { (5.0, 1.0), (4.0, 1.0), (3.0, 2.0) };
        Assert.Equal(3.75, Grades.Average(marks)!.Value, 6);
        Assert.Equal(5.0, Grades.Needed(marks, 1, 4)!.Value, 6);
        Assert.Null(Grades.Needed(marks, 1, 5.5));
        Assert.Equal(6, Grades.FromPoints(40, 40));
        Assert.Equal(4.0, Grades.FromPoints(24, 40), 6);
        Assert.Null(Grades.Average(Array.Empty<(double, double)>()));
    }

    [Fact]
    public void Dates_are_counted_and_teams_are_even()
    {
        var today = new DateOnly(2026, 12, 1);
        Assert.Equal("in 3 days", DateMath.Relative(today.AddDays(3), today));
        Assert.Equal("yesterday", DateMath.Relative(today.AddDays(-1), today));
        Assert.Equal((14, 2, 0, 10), DateMath.Between(today, today.AddDays(14)));
        var teams = Picker.Teams(new[] { "a", "b", "c", "d", "e" }, 2);
        Assert.Equal(new[] { 3, 2 }, teams.Select(t => t.Count));
        Assert.Equal(5, teams.SelectMany(t => t).Distinct().Count());
        Assert.Equal(new[] { "x", "y" }, Picker.Lines(" x \n\n y\nX"));
    }
}
