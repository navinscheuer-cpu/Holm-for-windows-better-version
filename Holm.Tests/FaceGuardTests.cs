using WinNotch;

namespace WinNotch.Tests;

public class FaceGuardTests
{
    static Face At(double cx, double cy, double w = 0.2) => new(cx - w / 2, cy - w / 2, w, w);

    static List<IReadOnlyList<Face>> Frames(int count, params Face[] faces) => Enumerable.Range(0, count).Select(_ => (IReadOnlyList<Face>)faces).ToList();

    [Fact]
    public void Your_face_is_learned_and_a_second_face_is_somebody_else()
    {
        var guard = new FaceGuard { Needed = 2 };
        guard.Learn(Frames(8), Frames(10, At(0.5, 0.45, 0.22)));
        Assert.NotNull(guard.You);

        Assert.False(guard.Update(new[] { At(0.52, 0.47, 0.22) }, out var alone)); // you moved a little
        Assert.NotNull(alone.You);
        Assert.Empty(alone.Others);

        var stranger = At(0.82, 0.3, 0.1);
        Assert.False(guard.Update(new[] { At(0.5, 0.45, 0.22), stranger }, out _)); // once is not enough
        Assert.True(guard.Update(new[] { At(0.5, 0.45, 0.22), stranger }, out var two));
        Assert.Equal(stranger, Assert.Single(two.Others));
        Assert.False(guard.Update(new[] { At(0.5, 0.45, 0.22), stranger }, out _)); // only once
    }

    [Fact]
    public void A_face_that_was_there_with_nobody_in_the_room_is_part_of_the_room()
    {
        var poster = At(0.15, 0.2, 0.12);
        var guard = new FaceGuard { Needed = 1 };
        guard.Learn(Frames(8, poster), Frames(10, poster, At(0.55, 0.5, 0.22)));

        Assert.Single(guard.Room);
        Assert.InRange(guard.You!.Value.CenterX, 0.5, 0.6);
        Assert.False(guard.Update(new[] { poster, At(0.55, 0.5, 0.22) }, out var reading));
        Assert.Empty(reading.Others);
    }

    [Fact]
    public void Tiny_faces_count_only_when_the_watch_is_sensitive()
    {
        var guard = new FaceGuard { Needed = 1, Sensitivity = 0 };
        guard.Learn(Frames(6), Frames(8, At(0.5, 0.5, 0.25)));
        var tiny = At(0.85, 0.2, 0.02);
        Assert.False(guard.Update(new[] { At(0.5, 0.5, 0.25), tiny }, out _));

        guard.Sensitivity = 1;
        Assert.True(guard.Update(new[] { At(0.5, 0.5, 0.25), tiny }, out _));
    }

    [Fact]
    public void Without_learning_the_biggest_face_is_taken_to_be_yours()
    {
        var guard = new FaceGuard { Needed = 1 };
        var reading = guard.Read(new[] { At(0.3, 0.5, 0.1), At(0.6, 0.5, 0.25) });
        Assert.Equal(0.6, reading.You!.Value.CenterX, 3);
        Assert.Single(reading.Others);
        Assert.Null(guard.Read(Array.Empty<Face>()).You);
    }

    [Fact]
    public void A_box_mostly_inside_yours_is_part_of_you()
    {
        var guard = new FaceGuard { Needed = 1, MinWidthCalm = 0.05, MinWidthSensitive = 0.05 };
        var you = new Face(0.3, 0.1, 0.4, 0.8);
        var arm = new Face(0.55, 0.4, 0.15, 0.2);       // inside you
        var stranger = new Face(0.78, 0.2, 0.15, 0.6);  // beside you
        var reading = guard.Read(new[] { you, arm, stranger });
        Assert.Equal(you, reading.You);
        Assert.Equal(stranger, Assert.Single(reading.Others));
    }
}
