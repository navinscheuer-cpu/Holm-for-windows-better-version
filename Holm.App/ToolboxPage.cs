using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using WinNotch;

namespace Holm.App;

/// <summary>Small tools in the Holm window: QR code, password, text lock, safe notes, converter and file checksum.</summary>
internal sealed class ToolboxPage : HubView
{
    readonly Func<string, System.Threading.Tasks.Task<bool>> _copy;
    readonly string _vaultFile;
    string? _vaultPassword;

    public ToolboxPage(Func<string, System.Threading.Tasks.Task<bool>> copy, string vaultFile)
    {
        (_copy, _vaultFile) = (copy, vaultFile);
        var page = new StackPanel();
        page.Children.Add(Section("QR code", "Turns a link or a text into a code your phone can scan.", Qr()));
        page.Children.Add(Section("Password maker", "Random and strong; made on this PC.", Passwords()));
        page.Children.Add(Section("Safe notes", "Notes locked with a password. Forget the password and they are gone for good.", Vault()));
        page.Children.Add(Section("Lock a text", "Make a text unreadable with a password, then send it in any chat. Only someone with the password can open it.", Lock()));
        page.Children.Add(Section("Converter", "Length, weight, volume and temperature.", Convert()));
        page.Children.Add(Section("File checksum", "Compare a download with the checksum its page shows (SHA-256).", Checksum()));
        page.Children.Add(Section("Grades", "Average with weights, the grade you still need, and points to grade (Swiss scale, pass at 4).", GradeTool()));
        page.Children.Add(Section("Dates", "How long until a day, or between two days.", DateTool()));
        page.Children.Add(Section("Decide and teams", "One name per line: pick one, or split into groups.", PickTool()));
        page.Children.Add(Section("Text", "Count, sort, clean up and change the case of a text.", TextTool()));
        page.Children.Add(Section("Percent and tip", "Quick sums.", PercentTool()));
        Child = HubTheme.Scroller(page);
        Anim.Cascade(page, 40);
    }

    static TextBlock Say(string text, IBrush? color = null) => new() { Text = text, FontSize = 12, Foreground = color ?? HubTheme.Dim, TextWrapping = TextWrapping.Wrap };

    bool _first = true;

