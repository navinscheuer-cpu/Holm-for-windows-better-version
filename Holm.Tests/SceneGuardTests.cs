using WinNotch;

namespace WinNotch.Tests;

public class SceneGuardTests
{
    static byte[] Flat(byte value) => Enumerable.Repeat(value, SceneGuard.Width * SceneGuard.Height).ToArray();

    static byte[] With(byte[] picture, Func<int, int, bool> where, byte value)
    {
        var copy = picture.ToArray();
        for (int y = 0; y < SceneGuard.Height; y++)
            for (int x = 0; x < SceneGuard.Width; x++)
                if (where(x, y)) copy[y * SceneGuard.Width + x] = value;
        return copy;
    }

    [Fact]
    public void The_same_scene_is_quiet_and_a_change_at_the_edge_triggers_once()
    {
        var guard = new SceneGuard();
        guard.SetBackground(Flat(100));
        for (int i = 0; i < 5; i++) Assert.False(guard.Update(Flat(100)));

        var visitor = With(Flat(100), (x, _) => x >= 72, 220); // someone at the right edge
        var results = Enumerable.Range(0, 6).Select(_ => guard.Update(visitor)).ToList();
        Assert.Equal(1, results.Count(r => r));
        Assert.False(results[0]); // not at the first picture: it waits for a few in a row
    }

    [Fact]
    public void A_change_in_the_middle_is_ignored_while_only_the_edges_are_watched()
    {
        var guard = new SceneGuard { OnlyEdges = true };
        guard.SetBackground(Flat(100));
        var me = With(Flat(100), (x, _) => x is > 30 and < 66, 230);
        for (int i = 0; i < 6; i++) Assert.False(guard.Update(me));

        guard.OnlyEdges = false;
        guard.SetBackground(Flat(100));
        Assert.Contains(Enumerable.Range(0, 6).Select(_ => guard.Update(me)), r => r);
    }

    [Fact]
    public void A_change_of_light_over_the_whole_picture_is_not_a_person()
    {
        var guard = new SceneGuard();
        guard.SetBackground(Flat(100));
        for (int i = 0; i < 8; i++) Assert.False(guard.Update(Flat(150)));
    }

    [Fact]
    public void It_triggers_again_only_after_the_scene_was_calm()
    {
        var guard = new SceneGuard { Needed = 1 };
        guard.SetBackground(Flat(100));
        var visitor = With(Flat(100), (x, _) => x < 20, 240);
        Assert.True(guard.Update(visitor));
        Assert.False(guard.Update(visitor));
        for (int i = 0; i < guard.CalmNeeded; i++) guard.Update(Flat(100));
        Assert.True(guard.Update(visitor));
    }

    [Fact]
    public void Without_a_background_nothing_happens()
    {
        var guard = new SceneGuard();
        Assert.False(guard.Update(Flat(10)));
        Assert.Throws<ArgumentException>(() => guard.SetBackground(new byte[3]));
        Assert.Throws<ArgumentException>(() => guard.Calibrate(new[] { Flat(1), Flat(2) }));
    }

    [Fact]
    public void What_moves_while_learning_is_left_out_afterwards()
    {
        // While learning, the middle (you at the desk) swings between dark and bright; the rest stays still.
        var moving = new List<byte[]>();
        for (int i = 0; i < 12; i++) moving.Add(With(Flat(100), (x, _) => x is > 30 and < 66, (byte)(i % 2 == 0 ? 40 : 200)));
        var guard = new SceneGuard { Needed = 1 };
        guard.Calibrate(moving);

        Assert.True(guard.WatchedShare is > 0.4 and < 0.8);
        var youAgain = With(Flat(100), (x, _) => x is > 30 and < 66, 230);
        for (int i = 0; i < 6; i++) Assert.False(guard.Update(youAgain)); // the middle is not watched at all

        var visitor = With(Flat(100), (x, _) => x >= 80, 230);
        Assert.True(guard.Update(visitor));
        Assert.True(guard.PersonBox is { Width: > 30 }); // your area was found while learning
        Assert.Single(guard.Last!.Others); // the visitor is boxed
    }

