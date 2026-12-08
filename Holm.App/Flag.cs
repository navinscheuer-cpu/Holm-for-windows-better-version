using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Holm.App;

/// <summary>
/// A round flag for the countries of the Location card, drawn here: Windows has no flag emoji. Simplified for a small
/// circle. The flag's own colours, on purpose not the design's.
/// </summary>
internal sealed class Flag : Control
{
    readonly string _code;

    public Flag(string code)
    {
        _code = code;
        Width = Height = 36;
    }

    static IBrush B(uint rgb) => new SolidColorBrush(Color.FromUInt32(0xFF000000 | rgb));

    public override void Render(DrawingContext c)
    {
        // Everything is drawn on a 36 x 36 square and cut to a circle.
        using var round = c.PushGeometryClip(new EllipseGeometry(new Rect(0, 0, 36, 36)));
        var white = B(0xFFFFFF);
        void Box(uint rgb, double x, double y, double w, double h) => c.FillRectangle(B(rgb), new Rect(x, y, w, h));
        void Shape(IBrush brush, string path) => c.DrawGeometry(brush, null, Geometry.Parse(path));
        void Line(uint rgb, double width, string path) => c.DrawGeometry(null, new Pen(B(rgb), width), Geometry.Parse(path));
        void Star(double x, double y, double r, int points = 5)
        {
            var star = new StreamGeometry();
            using (var s = star.Open())
            {
                for (int i = 0; i < points * 2; i++)
                {
                    double a = Math.PI * i / points - Math.PI / 2, d = i % 2 == 0 ? r : r * 0.45;
                    var p = new Point(x + d * Math.Cos(a), y + d * Math.Sin(a));
                    if (i == 0) s.BeginFigure(p, true); else s.LineTo(p);
                }
                s.EndFigure(true);
            }
            c.DrawGeometry(white, null, star);
        }

        switch (_code)
        {
            case "nl":
                Box(0xAE1C28, 0, 0, 36, 12);
                Box(0xFFFFFF, 0, 12, 36, 12);
                Box(0x21468B, 0, 24, 36, 12);
                break;
            case "us":
                for (int i = 0; i < 9; i++) Box(i % 2 == 0 ? 0xB22234u : 0xFFFFFFu, 0, i * 4, 36, 4);
                Box(0x3C3B6E, 0, 0, 20, 20);
                for (int row = 0; row < 3; row++)
                    for (int col = 0; col < 3; col++) Star(6 + col * 5.5, 6 + row * 5, 2);
                break;
            case "cl":
                Box(0xFFFFFF, 0, 0, 36, 18);
                Box(0xD52B1E, 0, 18, 36, 18);
                Box(0x0039A6, 0, 0, 18, 18);
                Star(10, 10, 5.5);
                break;
            case "za":
                Box(0xE03C31, 0, 0, 36, 18);
                Box(0x001489, 0, 18, 36, 18);
                Line(0xFFFFFF, 13, "M -2,2 L 16,18 L -2,34 M 16,18 L 38,18");
                Line(0x007749, 8, "M -2,2 L 16,18 L -2,34 M 16,18 L 38,18");
                Shape(B(0xFFB81C), "M 0,7 L 12,18 L 0,29 Z");
                Shape(B(0x000000), "M 0,10 L 9,18 L 0,26 Z");
                break;
            case "sg":
                Box(0xEF3340, 0, 0, 36, 18);
                Box(0xFFFFFF, 0, 18, 36, 18);
                // A crescent: a white circle with a red one laid over it.
                c.DrawEllipse(white, null, new Point(12, 10), 6, 6);
                c.DrawEllipse(B(0xEF3340), null, new Point(14.5, 10), 5.5, 5.5);
                foreach (var (x, y) in new[] { (18.0, 6.0), (15.0, 8.5), (21.0, 8.5), (16.2, 12.5), (19.8, 12.5) }) Star(x, y, 1.7);
                break;
            case "au":
                Box(0x012169, 0, 0, 36, 36);
                // The Union Jack in the top left quarter, then the large star and the Southern Cross.
                using (c.PushClip(new Rect(0, 0, 18, 18)))
                {
                    Line(0xFFFFFF, 4, "M 0,0 L 18,18 M 18,0 L 0,18");
                    Line(0xC8102E, 1.6, "M 0,0 L 18,18 M 18,0 L 0,18");
                    Line(0xFFFFFF, 6, "M 9,0 L 9,18 M 0,9 L 18,9");
                    Line(0xC8102E, 3.4, "M 9,0 L 9,18 M 0,9 L 18,9");
                }
                Star(10, 27, 5, 7);
                Star(27, 7, 2.4, 7);
                Star(22, 16, 2.4, 7);
                Star(31, 14, 2.4, 7);
                Star(27, 29, 2.8, 7);
                break;
        }
        c.DrawEllipse(null, new Pen(Look.InkA(0x40), 1), new Point(18, 18), 17.5, 17.5);
    }
}
