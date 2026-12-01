using System;
using System.Collections.Generic;
using System.Linq;

namespace WinNotch;

// Own addition: compares small grey camera pictures with what the background normally looks like and tells you from
// "something else": the area where you move while it learns is you; a big change anywhere else is someone or
// something new. It only sees that the scene changed, not who it is. Nothing is stored or sent.

/// <summary>A box in the picture, in its small pixels.</summary>
public readonly record struct Box(int X0, int Y0, int X1, int Y1)
{
    public int Width => X1 - X0 + 1;
    public int Height => Y1 - Y0 + 1;
}

/// <summary>What the last picture shows: where you are, and what else has appeared.</summary>
public sealed record SceneReading(Box? Me, IReadOnlyList<Box> Others, double OtherShare, double ChangedShare, bool MeTooBig);

public sealed class SceneGuard
{
    public const int Width = 96, Height = 72;
    const int Size = Width * Height;
    const float MinTolerance = 26;  // how much one pixel must differ (0..255) to count as changed, at least
    const float UnstableStd = 9;    // a pixel that wobbled this much while learning belongs to you or to noise
    const int PersonMargin = 3;     // you lean a little: the area around where you moved is yours too
    const int MinOtherPixels = 70;  // about 1 % of the picture: a hand or a speck is not someone
    const int MergeDistance = 4;    // changes this close together are one thing (your arm and your body)

    float[]? _mean, _tolerance;
    bool[]? _ignored;   // you, and everything that flickers: not compared
    bool[]? _bridge;    // your area with a margin: changes touching it are you
    int _personPixels;
    Box? _personBox;
    int _hits, _calm;
    bool _armed = true;

    /// <summary>Also watch only the left and right edges, not the middle.</summary>
    public bool OnlyEdges { get; set; }

    /// <summary>0 = hard to trigger, 1 = triggers at the slightest change.</summary>
    public double Sensitivity { get; set; } = 0.5;

    /// <summary>Pictures in a row above the limit before it triggers (one flicker doesn't).</summary>
    public int Needed { get; set; } = 3;

    /// <summary>Calm pictures in a row before it can trigger again.</summary>
    public int CalmNeeded { get; set; } = 20;

    public bool HasBackground => _mean != null;

    /// <summary>Where you were found while learning.</summary>
    public Box? PersonBox => _personBox;

    /// <summary>Whether an area where you move was found while learning.</summary>
    public bool KnowsPerson => _personBox != null;

    /// <summary>How much of the watched area changed in the last picture (0..1).</summary>
    public double LastChange { get; private set; }

    /// <summary>What the last picture showed.</summary>
    public SceneReading? Last { get; private set; }

    /// <summary>The share of the picture that stays under watch after learning (0..1).</summary>
    public double WatchedShare { get; private set; } = 1;

    /// <summary>The share of changed pixels outside you at which it triggers: from 20 % (hard) down to 3 % (sensitive).</summary>
    public double Limit => 0.20 - 0.17 * Math.Clamp(Sensitivity, 0, 1);

    /// <summary>One picture as the background, every pixel watched, nobody found.</summary>
    public void SetBackground(byte[] picture)
    {
        Check(picture);
        _mean = picture.Select(p => (float)p).ToArray();
        _tolerance = Enumerable.Repeat(MinTolerance, Size).ToArray();
        _ignored = _bridge = null;
        _personBox = null;
        _personPixels = 0;
        WatchedShare = 1;
        Reset();
    }

    /// <summary>
    /// Learns the background from pictures taken while you sit and work as usual: the average is the background, the
    /// biggest area that moved is you, and other pixels that wobbled (noise, a flickering light) are left out.
    /// </summary>
    public void Calibrate(IReadOnlyList<byte[]> pictures)
    {
        var (mean, tolerance, unstable) = Statistics(pictures);
        Build(mean, tolerance, unstable, unstable);
    }

    /// <summary>
    /// Learns from two takes: the room without you, then with you sitting in it. The difference between them is you,
    /// even if you sit quite still; the empty take is the background.
    /// </summary>
    public void Calibrate(IReadOnlyList<byte[]> empty, IReadOnlyList<byte[]> seated)
    {
        var (mean, tolerance, noise) = Statistics(empty);
        var (seatedMean, _, seatedMoved) = Statistics(seated);
        var seed = new bool[Size];
        for (int i = 0; i < Size; i++)
            seed[i] = Math.Abs(seatedMean[i] - mean[i]) > Math.Max(32, tolerance[i]) || seatedMoved[i];
        Build(mean, tolerance, noise, seed);
    }

