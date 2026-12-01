using System;
using System.Globalization;
using System.Linq;
using Avalonia.Threading;
using WinNotch;

namespace Holm.App;

/// <summary>The calendar of whoever is signed in, and a pop-out for what is on.</summary>
public sealed partial class NotchWindow
{
    DispatcherTimer? _calendarTick;
    DateTime _calendarChecked = DateTime.Now;
    DateOnly _calendarToldDay;

    CalendarBook MyCalendar() => new(CalendarBook.FileFor(Diag.Folder, _account is { SignedIn: true } a ? a.Email : null));

    HubView NewCalendarPage()
        => new CalendarPage(MyCalendar(), _account is { SignedIn: true } a
            ? $"Calendar of {a.Email} · stays on this PC"
            : "Not signed in · stays on this PC");

    void InitCalendar()
    {
        _calendarTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _calendarTick.Tick += (_, _) => CheckCalendar();
        _calendarTick.Start();
    }

    /// <summary>Entries with a time pop out when it comes; the day's list pops out once a day.</summary>
    void CheckCalendar()
    {
        if (_busy || _taskVisible || _hiddenForFullscreen) return;
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var entries = MyCalendar().On(today);
        var due = entries.FirstOrDefault(e => e.Time is { } t && today.ToDateTime(t) > _calendarChecked && today.ToDateTime(t) <= now);
        _calendarChecked = now;
        if (due != null)
        {
            ShowPeek(null, due.Title, due.Time!.Value.ToString("HH:mm", CultureInfo.InvariantCulture), null, seconds: 10);
            return;
        }
        if (_calendarToldDay == today || entries.Count == 0) return;
        _calendarToldDay = today;
        ShowPeek(null, entries.Count == 1 ? $"Today: {entries[0].Title}" : $"Today: {entries.Count} entries in your calendar", "", null, seconds: 8);
    }
}