    /// <summary>A card that opens and closes by its title; the first one starts open.</summary>
    Control Section(string title, string help, Control body)
    {
        var inner = new StackPanel { Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        inner.Children.Add(Say(help));
        inner.Children.Add(body);
        inner.IsVisible = _first;
        var chevron = new TextBlock { Text = _first ? "⌃" : "⌄", FontSize = 14, Foreground = HubTheme.Dim, VerticalAlignment = VerticalAlignment.Center };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
        head.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink });
        Grid.SetColumn(chevron, 1);
        head.Children.Add(chevron);
        head.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            inner.IsVisible = !inner.IsVisible;
            chevron.Text = inner.IsVisible ? "⌃" : "⌄";
            if (inner.IsVisible) Anim.In(inner, 0, 8, 220);
        };
        _first = false;
        return new Border
        {
            Background = HubTheme.Card, CornerRadius = new CornerRadius(HubTheme.Round(12)), Padding = new Thickness(16, 12), Margin = new Thickness(0, 0, 0, 8),
            BorderBrush = HubTheme.Line, BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { head, inner } },
        };
    }

    // ── QR code ──
    Control Qr()
    {
        var box = HubTheme.Field("https://…");
        var shown = new Border { HorizontalAlignment = HorizontalAlignment.Left };
        var note = Say("");
        var make = HubTheme.Action("Make code", primary: true);
        make.Click += (_, _) =>
        {
            string text = (box.Text ?? "").Trim();
            if (text.Length == 0 || text.Length > 600) { note.Text = "Enter a text of up to 600 characters."; shown.Child = null; return; }
            note.Text = "";
            shown.Child = NotchWindow.QrImage(text, 200);
        };
        return new StackPanel { Spacing = 8, Children = { box, make, shown, note } };
    }

    // ── password ──
    Control Passwords()
    {
        var length = new Slider { Minimum = 8, Maximum = 40, Value = 16, Width = 200, TickFrequency = 1, IsSnapToTickEnabled = true };
        var count = Say("16 characters");
        var symbols = new CheckBox { Content = "Include symbols", IsChecked = true };
        var result = new SelectableTextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 15, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
        var strength = Say("");
        void Make()
        {
            result.Text = PasswordMaker.Make((int)length.Value, symbols.IsChecked == true);
            double bits = PasswordMaker.Bits(result.Text);
            strength.Text = $"About {bits:0} bits · {(bits >= 90 ? "very strong" : bits >= 70 ? "strong" : "okay")}";
        }
        length.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) count.Text = $"{(int)length.Value} characters"; };
        var make = HubTheme.Action("Make one", primary: true);
        make.Click += (_, _) => Make();
        var copy = HubTheme.Action("Copy");
        copy.Click += async (_, _) => { if (result.Text is { Length: > 0 } t && await _copy(t)) strength.Text += " · copied"; };
        Make();
        return new StackPanel { Spacing = 8, Children = { length, count, symbols, result, strength, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { make, copy } } } };
    }

    // ── safe notes ──
    Control Vault()
    {
        var host = new ContentControl();
        void Locked()
        {
            _vaultPassword = null;
            bool exists = File.Exists(_vaultFile);
            var pass = HubTheme.Field(exists ? "Password" : "Choose a password");
            pass.PasswordChar = '•';
            var message = Say("");
            var open = HubTheme.Action(exists ? "Unlock" : "Create", primary: true);
            open.Click += (_, _) =>
            {
                string word = pass.Text ?? "";
                if (word.Length < 6) { message.Text = "At least 6 characters."; return; }
                if (exists)
                {
                    string? notes = Secrets.Open(File.ReadAllText(_vaultFile), word);
                    if (notes == null) { message.Text = "Wrong password."; return; }
                    Open(word, notes);
                }
                else Open(word, "");
            };
            host.Content = new StackPanel { Spacing = 8, Children = { pass, open, message } };
        }
        void Open(string password, string notes)
        {
            _vaultPassword = password;
            var text = HubTheme.Field("Write here…", multiline: true);
            text.Text = notes;
            text.MinHeight = 120;
            text.AcceptsReturn = true;
            text.TextWrapping = TextWrapping.Wrap;
            var message = Say("");
            var save = HubTheme.Action("Save", primary: true);
            save.Click += (_, _) =>
            {
                try { File.WriteAllText(_vaultFile, Secrets.Seal(text.Text ?? "", _vaultPassword!)); message.Text = "Saved, locked on this PC."; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { message.Text = "Couldn't save."; }
            };
            var lockIt = HubTheme.Action("Lock");
            lockIt.Click += (_, _) => Locked();
            host.Content = new StackPanel { Spacing = 8, Children = { text, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save, lockIt } }, message } };
        }
        Locked();
        return host;
    }

    public override void Detach() => _vaultPassword = null;

    // ── lock a text ──
    Control Lock()
    {
        var text = HubTheme.Field("Text, or a locked text to open", multiline: true);
        text.MinHeight = 70;
        text.TextWrapping = TextWrapping.Wrap;
        text.AcceptsReturn = true;
        var pass = HubTheme.Field("Password");
        pass.PasswordChar = '•';
        var result = new SelectableTextBlock { FontSize = 12, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
        var note = Say("");
        var seal = HubTheme.Action("Lock", primary: true);
        var open = HubTheme.Action("Open");
        var copy = HubTheme.Action("Copy result");
        seal.Click += (_, _) =>
        {
            if ((text.Text ?? "").Length == 0 || (pass.Text ?? "").Length < 6) { note.Text = "Enter a text and a password of at least 6 characters."; return; }
            result.Text = Secrets.Seal(text.Text!, pass.Text!);
            note.Text = "Send this line; tell the password another way.";
        };
        open.Click += (_, _) =>
        {
            string? plain = Secrets.Open(text.Text ?? "", pass.Text ?? "");
            result.Text = plain;
            note.Text = plain == null ? "That didn't work: wrong password, or not a locked text." : "";
        };
        copy.Click += async (_, _) => { if (result.Text is { Length: > 0 } t && await _copy(t)) note.Text = "Copied."; };
        return new StackPanel { Spacing = 8, Children = { text, pass, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { seal, open, copy } }, result, note } };
    }

    // ── converter ──
    Control Convert()
    {
        var kind = new ComboBox { ItemsSource = Units.Kinds.Keys.ToList(), SelectedIndex = 0, MinWidth = 120 };
        var from = new ComboBox { MinWidth = 90 };
        var to = new ComboBox { MinWidth = 90 };
        var value = HubTheme.Field("1");
        value.Width = 110;
        var result = new TextBlock { FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink };
        void Units_()
        {
            var list = Units.Kinds[(string)kind.SelectedItem!];
            from.ItemsSource = list; to.ItemsSource = list;
            from.SelectedIndex = 0; to.SelectedIndex = Math.Min(1, list.Length - 1);
        }
        void Calc()
        {
            if (from.SelectedItem is not string a || to.SelectedItem is not string b) return;
            result.Text = double.TryParse((value.Text ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
                && Units.Convert(v, a, b) is { } r ? $"{Units.Format(v)} {a} = {Units.Format(r)} {b}" : "";
        }
        kind.SelectionChanged += (_, _) => { Units_(); Calc(); };
        from.SelectionChanged += (_, _) => Calc();
        to.SelectionChanged += (_, _) => Calc();
        value.TextChanged += (_, _) => Calc();
        Units_();
        value.Text = "1";
        return new StackPanel { Spacing = 8, Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { kind, value, from, Say("→"), to } }, result } };
    }

    // ── checksum ──
    Control Checksum()
    {
        var result = new SelectableTextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
        var compare = HubTheme.Field("Paste the checksum from the page to compare");
        var verdict = Say("");
        string? sum = null;
        void Check()
        {
            string given = (compare.Text ?? "").Trim().ToLowerInvariant();
            verdict.Text = sum == null || given.Length == 0 ? "" : given == sum ? "✓ Same: the file is as published." : "✗ Different! Don't trust this file.";
        }
        compare.TextChanged += (_, _) => Check();
        var pick = HubTheme.Action("Choose a file…", primary: true);
        pick.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a file" });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            result.Text = "Calculating…";
            try { sum = await FileSum.Sha256Async(path); result.Text = sum; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { sum = null; result.Text = "Couldn't read the file."; }
            Check();
        };
        return new StackPanel { Spacing = 8, Children = { pick, result, compare, verdict } };
    }

    // ── grades ──
    Control GradeTool()
    {
        var marks = HubTheme.Field("Grades with weight, one per line: 5 1  or  4.5 2", multiline: true);
        marks.MinHeight = 70; marks.AcceptsReturn = true;
        var target = HubTheme.Field("Goal, e.g. 4.5"); target.Width = 120;
        var weight = HubTheme.Field("Weight of the next test"); weight.Width = 190; weight.Text = "1";
        var points = HubTheme.Field("Points"); points.Width = 90;
        var maximum = HubTheme.Field("of"); maximum.Width = 90;
        var result = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
        bool Num(string? t, out double v) => double.TryParse((t ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
        List<(double, double)> Marks()
        {
            var list = new List<(double, double)>();
            foreach (var line in (marks.Text ?? "").Split('\n'))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0 || !Num(parts[0], out double grade)) continue;
                double w = 1;
                if (parts.Length > 1) Num(parts[1], out w);
                list.Add((grade, w));
            }
            return list;
        }
        void Calc()
        {
            var all = Marks();
            var average = Grades.Average(all);
            string text = average is { } a ? $"Average: {a:0.00} {(a >= 3.95 ? "✓" : "✗")}" : "";
            if (Num(target.Text, out double goal) && Num(weight.Text, out double w) && average != null)
                text += Grades.Needed(all, w, goal) is { } need ? $"\nYou need {need:0.0} in the next test for {goal:0.0}." : $"\n{goal:0.0} can't be reached with the next test.";
            if (Num(points.Text, out double p) && Num(maximum.Text, out double m) && m > 0)
                text += $"\n{p:0.##} of {m:0.##} points = grade {Grades.FromPoints(p, m):0.0} (half: {Grades.FromPoints(p, m, half: true):0.0})";
            result.Text = text.Trim();
        }
        foreach (var box in new[] { marks, target, weight, points, maximum }) box.TextChanged += (_, _) => Calc();
        return new StackPanel
        {
            Spacing = 8,
            Children =
            {
                marks,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { target, weight } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { points, Say("of"), maximum } },
                result,
            },
        };
    }

    // ── dates ──
    Control DateTool()
    {
        var one = new DatePicker { SelectedDate = DateTimeOffset.Now.AddDays(14) };
        var two = new DatePicker { SelectedDate = DateTimeOffset.Now };
        var result = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
        void Calc()
        {
            if (one.SelectedDate is not { } a || two.SelectedDate is not { } b) return;
            var x = DateOnly.FromDateTime(a.DateTime); var y = DateOnly.FromDateTime(b.DateTime);
            var (days, weeks, leftover, working) = DateMath.Between(y, x);
            result.Text = $"{DateMath.Relative(x, DateOnly.FromDateTime(DateTime.Today))} · {days} days ({weeks} weeks and {leftover} days) between them, {working} of them working days";
        }
        one.SelectedDateChanged += (_, _) => Calc();
        two.SelectedDateChanged += (_, _) => Calc();
        Calc();
        return new StackPanel { Spacing = 8, Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { one, Say("and"), two } }, result } };
    }

    // ── decide and teams ──
    Control PickTool()
    {
        var names = HubTheme.Field("Names or options, one per line", multiline: true);
        names.MinHeight = 90; names.AcceptsReturn = true;
        var groups = HubTheme.Field("Groups"); groups.Width = 80; groups.Text = "2";
        var result = new SelectableTextBlock { FontSize = 14, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
        var pick = HubTheme.Action("Pick one", primary: true);
        pick.Click += (_, _) =>
        {
            var list = Picker.Lines(names.Text);
            result.Text = list.Count == 0 ? "Write a few lines first." : "\U0001F3AF " + Picker.Pick(list);
        };
        var split = HubTheme.Action("Make groups");
        split.Click += (_, _) =>
        {
            var list = Picker.Lines(names.Text);
            if (list.Count == 0 || !int.TryParse(groups.Text, out int n)) { result.Text = "Write a few lines and a number of groups."; return; }
            result.Text = string.Join("\n", Picker.Teams(list, n).Select((t, i) => $"Group {i + 1}: {string.Join(", ", t)}"));
        };
        return new StackPanel { Spacing = 8, Children = { names, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { pick, groups, split } }, result } };
    }

    // ── text ──
    Control TextTool()
    {
        var text = HubTheme.Field("Paste a text", multiline: true);
        text.MinHeight = 90; text.AcceptsReturn = true; text.TextWrapping = TextWrapping.Wrap;
        var stats = Say("");
        text.TextChanged += (_, _) => stats.Text = TextTools.Stats(text.Text ?? "");
        Button Make(string label, Func<string, string> change)
        {
            var button = HubTheme.Action(label);
            button.Margin = new Thickness(0, 0, 6, 6);
            button.Click += (_, _) => text.Text = change(text.Text ?? "");
            return button;
        }
        var buttons = new WrapPanel
        {
            Children =
            {
                Make("UPPER", t => t.ToUpper()), Make("lower", t => t.ToLower()), Make("Title Case", TextTools.Title),
                Make("Sort lines", TextTools.SortLines), Make("Remove repeats", TextTools.UniqueLines),
                Make("Trim spaces", t => string.Join("\n", t.Split('\n').Select(l => l.Trim()))),
            },
        };
        var copy = HubTheme.Action("Copy");
        copy.Click += async (_, _) => { if ((text.Text ?? "").Length > 0 && await _copy(text.Text!)) stats.Text = "Copied."; };
        return new StackPanel { Spacing = 8, Children = { text, stats, buttons, copy } };
    }

    // ── percent and tip ──
    Control PercentTool()
    {
        var amount = HubTheme.Field("Amount"); amount.Width = 110;
        var percent = HubTheme.Field("Percent"); percent.Width = 90; percent.Text = "10";
        var people = HubTheme.Field("People"); people.Width = 80; people.Text = "1";
        var result = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
        bool Num(string? t, out double v) => double.TryParse((t ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
        void Calc()
        {
            if (!Num(amount.Text, out double a) || !Num(percent.Text, out double p)) { result.Text = ""; return; }
            double part = a * p / 100; int n = int.TryParse(people.Text, out int k) && k > 0 ? k : 1;
            result.Text = $"{p:0.##} % of {a:0.##} = {part:0.00}\nplus: {a + part:0.00}   minus: {a - part:0.00}"
                          + (n > 1 ? $"\n{(a + part) / n:0.00} each with the percent added, for {n} people" : "");
        }
        foreach (var box in new[] { amount, percent, people }) box.TextChanged += (_, _) => Calc();
        return new StackPanel { Spacing = 8, Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { amount, percent, people } }, result } };
    }
}