    (float[] Mean, float[] Tolerance, bool[] Unstable) Statistics(IReadOnlyList<byte[]> pictures)
    {
        if (pictures.Count < 3) throw new ArgumentException("At least three pictures", nameof(pictures));
        foreach (var picture in pictures) Check(picture);
        var mean = new float[Size];
        var tolerance = new float[Size];
        var unstable = new bool[Size];
        for (int i = 0; i < Size; i++)
        {
            double sum = 0, square = 0;
            foreach (var picture in pictures) { sum += picture[i]; square += picture[i] * (double)picture[i]; }
            double average = sum / pictures.Count, std = Math.Sqrt(Math.Max(0, square / pictures.Count - average * average));
            mean[i] = (float)average;
            tolerance[i] = (float)Math.Max(MinTolerance, 4 * std);
            unstable[i] = std >= UnstableStd;
        }
        return (mean, tolerance, unstable);
    }

    /// <summary>
    /// <paramref name="noise"/> are pixels that flicker and are left out; <paramref name="personSeed"/> is where you
    /// were: the biggest connected area of it is you.
    /// </summary>
    void Build(float[] mean, float[] tolerance, bool[] noise, bool[] personSeed)
    {
        var people = Components(Grow(personSeed, 2), _ => true);
        var biggest = people.OrderByDescending(c => c.Pixels).FirstOrDefault();
        var person = new bool[Size];
        _personBox = null;
        _personPixels = 0;
        if (biggest.Pixels >= Size * 0.012)
        {
            foreach (int i in biggest.Cells) person[i] = true;
            _personBox = biggest.Box;
            _personPixels = biggest.Pixels;
        }
        _bridge = Grow(person, PersonMargin);
        var ignored = Grow(noise, 1);
        for (int i = 0; i < Size; i++) ignored[i] |= _bridge[i];
        (_mean, _tolerance, _ignored) = (mean, tolerance, ignored);
        WatchedShare = ignored.Count(s => !s) / (double)Size;
        if (WatchedShare < 0.08) { _ignored = _bridge = null; _personBox = null; _personPixels = 0; WatchedShare = 1; }
        Reset();
    }

    public void ClearBackground()
    {
        _mean = _tolerance = null;
        _ignored = _bridge = null;
        _personBox = null;
        Last = null;
        LastChange = 0;
        WatchedShare = 1;
        _hits = _calm = 0;
        _armed = true;
    }

    void Reset()
    {
        _hits = _calm = 0;
        _armed = true;
        LastChange = 0;
        Last = null;
    }

    static void Check(byte[] picture)
    {
        if (picture.Length != Size) throw new ArgumentException("Wrong size", nameof(picture));
    }

    bool Watched(int i)
    {
        if (_ignored != null && _ignored[i]) return false;
        return !OnlyEdges || (i % Width) < Width * 0.28 || (i % Width) >= Width * 0.72;
    }

    /// <summary>
    /// How much brighter or darker the whole picture got (a light, the sun): the middle one of all pixel differences.
    /// The median isn't pulled along by a person walking in, which the average would be.
    /// </summary>
    double Shift(byte[] picture)
    {
        if (_mean == null) return 0;
        var histogram = new int[511];
        int count = 0;
        for (int i = 0; i < Size; i++)
        {
            if (!Watched(i)) continue;
            histogram[Math.Clamp((int)Math.Round(picture[i] - _mean[i]), -255, 255) + 255]++;
            count++;
        }
        if (count == 0) return 0;
        int seen = 0;
        for (int bucket = 0; bucket < histogram.Length; bucket++)
            if ((seen += histogram[bucket]) * 2 >= count) return bucket - 255;
        return 0;
    }

    // ───────────── small image helpers ─────────────

