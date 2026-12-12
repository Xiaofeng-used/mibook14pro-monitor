using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CpuPowerTempOverlay.Core;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CpuPowerTempOverlay;

public sealed class HistoryChart : FrameworkElement
{
    private static readonly TimeSpan HistoryWindow = TimeSpan.FromMinutes(5);
    private static readonly Brush TemperatureBrush = CreateBrush(100, 230, 165);
    private static readonly Brush PowerBrush = CreateBrush(110, 200, 255);
    private static readonly Brush LabelBrush = CreateBrush(216, 255, 255, 255);
    private static readonly Brush MutedBrush = CreateBrush(145, 255, 255, 255);
    private static readonly Pen FramePen = CreatePen(56, 255, 255, 255, 1);
    private static readonly Pen GridPen = CreatePen(28, 255, 255, 255, 1);
    private static readonly Pen TemperaturePen = CreatePen(255, 100, 230, 165, 1.6);
    private static readonly Pen PowerPen = CreatePen(255, 110, 200, 255, 1.6);

    private IReadOnlyList<SensorHistoryPoint> _points = [];
    private DateTimeOffset _windowEnd = DateTimeOffset.UtcNow;

    public void SetHistory(IReadOnlyList<SensorHistoryPoint> points, DateTimeOffset windowEnd)
    {
        _points = points;
        _windowEnd = windowEnd;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (ActualWidth < 120 || ActualHeight < 100)
        {
            return;
        }

        const double left = 35;
        const double right = 8;
        const double headerHeight = 16;
        const double sectionGap = 9;
        const double timeAxisHeight = 14;
        var sectionHeight = (ActualHeight - sectionGap - timeAxisHeight) / 2;
        var plotWidth = Math.Max(1, ActualWidth - left - right);
        var temperaturePlot = new Rect(left, headerHeight, plotWidth, Math.Max(1, sectionHeight - headerHeight));
        var powerSectionTop = sectionHeight + sectionGap;
        var powerPlot = new Rect(left, powerSectionTop + headerHeight, plotWidth, Math.Max(1, sectionHeight - headerHeight));

        var temperatureValues = _points
            .Where(point => IsValid(point.MaxCoreTemperatureCelsius))
            .Select(point => point.MaxCoreTemperatureCelsius!.Value)
            .ToArray();
        var powerValues = _points
            .Where(point => IsValid(point.CpuPackagePowerWatts))
            .Select(point => point.CpuPackagePowerWatts!.Value)
            .ToArray();

        var temperatureMaximum = Math.Max(100, RoundUp(temperatureValues.DefaultIfEmpty(100).Max(), 10));
        var powerMaximum = Math.Max(20, RoundUp(powerValues.DefaultIfEmpty(20).Max() * 1.15, 10));

        DrawSeries(
            drawingContext,
            "最高核心温度",
            "°C",
            temperaturePlot,
            20,
            temperatureMaximum,
            point => point.MaxCoreTemperatureCelsius,
            TemperatureBrush,
            TemperaturePen);
        DrawSeries(
            drawingContext,
            "CPU 封装功耗",
            "W",
            powerPlot,
            0,
            powerMaximum,
            point => point.CpuPackagePowerWatts,
            PowerBrush,
            PowerPen);
        DrawTimeAxis(drawingContext, powerPlot);
    }

    private void DrawSeries(
        DrawingContext drawingContext,
        string title,
        string unit,
        Rect plot,
        double minimum,
        double maximum,
        Func<SensorHistoryPoint, double?> valueSelector,
        Brush seriesBrush,
        Pen seriesPen)
    {
        var values = _points.Select(valueSelector).Where(IsValid).Select(value => value!.Value).ToArray();
        var current = _points.Select(valueSelector).LastOrDefault(IsValid);
        var summary = current.HasValue
            ? $"当前 {current.Value:0.0}  峰值 {values.Max():0.0}"
            : "等待数据";
        DrawText(drawingContext, title, plot.Left, plot.Top - 16, 10, seriesBrush);
        DrawTextRight(drawingContext, summary, plot.Right, plot.Top - 16, 9, MutedBrush);

        drawingContext.DrawRectangle(null, FramePen, plot);
        for (var index = 1; index <= 2; index++)
        {
            var y = plot.Top + plot.Height * index / 3;
            drawingContext.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
        }

        DrawTextRight(drawingContext, maximum.ToString("0"), plot.Left - 4, plot.Top - 5, 8, MutedBrush);
        DrawTextRight(drawingContext, minimum.ToString("0"), plot.Left - 4, plot.Bottom - 9, 8, MutedBrush);
        DrawText(drawingContext, unit, 2, plot.Top + plot.Height / 2 - 5, 8, MutedBrush);

        var geometry = BuildGeometry(plot, minimum, maximum, valueSelector);
        drawingContext.PushClip(new RectangleGeometry(plot));
        drawingContext.DrawGeometry(null, seriesPen, geometry);
        drawingContext.Pop();
    }

