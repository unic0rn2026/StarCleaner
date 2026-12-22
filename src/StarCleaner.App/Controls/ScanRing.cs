using System.Windows;
using System.Windows.Media;

namespace StarCleaner.App.Controls;

/// <summary>Circular progress ring used on the scan overview card.</summary>
public sealed class ScanRing : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress),
        typeof(double),
        typeof(ScanRing),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush TrackBrush = CreateFrozenBrush(Color.FromRgb(0xE4, 0xED, 0xFA));
    private static readonly Brush ArcBrush = CreateFrozenGradient();

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        var size = Math.Min(width, height);
        if (size <= 0)
        {
            return;
        }

        var center = new Point(width / 2.0, height / 2.0);
        var thickness = Math.Min(14.0, Math.Max(9.0, size * 0.072));
        var radius = (size - thickness) / 2.0 - 1.0;
        if (radius <= 0)
        {
            return;
        }

        var trackPen = new Pen(TrackBrush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        drawingContext.DrawEllipse(null, trackPen, center, radius, radius);

        var progress = Math.Min(100.0, Math.Max(0.0, Progress)) / 100.0;
        if (progress <= 0.002)
        {
            return;
        }

        var arcPen = new Pen(ArcBrush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };

        if (progress >= 0.998)
        {
            drawingContext.DrawEllipse(null, arcPen, center, radius, radius);
            return;
        }

        const double startAngle = -90.0;
        var sweepAngle = progress * 360.0;
        var startPoint = PointOnCircle(center, radius, startAngle);
        var endPoint = PointOnCircle(center, radius, startAngle + sweepAngle);

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(startPoint, isFilled: false, isClosed: false);
            context.ArcTo(
                endPoint,
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: sweepAngle > 180.0,
                sweepDirection: SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
        }

        geometry.Freeze();
        drawingContext.DrawGeometry(null, arcPen, geometry);
    }

    private static Point PointOnCircle(Point center, double radius, double angleDegrees)
    {
        var radians = angleDegrees * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Brush CreateFrozenGradient()
    {
        var brush = new LinearGradientBrush(
            Color.FromRgb(0x2C, 0x6B, 0xFF),
            Color.FromRgb(0x6C, 0xCC, 0xFF),
            new Point(0, 0),
            new Point(1, 1));
        brush.Freeze();
        return brush;
    }
}
