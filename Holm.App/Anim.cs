using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;

namespace Holm.App;

/// <summary>Short entrances for pages, cards and messages. All of it stops when Animations is off in the settings.</summary>
internal static class Anim
{
    /// <summary>Whether animations are on (the setting); set once by the notch.</summary>
    public static Func<bool> Enabled { get; set; } = () => true;

    static Animation Make(double fromY, double fromScale, int ms, int delayMs) => new()
    {
        Duration = TimeSpan.FromMilliseconds(ms),
        Delay = TimeSpan.FromMilliseconds(delayMs),
        Easing = new CubicEaseOut(),
        FillMode = FillMode.Backward, // holds the starting look while it waits its turn
        Children =
        {
            new KeyFrame
            {
                Cue = new Cue(0),
                Setters =
                {
                    new Setter(Visual.OpacityProperty, 0.0),
                    new Setter(Visual.RenderTransformProperty, TransformOperations.Parse($"translateY({fromY.ToString(System.Globalization.CultureInfo.InvariantCulture)}px) scale({fromScale.ToString(System.Globalization.CultureInfo.InvariantCulture)})")),
                },
            },
            new KeyFrame
            {
                Cue = new Cue(1),
                Setters =
                {
                    new Setter(Visual.OpacityProperty, 1.0),
                    new Setter(Visual.RenderTransformProperty, TransformOperations.Parse("translateY(0px) scale(1)")),
                },
            },
        },
    };

    static async void Run(Control control, Animation animation)
    {
        try { await animation.RunAsync(control, CancellationToken.None); }
        catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException or OperationCanceledException)
        {
            WinNotch.Diag.Log("Animation skipped: " + ex.Message);
        }
    }

    /// <summary>Slides a page or card up a little while it fades in; <paramref name="delayMs"/> staggers a row of them.</summary>
    public static void In(Control control, int delayMs = 0, double fromY = 14, int ms = 280)
    {
        if (!Enabled()) return;
        Run(control, Make(fromY, 1, ms, delayMs));
    }

    /// <summary>A new message: it rises a little and grows from nearly full size.</summary>
    public static void Pop(Control control)
    {
        if (!Enabled()) return;
        Run(control, Make(10, 0.96, 220, 0));
    }

    /// <summary>Entrances for each child of a panel, one after the other.</summary>
    public static void Cascade(Panel panel, int stepMs = 45, int max = 10)
    {
        if (!Enabled()) return;
        int i = 0;
        foreach (var child in panel.Children)
            if (child is Control c) In(c, Math.Min(i++, max) * stepMs, 12, 300);
    }
}
