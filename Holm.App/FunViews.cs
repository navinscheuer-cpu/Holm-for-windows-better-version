using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WinNotch;

namespace Holm.App;

/// <summary>How drawings and tic-tac-toe look, and the pad to draw on.</summary>
internal static class FunViews
{
    static Polyline Line(IBrush ink) => new() { Stroke = ink, StrokeThickness = 3, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round, Points = new Points() };

    static Canvas Paper() => new() { Width = Doodle.Width, Height = Doodle.Height, Background = Brushes.White, ClipToBounds = true };

    /// <summary>The view for a drawing or game message; null for ordinary text.</summary>
    /// <param name="play">Sends the board after our move; null when it isn't our turn on this board.</param>
    public static Control? For(string text, Action<string>? play)
    {
        if (Doodle.Decode(text) is { } strokes)
        {
            var paper = Paper();
            foreach (var stroke in strokes)
            {
                var line = Line(Brushes.Black);
                foreach (var (x, y) in stroke) line.Points!.Add(new Point(x, y));
                if (stroke.Count == 1) line.Points!.Add(new Point(stroke[0].X + 0.5, stroke[0].Y));
                paper.Children.Add(line);
            }
            return new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = paper };
        }
        if (TicTacToe.Parse(text) is not { } game) return null;
        var cells = new WrapPanel { Width = 132 };
        for (int i = 0; i < 9; i++)
        {
            int cell = i;
            var button = new Button
            {
                Width = 40, Height = 40, Margin = new Thickness(2), Content = game.Board[i] == '.' ? "" : game.Board[i].ToString(),
                FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Look.Ink, Background = Look.InkA(0x24),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                IsHitTestVisible = play != null && game.Move(i) != null,
            };
            button.Click += (_, _) => { if (game.Move(cell) is { } next) { cells.IsEnabled = false; play?.Invoke(next.ToString()); } };
            cells.Children.Add(button);
        }
        string status = game.Winner is { } won ? $"{won} wins!" : game.Over ? "Draw"
            : play != null ? $"Your turn ({game.Next}) \u00b7 click a field" : $"Waiting for {game.Next}";
        return new StackPanel
        {
            Spacing = 4,
            Children = { new TextBlock { Text = "Tic-tac-toe · " + status, FontSize = 12, Foreground = Look.Ink }, cells },
        };
    }

    /// <summary>A pad beside the button: draw with the mouse or pen, then send.</summary>
    public static void ShowPad(Control anchor, Action<string> send)
    {
        var strokes = new List<List<(byte X, byte Y)>>();
        var paper = Paper();
        var note = new TextBlock { FontSize = 11, Foreground = HubTheme.Dim, VerticalAlignment = VerticalAlignment.Center };
        List<(byte X, byte Y)>? current = null;
        Polyline? line = null;

        static (byte, byte) At(Point p) => ((byte)Math.Clamp(p.X, 0, Doodle.Width), (byte)Math.Clamp(p.Y, 0, Doodle.Height));

        bool Add(Point p)
        {
            var point = At(p);
            current!.Add(point);
            if (Doodle.Encode(strokes) == null)
            {
                current.RemoveAt(current.Count - 1);
                note.Text = "The paper is full";
                return false;
            }
            line!.Points!.Add(new Point(point.Item1, point.Item2));
            return true;
        }

        paper.PointerPressed += (_, e) =>
        {
            current = new();
            strokes.Add(current);
            line = Line(Brushes.Black);
            paper.Children.Add(line);
            Add(e.GetPosition(paper));
            e.Handled = true;
        };
        paper.PointerMoved += (_, e) =>
        {
            if (current is not { Count: > 0 }) return;
            var p = e.GetPosition(paper);
            var (x, y) = current[^1];
            if (Math.Abs(p.X - x) + Math.Abs(p.Y - y) >= 5) Add(p); // few points: a message is small
        };
        paper.PointerReleased += (_, _) => current = null;

        var flyout = new Flyout();
        var ok = HubTheme.Action("Send", primary: true);
        ok.Click += (_, _) =>
        {
            if (Doodle.Encode(strokes) is not { } drawing) return;
            flyout.Hide();
            send(drawing);
        };
        var clear = HubTheme.Action("Clear");
        clear.Click += (_, _) => { strokes.Clear(); paper.Children.Clear(); current = null; note.Text = ""; };
        flyout.Content = new StackPanel
        {
            Spacing = 8,
            Children = { paper, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ok, clear, note } } },
        };
        flyout.ShowAt(anchor);
    }
}
