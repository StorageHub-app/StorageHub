using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace StorageHub.Desktop.Views;

/// <summary>
/// One bar for a whole job, in parts: the files done, running, failed and still waiting, each as
/// wide as its share and in its state's colour, so a glance says how the job is going.
/// </summary>
/// <remarks>
/// Painted rather than built from nested borders, so a poll that moves a share only redraws. The
/// colours are the theme's, looked up as it paints, so both appearances and every scheme get the
/// tones the rest of the queue uses.
/// </remarks>
internal sealed class SegmentedBar : Control
{
    public static readonly StyledProperty<JobShares?> SharesProperty =
        AvaloniaProperty.Register<SegmentedBar, JobShares?>(nameof(Shares));

    static SegmentedBar() => AffectsRender<SegmentedBar>(SharesProperty);

    public JobShares? Shares
    {
        get => GetValue(SharesProperty);
        set => SetValue(SharesProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var radius = bounds.Height / 2;
        context.DrawRectangle(Brush("SurfaceMutedBrush", Colors.Gray, 1), null, new RoundedRect(bounds, radius));

        if (Shares is not { Total: > 0 } shares) return;
        using (context.PushClip(new RoundedRect(bounds, radius)))
        {
            var x = 0.0;
            foreach (var (count, key, fallback) in new[]
            {
                (shares.Done, "SuccessColor", Colors.SeaGreen),
                (shares.Running, "PrimaryColor", Colors.SteelBlue),
                (shares.Failed, "DangerColor", Colors.IndianRed),
                (shares.Paused, "WarningColor", Colors.Goldenrod),
            })
            {
                if (count <= 0) continue;
                var width = bounds.Width * count / shares.Total;
                context.DrawRectangle(Brush(key, fallback, 1), null, new Rect(x, 0, width, bounds.Height));
                x += width;
            }
        }
    }

    private IBrush Brush(string key, Color fallback, double opacity)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out var value))
        {
            if (value is IBrush brush) return brush;
            if (value is Color colour) return new SolidColorBrush(colour, opacity);
        }

        return new SolidColorBrush(fallback, opacity);
    }
}

/// <summary>How a job's files divide between its states, for <see cref="SegmentedBar"/>.</summary>
internal sealed record JobShares(int Done, int Running, int Failed, int Paused, int Total);

/// <summary>
/// The job's speed over the last minute, as a line with the area under it filled, the newest
/// sample at the right edge. Scaled to the fastest sample shown, so a slow job still has a shape.
/// </summary>
internal sealed class Sparkline : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> SamplesProperty =
        AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Samples));

    /// <summary>How many samples the width holds; fewer are drawn from the right edge.</summary>
    public static readonly StyledProperty<int> CapacityProperty =
        AvaloniaProperty.Register<Sparkline, int>(nameof(Capacity), 60);

    static Sparkline() => AffectsRender<Sparkline>(SamplesProperty, CapacityProperty);

    public IReadOnlyList<double>? Samples
    {
        get => GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    public int Capacity
    {
        get => GetValue(CapacityProperty);
        set => SetValue(CapacityProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 4) return;

        var accent = this.TryFindResource("PrimaryColor", ActualThemeVariant, out var value) && value is Color colour
            ? colour
            : Colors.SteelBlue;
        var muted = this.TryFindResource("BorderColor", ActualThemeVariant, out var line) && line is Color border
            ? border
            : Colors.Gray;

        // The floor, so an empty chart still reads as a chart.
        context.DrawLine(new Pen(new SolidColorBrush(muted), 1), new Point(0, height - 0.5), new Point(width, height - 0.5));
        if (Samples is not { Count: > 1 } samples) return;

        var capacity = Math.Max(Capacity, samples.Count);
        var step = width / (capacity - 1);
        var peak = Math.Max(samples.Max(), 1);
        var top = 2.0;
        var start = width - step * (samples.Count - 1);
        Point At(int index) => new(start + step * index, top + (height - top - 1) * (1 - samples[index] / peak));

        var area = new StreamGeometry();
        using (var geometry = area.Open())
        {
            geometry.BeginFigure(new Point(start, height), isFilled: true);
            for (var index = 0; index < samples.Count; index++) geometry.LineTo(At(index));
            geometry.LineTo(new Point(width, height));
            geometry.EndFigure(isClosed: true);
        }

        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(110, accent.R, accent.G, accent.B), 0),
                new GradientStop(Color.FromArgb(8, accent.R, accent.G, accent.B), 1),
            },
        };
        context.DrawGeometry(fill, null, area);

        var stroke = new StreamGeometry();
        using (var geometry = stroke.Open())
        {
            geometry.BeginFigure(At(0), isFilled: false);
            for (var index = 1; index < samples.Count; index++) geometry.LineTo(At(index));
            geometry.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, new Pen(new SolidColorBrush(accent), 1.6, lineJoin: PenLineJoin.Round), stroke);
        var last = At(samples.Count - 1);
        context.DrawEllipse(new SolidColorBrush(accent), null, last, 3, 3);
    }
}
