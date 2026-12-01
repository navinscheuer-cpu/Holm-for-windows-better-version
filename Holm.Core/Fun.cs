using System;
using System.Collections.Generic;
using System.Linq;

namespace WinNotch;

// Own additions: drawings and tic-tac-toe. Both travel as ordinary chat messages with a prefix, so nothing new has to
// go over the network. Older versions show the raw text.

public static class Doodle
{
    const string Prefix = "draw1:";
    public const int Width = 255, Height = 180;
    /// <summary>The longest message a drawing makes; it has to fit a group message too.</summary>
    public const int MaxLength = 960;

    /// <summary>Strokes as one text; null if there is nothing or it's too much.</summary>
    public static string? Encode(IReadOnlyList<IReadOnlyList<(byte X, byte Y)>> strokes)
    {
        var bytes = new List<byte>();
        foreach (var stroke in strokes.Where(s => s.Count > 0))
        {
            foreach (var part in stroke.Chunk(255))
            {
                bytes.Add((byte)part.Length);
                foreach (var (x, y) in part) { bytes.Add(x); bytes.Add(y); }
            }
        }
        if (bytes.Count == 0) return null;
        string text = Prefix + Convert.ToBase64String(bytes.ToArray());
        return text.Length <= MaxLength ? text : null;
    }

    /// <summary>The strokes of a drawing message; null if the text isn't one.</summary>
    public static List<List<(byte X, byte Y)>>? Decode(string? text)
    {
        if (text == null || !text.StartsWith(Prefix, StringComparison.Ordinal) || text.Length > MaxLength) return null;
        var buffer = new byte[MaxLength];
        if (!Convert.TryFromBase64String(text[Prefix.Length..], buffer, out int length) || length == 0) return null;
        var strokes = new List<List<(byte, byte)>>();
        for (int i = 0; i < length;)
        {
            int count = buffer[i++];
            if (count == 0 || i + count * 2 > length) return null;
            var stroke = new List<(byte, byte)>();
            for (int p = 0; p < count; p++, i += 2) stroke.Add((buffer[i], buffer[i + 1]));
            strokes.Add(stroke);
        }
        return strokes;
    }
}

/// <summary>Tic-tac-toe: every move is a message with the whole board. X moves first.</summary>
public sealed record TicTacToe(string Game, string Board)
{
    const string Prefix = "ttt1:";
    static readonly int[][] Lines =
    {
        new[] { 0, 1, 2 }, new[] { 3, 4, 5 }, new[] { 6, 7, 8 }, new[] { 0, 3, 6 },
        new[] { 1, 4, 7 }, new[] { 2, 5, 8 }, new[] { 0, 4, 8 }, new[] { 2, 4, 6 },
    };

    public static TicTacToe New() => new(Guid.NewGuid().ToString("N")[..8], ".........");

    public override string ToString() => $"{Prefix}{Game}:{Board}";

    public static TicTacToe? Parse(string? text)
    {
        if (text == null || !text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var parts = text[Prefix.Length..].Split(':');
        if (parts.Length != 2 || parts[0].Length != 8 || !parts[0].All(char.IsAsciiHexDigit)
            || parts[1].Length != 9 || !parts[1].All(c => c is 'X' or 'O' or '.')) return null;
        return new TicTacToe(parts[0], parts[1]);
    }

    public char Next => Board.Count(c => c == 'X') <= Board.Count(c => c == 'O') ? 'X' : 'O';
    public char? Winner => Lines.Where(l => Board[l[0]] != '.' && Board[l[0]] == Board[l[1]] && Board[l[1]] == Board[l[2]])
                                .Select(l => (char?)Board[l[0]]).FirstOrDefault();
    public bool Over => Winner != null || !Board.Contains('.');

    /// <summary>The board after the next player takes a cell; null if that isn't possible.</summary>
    public TicTacToe? Move(int cell)
    {
        if (Over || cell is < 0 or > 8 || Board[cell] != '.') return null;
        var board = Board.ToCharArray();
        board[cell] = Next;
        return this with { Board = new string(board) };
    }
}

public static class FunText
{
    /// <summary>What lists and notifications show instead of a drawing's or a game's raw text.</summary>
    public static string Preview(string text)
        => Doodle.Decode(text) != null ? "✏ Drawing" : TicTacToe.Parse(text) != null ? "❌⭕ Tic-tac-toe" : text;
}
