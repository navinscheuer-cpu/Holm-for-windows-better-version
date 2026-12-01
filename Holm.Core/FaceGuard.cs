using System;
using System.Collections.Generic;
using System.Linq;

namespace WinNotch;

// Own addition: tells your face from other faces in the camera picture. The faces themselves are found by Windows
// (Windows.Media.FaceAnalysis); this class only decides which one is you, which belong to the room (a poster) and
// whether somebody else has come into the picture. Faces are boxes in 0..1 of the picture; nothing is stored.

/// <summary>A face as a box in the picture, as shares of its width and height (0..1).</summary>
public readonly record struct Face(double X, double Y, double W, double H)
{
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
    public double Area => W * H;

    /// <summary>How far the centres are apart, in widths of the bigger face.</summary>
    public double DistanceIn(Face other) => Math.Sqrt(Math.Pow(CenterX - other.CenterX, 2) + Math.Pow(CenterY - other.CenterY, 2)) / Math.Max(W, other.W);
}

/// <summary>Who is who among the faces of one picture.</summary>
public sealed record FaceReading(Face? You, IReadOnlyList<Face> Others);

public sealed class FaceGuard
{
    Face? _you;
    readonly List<Face> _room = new();
    int _hits, _calm;
    bool _armed = true;

    /// <summary>0 = only clear faces count, 1 = small faces far back count too.</summary>
    public double Sensitivity { get; set; } = 0.5;

    /// <summary>Pictures in a row with somebody else before it triggers.</summary>
    public int Needed { get; set; } = 2;

    /// <summary>Calm pictures in a row before it can trigger again.</summary>
    public int CalmNeeded { get; set; } = 10;

    /// <summary>Your face as learned, or null.</summary>
    public Face? You => _you;

    /// <summary>Faces that belong to the room (a poster, a photo), found while nobody was there.</summary>
    public IReadOnlyList<Face> Room => _room;

    /// <summary>The smallest box (as a share of the picture's width) that counts as somebody, when the watch is calm and when it is sensitive.</summary>
    public double MinWidthCalm { get; init; } = 0.035;
    public double MinWidthSensitive { get; init; } = 0.013;

    /// <summary>The smallest box (as a share of the picture's width) that counts as somebody.</summary>
    public double MinWidth => MinWidthCalm - (MinWidthCalm - MinWidthSensitive) * Math.Clamp(Sensitivity, 0, 1);

    /// <summary>A box mostly inside yours is part of you (an arm, a shoulder), not somebody else.</summary>
    const double PartOfYou = 0.75;

    static double Inside(Face inner, Face outer)
    {
        double w = Math.Min(inner.X + inner.W, outer.X + outer.W) - Math.Max(inner.X, outer.X);
        double h = Math.Min(inner.Y + inner.H, outer.Y + outer.H) - Math.Max(inner.Y, outer.Y);
        return w <= 0 || h <= 0 || inner.Area <= 0 ? 0 : w * h / inner.Area;
    }

    public void Clear()
    {
        _you = null;
        _room.Clear();
        _hits = _calm = 0;
        _armed = true;
    }

    /// <summary>
    /// Learns from the faces seen in each picture of two takes: first the room without you (what shows a face there
    /// belongs to the room), then with you sitting in it (the biggest face is you).
    /// </summary>
    public void Learn(IReadOnlyList<IReadOnlyList<Face>> empty, IReadOnlyList<IReadOnlyList<Face>> seated)
    {
        Clear();
        // A face seen in at least half of the empty pictures, in about the same place, is part of the room.
        var seen = new List<(Face Face, int Count)>();
        foreach (var faces in empty)
            foreach (var face in faces)
            {
                int at = seen.FindIndex(s => s.Face.DistanceIn(face) < 0.8);
                if (at >= 0) seen[at] = (seen[at].Face, seen[at].Count + 1);
                else seen.Add((face, 1));
            }
        _room.AddRange(seen.Where(s => s.Count * 2 >= Math.Max(1, empty.Count)).Select(s => s.Face));

        // You: of the faces not in the room, the biggest of each picture; then the middle of those.
        var mine = seated.Select(faces => faces.Where(f => !InRoom(f)).OrderByDescending(f => f.Area).Cast<Face?>().FirstOrDefault())
                         .Where(f => f != null).Select(f => f!.Value).ToList();
        if (mine.Count >= Math.Max(2, seated.Count / 4))
            _you = new Face(Median(mine.Select(f => f.X)), Median(mine.Select(f => f.Y)), Median(mine.Select(f => f.W)), Median(mine.Select(f => f.H)));
    }

    static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[sorted.Count / 2];
    }

    bool InRoom(Face face) => _room.Any(r => r.DistanceIn(face) < 0.8);

    /// <summary>Which face is you and which are somebody else, among the faces of a picture.</summary>
    public FaceReading Read(IReadOnlyList<Face> faces)
    {
        var real = faces.Where(f => f.W >= MinWidth && !InRoom(f)).ToList();
        if (real.Count == 0) return new FaceReading(null, Array.Empty<Face>());
        Face you;
        if (_you is { } known)
        {
            // You move around a bit: the face closest to where yours was, if it is not too far off.
            var near = real.OrderBy(f => f.DistanceIn(known)).First();
            if (near.DistanceIn(known) > 1.8 && !real.Any(f => f.W >= known.W * 0.7))
                return new FaceReading(null, real); // yours is not there at all
            you = near.DistanceIn(known) <= 1.8 ? near : real.OrderByDescending(f => f.Area).First();
        }
        else you = real.OrderByDescending(f => f.Area).First(); // nobody learned: the biggest face is taken to be yours
        return new FaceReading(you, real.Where(f => !f.Equals(you) && Inside(f, you) < PartOfYou).ToList());
    }

    /// <summary>
    /// Feeds the faces of the next picture. True once when somebody else has been in the picture for <see cref="Needed"/>
    /// pictures in a row; it re-arms after <see cref="CalmNeeded"/> calm ones.
    /// </summary>
    public bool Update(IReadOnlyList<Face> faces, out FaceReading reading)
    {
        reading = Read(faces);
        if (reading.Others.Count > 0)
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
        return false;
    }
}
