using WinNotch;

namespace WinNotch.Tests;

public class CalendarTests
{
    [Fact]
    public void Each_account_has_its_own_file()
    {
        Assert.NotEqual(CalendarBook.FileFor("x", "a@example.com"), CalendarBook.FileFor("x", "b@example.com"));
        Assert.Equal(CalendarBook.FileFor("x", "A@example.com "), CalendarBook.FileFor("x", "a@example.com"));
        Assert.EndsWith("calendar.json", CalendarBook.FileFor("x", null));
    }

    [Fact]
    public void Entries_are_kept_in_time_order_and_bad_input_is_refused()
    {
        var book = new CalendarBook(null);
        var day = new DateOnly(2026, 12, 1);
        book.Add(day, "14:30", "Later");
        book.Add(day, "9.15", "Early");
        Assert.Null(book.Add(day, "25:00", "x"));
        Assert.Null(book.Add(day, "", "  "));
        Assert.Equal(new[] { "Early", "Later" }, book.On(day).Select(e => e.Title));
        book.Remove(book.On(day)[0].Id);
        Assert.Single(book.On(day));
    }
}
