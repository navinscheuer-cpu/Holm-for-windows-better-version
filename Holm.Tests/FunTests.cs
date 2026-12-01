using WinNotch;

namespace WinNotch.Tests;

public class FunTests
{
    [Fact]
    public void A_drawing_comes_back_and_nonsense_does_not()
    {
        var strokes = new List<IReadOnlyList<(byte X, byte Y)>> { new List<(byte, byte)> { (1, 2), (3, 4) }, new List<(byte, byte)> { (5, 6) } };
        var back = Doodle.Decode(Doodle.Encode(strokes))!;
        Assert.Equal(2, back.Count);
        Assert.Equal(((byte)3, (byte)4), back[0][1]);
        Assert.Null(Doodle.Decode("draw1:%%%"));
        Assert.Null(Doodle.Decode("draw1:/w=="));
        Assert.Null(Doodle.Decode("hello"));
        var huge = new List<IReadOnlyList<(byte X, byte Y)>> { Enumerable.Repeat(((byte)1, (byte)1), 600).ToList() };
        Assert.Null(Doodle.Encode(huge));
    }

    [Fact]
    public void Tic_tac_toe_takes_turns_and_finds_the_winner()
    {
        var game = TicTacToe.New();
        foreach (int cell in new[] { 0, 3, 1, 4, 2 }) game = game.Move(cell)!;
        Assert.Equal('X', game.Winner);
        Assert.Null(game.Move(5));
        Assert.Equal(game, TicTacToe.Parse(game.ToString()));
        Assert.Null(TicTacToe.Parse("ttt1:zz:XXX"));
    }
}