    [Fact]
    public void Noise_is_tolerated_and_a_slow_change_of_light_becomes_the_normal()
    {
        var random = new Random(1);
        byte[] Noisy(int baseValue) => Enumerable.Range(0, SceneGuard.Width * SceneGuard.Height).Select(_ => (byte)(baseValue + random.Next(-8, 9))).ToArray();
        var guard = new SceneGuard { Needed = 1 };
        guard.Calibrate(Enumerable.Range(0, 10).Select(_ => Noisy(100)).ToList());
        for (int i = 0; i < 30; i++) Assert.False(guard.Update(Noisy(100)));

        // The light changes slowly over many pictures: no alarm on the way.
        for (int level = 100; level <= 112; level++) for (int i = 0; i < 4; i++) Assert.False(guard.Update(Noisy(level)));
    }

    static SceneGuard Learned(int needed = 1)
    {
        var moving = new List<byte[]>();
        for (int i = 0; i < 12; i++) moving.Add(With(Flat(100), (x, y) => x is > 30 and < 66 && y > 10, (byte)(i % 2 == 0 ? 40 : 200)));
        var guard = new SceneGuard { Needed = needed };
        guard.Calibrate(moving);
        return guard;
    }

    [Fact]
    public void You_are_found_where_you_moved_and_a_stranger_elsewhere_is_something_else()
    {
        var guard = Learned();
        var me = guard.PersonBox!.Value;
        Assert.InRange(me.X0, 25, 33);
        Assert.InRange(me.X1, 63, 72);

        var stranger = With(Flat(100), (x, y) => x >= 82 && y > 20, 235);
        Assert.True(guard.Update(stranger));
        var reading = guard.Last!;
        Assert.Single(reading.Others);
        Assert.True(reading.Others[0].X0 >= 80);
        Assert.NotNull(reading.Me);
    }

    [Fact]
    public void Leaning_out_a_little_is_still_you_but_a_second_body_beside_you_is_not()
    {
        var guard = Learned();
        var lean = With(Flat(100), (x, y) => x is >= 66 and <= 74 && y > 20, 235); // an arm or a shoulder
        for (int i = 0; i < 5; i++) Assert.False(guard.Update(lean));

        // A small person at the desk, and a second body as big as that, right beside them.
        var moving = new List<byte[]>();
        for (int i = 0; i < 12; i++) moving.Add(With(Flat(100), (x, y) => x is >= 40 and <= 55 && y > 30, (byte)(i % 2 == 0 ? 40 : 200)));
        var small = new SceneGuard { Needed = 1, Sensitivity = 1 };
        small.Calibrate(moving);
        var second = With(Flat(100), (x, y) => x is >= 60 and <= 85 && y > 25, 235);
        Assert.True(small.Update(second));
        Assert.True(small.Last!.MeTooBig);
    }

    [Fact]
    public void Nobody_found_when_you_sat_still_and_everything_else_still_counts()
    {
        var still = Enumerable.Range(0, 8).Select(_ => Flat(100)).ToList();
        var guard = new SceneGuard { Needed = 1 };
        guard.Calibrate(still);
        Assert.False(guard.KnowsPerson);
        Assert.True(guard.Update(With(Flat(100), (x, _) => x < 30, 230)));
    }

    [Fact]
    public void You_are_found_from_an_empty_take_and_a_take_with_you_even_if_you_sit_still()
    {
        var empty = Enumerable.Range(0, 6).Select(_ => Flat(100)).ToList();
        var seated = Enumerable.Range(0, 6).Select(_ => With(Flat(100), (x, y) => x is > 30 and < 66 && y > 12, 190)).ToList();
        var guard = new SceneGuard { Needed = 1 };
        guard.Calibrate(empty, seated);

        Assert.True(guard.KnowsPerson);
        Assert.InRange(guard.PersonBox!.Value.X0, 25, 33);
        Assert.InRange(guard.PersonBox!.Value.X1, 63, 72);
        Assert.False(guard.Update(With(Flat(100), (x, y) => x is > 30 and < 66 && y > 12, 190))); // you again: nothing new
        Assert.True(guard.Update(With(Flat(100), (x, y) => (x is > 30 and < 66 && y > 12) || x >= 82, 200))); // you and a stranger
    }

    [Fact]
    public void A_hand_or_arm_that_moves_apart_from_your_body_is_still_you()
    {
        var guard = Learned();
        // A forearm over at the right, a little away from the body area, but small.
        var arm = With(Flat(100), (x, y) => x is >= 74 and <= 82 && y is >= 40 and <= 52, 240);
        for (int i = 0; i < 8; i++) Assert.False(guard.Update(arm));
        // A full-height stranger is not.
        var stranger = With(Flat(100), (x, y) => x >= 80 && y > 15, 240);
        Assert.Contains(Enumerable.Range(0, 6).Select(_ => guard.Update(stranger)), r => r);
    }

    }