    private Geometry BuildGeometry(
        Rect plot,
        double minimum,
        double maximum,
        Func<SensorHistoryPoint, double?> valueSelector)
    {
        var geometry = new StreamGeometry();
        var windowStart = _windowEnd - HistoryWindow;
        using var context = geometry.Open();
        var figureOpen = false;
        DateTimeOffset? previousTimestamp = null;

        foreach (var point in _points)
        {
            var value = valueSelector(point);
            if (!IsValid(value)
                || point.Timestamp < windowStart
                || point.Timestamp > _windowEnd
                || (previousTimestamp.HasValue && point.Timestamp - previousTimestamp.Value > TimeSpan.FromSeconds(5)))
            {
                figureOpen = false;
                previousTimestamp = point.Timestamp;
                continue;
            }

            var elapsedFraction = (point.Timestamp - windowStart).TotalMilliseconds / HistoryWindow.TotalMilliseconds;
            var valueFraction = Math.Clamp((value!.Value - minimum) / (maximum - minimum), 0, 1);
            var chartPoint = new Point(
                plot.Left + plot.Width * elapsedFraction,
                plot.Bottom - plot.Height * valueFraction);

            if (!figureOpen)
            {
                context.BeginFigure(chartPoint, false, false);
                figureOpen = true;
            }
            else
            {
                context.LineTo(chartPoint, true, false);
            }

            previousTimestamp = point.Timestamp;
        }

        geometry.Freeze();
        return geometry;
    }

    private void DrawTimeAxis(DrawingContext drawingContext, Rect plot)
    {
        DrawText(drawingContext, "-5 分钟", plot.Left, plot.Bottom + 2, 8, MutedBrush);
        DrawTextCentered(drawingContext, "-2.5", plot.Left + plot.Width / 2, plot.Bottom + 2, 8, MutedBrush);
        DrawTextRight(drawingContext, "现在", plot.Right, plot.Bottom + 2, 8, MutedBrush);
    }

    private void DrawText(DrawingContext context, string text, double x, double y, double size, Brush brush)
    {
        context.DrawText(CreateText(text, size, brush), new Point(x, y));
    }

    private void DrawTextCentered(DrawingContext context, string text, double centerX, double y, double size, Brush brush)
    {
        var formattedText = CreateText(text, size, brush);
        context.DrawText(formattedText, new Point(centerX - formattedText.Width / 2, y));
    }

    private void DrawTextRight(DrawingContext context, string text, double right, double y, double size, Brush brush)
    {
        var formattedText = CreateText(text, size, brush);
        context.DrawText(formattedText, new Point(right - formattedText.Width, y));
    }

    private FormattedText CreateText(string text, double size, Brush brush)
    {
        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            size,
            brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private static bool IsValid(double? value)
    {
        return value.HasValue && double.IsFinite(value.Value) && value.Value > 0;
    }

    private static double RoundUp(double value, double step)
    {
        return Math.Ceiling(value / step) * step;
    }

    private static Brush CreateBrush(byte red, byte green, byte blue)
    {
        return CreateBrush(255, red, green, blue);
    }

    private static Brush CreateBrush(byte alpha, byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
        brush.Freeze();
        return brush;
    }

    private static Pen CreatePen(byte alpha, byte red, byte green, byte blue, double thickness)
    {
        var pen = new Pen(CreateBrush(alpha, red, green, blue), thickness);
        pen.Freeze();
        return pen;
    }
}
