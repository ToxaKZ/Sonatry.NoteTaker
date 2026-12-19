using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Sonatry.Presentation;

namespace Sonatry.NoteTaker.Views;

public sealed class ChartControl : Control
{
    public static readonly StyledProperty<IBrush?> SeriesBrushProperty = AvaloniaProperty.Register<ChartControl, IBrush?>(nameof(SeriesBrush));
    public static readonly StyledProperty<IBrush?> AxisBrushProperty = AvaloniaProperty.Register<ChartControl, IBrush?>(nameof(AxisBrush));
    private readonly ChartPoint[] points;
    private readonly bool histogram;
    private readonly double minimumX;
    private readonly double maximumX;
    private readonly double minimumY;
    private readonly double maximumY;

    static ChartControl() => AffectsRender<ChartControl>(SeriesBrushProperty, AxisBrushProperty);

    public ChartControl(PanelBlock block, ChartSeries series)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(series);
        points = series.Points.Where(point => double.IsFinite(point.X) && double.IsFinite(point.Y)).ToArray();
        histogram = block.Kind == "histogram";
        minimumX = points.Select(point => point.X).DefaultIfEmpty(0).Min();
        maximumX = points.Select(point => point.X).DefaultIfEmpty(0).Max();
        var observedMinimum = points.Select(point => point.Y).DefaultIfEmpty(0).Min();
        var observedMaximum = points.Select(point => point.Y).DefaultIfEmpty(0).Max();
        minimumY = block.Minimum is { } minimum && double.IsFinite(minimum) ? minimum : histogram ? Math.Min(0, observedMinimum) : observedMinimum;
        maximumY = block.Maximum is { } maximum && double.IsFinite(maximum) ? maximum : histogram ? Math.Max(0, observedMaximum) : observedMaximum;
        if (maximumY < minimumY)
            (minimumY, maximumY) = (maximumY, minimumY);
        MinHeight = 150;
        ClipToBounds = true;
        Bind(SeriesBrushProperty, new DynamicResourceExtension("AccentBrush"));
        Bind(AxisBrushProperty, new DynamicResourceExtension("MutedBrush"));
    }

    public IBrush? SeriesBrush
    {
        get => GetValue(SeriesBrushProperty); set => SetValue(SeriesBrushProperty, value);
    }
    public IBrush? AxisBrush
    {
        get => GetValue(AxisBrushProperty); set => SetValue(AxisBrushProperty, value);
    }
    public string RangeLabel => points.Length == 0 ? "Нет точек для графика." : string.Create(CultureInfo.InvariantCulture,
        $"X: {minimumX:G4} — {maximumX:G4} · Y: {minimumY:G4} — {maximumY:G4} · {points.Length} точек");

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 12 || Bounds.Height <= 12)
            return;
        var plot = new Rect(6, 6, Bounds.Width - 12, Bounds.Height - 12);
        if (AxisBrush is { } axis)
        {
            var pen = new Pen(axis, 1);
            context.DrawLine(pen, plot.BottomLeft, plot.BottomRight);
            context.DrawLine(pen, plot.TopLeft, plot.BottomLeft);
        }
        if (SeriesBrush is not { } brush || points.Length == 0)
            return;
        var stroke = new Pen(brush, 2);
        var barWidth = histogram ? Math.Min(plot.Width, Math.Max(1, plot.Width / points.Length * 0.8)) : 0;
        Point Position(ChartPoint point) => new(plot.Left + barWidth / 2 + Fraction(point.X, minimumX, maximumX) * (plot.Width - barWidth),
            plot.Bottom - Fraction(point.Y, minimumY, maximumY) * plot.Height);
        using var clip = context.PushClip(plot);
        if (histogram)
        {
            var baseline = plot.Bottom - Fraction(Math.Clamp(0, minimumY, maximumY), minimumY, maximumY) * plot.Height;
            foreach (var point in points)
            {
                var position = Position(point);
                context.DrawRectangle(brush, null, new Rect(position.X - barWidth / 2, Math.Min(position.Y, baseline), barWidth, Math.Abs(position.Y - baseline)));
            }
        }
        else if (points.Length == 1)
            context.DrawEllipse(brush, null, Position(points[0]), 2, 2);
        else
        {
            for (var index = 1; index < points.Length; index++)
                context.DrawLine(stroke, Position(points[index - 1]), Position(points[index]));
        }
    }

    private static double Fraction(double value, double minimum, double maximum)
    {
        if (minimum == maximum)
            return 0.5;
        value = Math.Clamp(value, minimum, maximum);
        var span = maximum - minimum;
        return double.IsFinite(span)
            ? (value - minimum) / span
            : (value / 2 - minimum / 2) / (maximum / 2 - minimum / 2);
    }
}
