using WinNotch;

namespace WinNotch.Tests;

public class YoloxTests
{
    [Fact]
    public void A_person_in_the_models_answer_becomes_a_box_in_the_picture()
    {
        var output = new float[Yolox.Candidates * Yolox.Row];
        // One candidate at cell (20, 26) of the finest grid: a box 100 wide and 200 tall, a person with 0.9 and 0.9.
        int at = (26 * 52 + 20) * Yolox.Row;
        output[at] = 0.5f; output[at + 1] = 0.5f;
        output[at + 2] = (float)Math.Log(100 / 8.0); output[at + 3] = (float)Math.Log(200 / 8.0);
        output[at + 4] = 0.9f; output[at + 5] = 0.9f;
        // A second one in almost the same place (to be merged) and a chair (class 1 only: no person).
        int near = (26 * 52 + 21) * Yolox.Row;
        output[near] = 0.4f; output[near + 1] = 0.5f; output[near + 2] = (float)Math.Log(100 / 8.0); output[near + 3] = (float)Math.Log(200 / 8.0);
        output[near + 4] = 0.8f; output[near + 5] = 0.8f;
        int chair = (10 * 52 + 10) * Yolox.Row;
        output[chair + 4] = 0.99f; output[chair + 6] = 0.99f;

        double ratio = 416.0 / 1280; // a 1280 x 720 picture
        var people = Yolox.Persons(output, ratio, 1280, 720);

        var person = Assert.Single(people);
        Assert.True(person.CenterX is > 0.38 and < 0.42, person.ToString());   // (0.5 + 20) * 8 / 0.325 / 1280
        Assert.InRange(person.W, 0.22, 0.26);          // 100 / 0.325 / 1280
        Assert.InRange(person.H, 0.5, 0.54);           // from 0.479 down to the bottom edge of the picture (a person cut off at the bottom)
        Assert.Equal(1.0, person.Y + person.H, 6);
    }

    [Fact]
    public void An_answer_without_people_gives_no_boxes_and_a_short_answer_does_not_crash()
    {
        Assert.Empty(Yolox.Persons(new float[Yolox.Candidates * Yolox.Row], 0.3, 1280, 720));
        Assert.Empty(Yolox.Persons(new float[10], 0.3, 1280, 720));
        Assert.Equal(3549, Yolox.Candidates);
    }
}