    static bool[] Grow(bool[] cells, int by)
    {
        var current = (bool[])cells.Clone();
        for (int step = 0; step < by; step++)
        {
            var next = (bool[])current.Clone();
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    int i = y * Width + x;
                    if (current[i]) continue;
                    if ((x > 0 && current[i - 1]) || (x < Width - 1 && current[i + 1]) || (y > 0 && current[i - Width]) || (y < Height - 1 && current[i + Width])) next[i] = true;
                }
            current = next;
        }
        return current;
    }

    readonly record struct Component(List<int> Cells, int Pixels, Box Box, bool Touches);

    /// <summary>Connected areas (also across corners) of the cells that are on; <paramref name="touching"/> says which cells count as touching you.</summary>
    static List<Component> Components(bool[] on, Func<int, bool> touching)
    {
        var seen = new bool[Size];
        var found = new List<Component>();
        var queue = new Queue<int>();
        for (int start = 0; start < Size; start++)
        {
            if (!on[start] || seen[start]) continue;
            var cells = new List<int>();
            int x0 = Width, y0 = Height, x1 = 0, y1 = 0;
            bool touches = false;
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                cells.Add(i);
                int x = i % Width, y = i / Width;
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                touches |= touching(i);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= Width || ny >= Height) continue;
                        int n = ny * Width + nx;
                        if (on[n] && !seen[n]) { seen[n] = true; queue.Enqueue(n); }
                    }
            }
            found.Add(new Component(cells, cells.Count, new Box(x0, y0, x1, y1), touches));
        }
        return found;
    }

    // ───────────── looking at a picture ─────────────

    /// <summary>Where you are and what else is in the picture.</summary>
    public SceneReading Read(byte[] picture)
    {
        if (_mean == null || picture.Length != Size) return new SceneReading(null, Array.Empty<Box>(), 0, 0, false);
        double shift = Shift(picture); // the sun came out or a light went on: not a person
        var changed = new bool[Size];
        int watched = 0, changedCount = 0;
        for (int i = 0; i < Size; i++)
        {
            if (!Watched(i)) continue;
            watched++;
            if (Math.Abs(picture[i] - shift - _mean[i]) > _tolerance![i]) { changed[i] = true; changedCount++; }
        }
        // Changes close to each other are one thing, so an arm that lets go of the body in the picture stays you.
        var on = Grow(changed, MergeDistance);
        if (_bridge != null) for (int i = 0; i < Size; i++) on[i] |= _bridge[i];
        var others = new List<Box>();
        int otherPixels = 0, meExtra = 0;
        var meBox = _personBox;
        foreach (var part in Components(on, i => _bridge != null && _bridge[i]))
        {
            // The box of what actually changed, not of the margin used to join the parts.
            var real = part.Cells.Where(i => changed[i]).ToList();
            int pixels = real.Count;
            if (pixels == 0) continue;
            var box = new Box(real.Min(i => i % Width), real.Min(i => i / Width), real.Max(i => i % Width), real.Max(i => i / Width));
            if (part.Touches)
            {
                meExtra += pixels;
                if (meBox is { } known) meBox = new Box(Math.Min(known.X0, box.X0), Math.Min(known.Y0, box.Y0), Math.Max(known.X1, box.X1), Math.Max(known.Y1, box.Y1));
            }
            else if (pixels >= MinOtherPixels)
            {
                otherPixels += pixels;
                others.Add(box);
            }
        }
        double otherShare = watched == 0 ? 0 : (double)otherPixels / watched;
        // A second body right beside you makes your area grow far beyond what you needed while learning.
        bool tooBig = _personPixels > 0 && meExtra > _personPixels * (1.8 - 0.9 * Math.Clamp(Sensitivity, 0, 1));
        return new SceneReading(meBox, others, otherShare, watched == 0 ? 0 : (double)changedCount / watched, tooBig);
    }

    /// <summary>Feeds the next picture. True once when something else stayed in the scene for <see cref="Needed"/> pictures; it re-arms after <see cref="CalmNeeded"/> calm ones.</summary>
    public bool Update(byte[] picture)
    {
        var reading = Read(picture);
        Last = reading;
        LastChange = reading.ChangedShare;
        if (_mean == null) return false;
        if (reading.OtherShare > Limit || reading.MeTooBig)
        {
            _calm = 0;
            if (++_hits >= Math.Max(1, Needed) && _armed)
            {
                _armed = false;
                return true;
            }
            return false;
        }
        _hits = 0;
        if (++_calm >= CalmNeeded) _armed = true;
        if (reading.ChangedShare < Limit * 0.5) Adapt(picture); // slow changes of light become the new normal
        return false;
    }

    void Adapt(byte[] picture)
    {
        double shift = Shift(picture);
        for (int i = 0; i < Size; i++)
            if (Watched(i)) _mean![i] += (float)((picture[i] - shift - _mean[i]) * 0.02);
    }
}
