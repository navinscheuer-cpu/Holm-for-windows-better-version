using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WinNotch;

namespace Holm.App;

/// <summary>
/// The calendar, laid out like the other pages of the Holm window: headed cards in one scrolling column (the month,
/// the chosen day, what's coming up).
/// </summary>
internal sealed class CalendarPage : HubView
{
    readonly CalendarBook _book;
    readonly string _owner;
    DateOnly _day = DateOnly.FromDateTime(DateTime.Today);
    DateOnly _month;

    public CalendarPage(CalendarBook book, string owner)
    {
        (_book, _owner) = (book, owner);
        _month = new DateOnly(_day.Year, _day.Month, 1);
        Fill();
    }

    static TextBlock Text(string text, double size = 13, IBrush? color = null) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Look.Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
    };

    static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = HubTheme.Dim, Margin = new Thickness(4, 14, 0, 6),
    };

    static Border Card(Control content) => new()
    {
        Background = HubTheme.Card, CornerRadius = new CornerRadius(HubTheme.Round(12)), Padding = new Thickness(16), Child = content,
        BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1),
    };

    static string Words(CalendarEntry entry)
        => (entry.Time is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) + "  " : "") + entry.Title;

    void Fill()
    {
        var page = new StackPanel();
        page.Children.Add(Heading(_owner));
        page.Children.Add(Card(Month()));
        page.Children.Add(Heading(_day.ToString("dddd, d MMMM", CultureInfo.CurrentCulture)));
        page.Children.Add(Card(Day()));
        var coming = _book.From(DateOnly.FromDateTime(DateTime.Today), 6);
        if (coming.Count > 0)
        {
            page.Children.Add(Heading("Coming up"));
            var list = new StackPanel { Spacing = 6 };
            foreach (var entry in coming)
            {
                var line = Text(entry.Day.ToString("ddd d MMM", CultureInfo.CurrentCulture) + "   " + Words(entry));
                line.Cursor = new Cursor(StandardCursorType.Hand);
                var day = entry.Day;
                line.PointerReleased += (_, _) => { _day = day; _month = new DateOnly(day.Year, day.Month, 1); Fill(); };
                list.Children.Add(line);
            }
            page.Children.Add(Card(list));
        }
        Child = HubTheme.Scroller(page);
        if (!_entered) { _entered = true; Anim.Cascade(page); }
    }

    bool _entered;

    Control Month()
    {
        var panel = new StackPanel { Spacing = 8 };
        var head = new DockPanel();
        var back = HubTheme.Action("‹");
        var next = HubTheme.Action("›");
        back.Click += (_, _) => { _month = _month.AddMonths(-1); Fill(); };
        next.Click += (_, _) => { _month = _month.AddMonths(1); Fill(); };
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(next, Dock.Right);
        head.Children.Add(back);
        head.Children.Add(next);
        var title = Text(_month.ToString("MMMM yyyy", CultureInfo.CurrentCulture), 16);
        title.FontWeight = FontWeight.SemiBold;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(title);
        panel.Children.Add(head);

        var grid = new UniformGrid { Columns = 7 };
        var monday = new DateOnly(2024, 1, 1); // a Monday
        for (int i = 0; i < 7; i++)
        {
            var name = Text(monday.AddDays(i).ToString("ddd", CultureInfo.CurrentCulture), 11, HubTheme.Dim);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            grid.Children.Add(name);
        }
        for (int i = 0; i < ((int)_month.DayOfWeek + 6) % 7; i++) grid.Children.Add(new Border());
        var today = DateOnly.FromDateTime(DateTime.Today);
        for (int d = 1; d <= DateTime.DaysInMonth(_month.Year, _month.Month); d++)
        {
            var day = new DateOnly(_month.Year, _month.Month, d);
            bool marked = _book.On(day).Count > 0;
            var cell = new Button
            {
                Content = d + (marked ? " •" : ""), Height = 34, Margin = new Thickness(2), FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = day == today ? HubTheme.Accent : Look.Ink, FontWeight = day == today || marked ? FontWeight.Bold : FontWeight.Normal,
                Background = day == _day ? HubTheme.Selected : Brushes.Transparent, CornerRadius = new CornerRadius(8),
            };
            cell.Click += (_, _) => { _day = day; Fill(); };
            grid.Children.Add(cell);
        }
        panel.Children.Add(grid);
        return panel;
    }

    Control Day()
    {
        var panel = new StackPanel { Spacing = 8 };
        var entries = _book.On(_day);
        foreach (var entry in entries)
        {
            var line = new DockPanel();
            var remove = HubTheme.Action("×");
            ToolTip.SetTip(remove, "Delete");
            DockPanel.SetDock(remove, Dock.Right);
            string id = entry.Id;
            remove.Click += (_, _) => { _book.Remove(id); Fill(); };
            line.Children.Add(remove);
            line.Children.Add(Text(Words(entry)));
            panel.Children.Add(line);
        }
        if (entries.Count == 0) panel.Children.Add(Text("Nothing planned.", 12, HubTheme.Dim));

        var what = HubTheme.Field("What?");
        what.MaxLength = CalendarBook.MaxTitle;
        var when = HubTheme.Field("14:30 (optional)");
        when.Width = 130;
        var error = Text("", 12, HubTheme.Red);
        var add = HubTheme.Action("Add", primary: true);
        void Add()
        {
            if (_book.Add(_day, when.Text, what.Text) != null) Fill();
            else error.Text = "Enter a title, and a time like 14:30 or leave it empty.";
        }
        add.Click += (_, _) => Add();
        what.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto,8,Auto") };
        row.Children.Add(what);
        Grid.SetColumn(when, 2);
        row.Children.Add(when);
        Grid.SetColumn(add, 4);
        row.Children.Add(add);
        panel.Children.Add(row);
        panel.Children.Add(error);
        return panel;
    }
}
