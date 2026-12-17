using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DynamicIsland.Views.Controls;

/// <summary>矢量圆环进度：替代 Python 版 4x/6x 超采样位图。</summary>
public sealed class RingGauge : Control
{
    // Control 默认 Focusable=true，但圆环只是只读指示器，不应抢占 Tab 焦点。
    // 用静态构造函数把默认值改为 false，使所有实例天然退出 Tab 导航链。
    static RingGauge()
    {
        FocusableProperty.OverrideMetadata(typeof(RingGauge),
            new FrameworkPropertyMetadata(false));
    }

    // 画笔只在画刷/粗细变化时重建，避免每次 OnRender 都新分配。
    private Pen? _trackPen;
    private Pen? _accentPen;

    // 圆弧几何体缓存：只有值、圆心或半径实际变化时才重建并冻结，
    // OnRender 因画笔/布局重绘复用时不再每帧新建 StreamGeometry 与上下文。
    private StreamGeometry? _arcGeometry;
    private double _geometryValue = double.NaN;
    private double _geometryRadius = double.NaN;
    private Point _geometryCenter;
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(2.2, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Brush AccentBrush
    {
        get => (Brush)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public double Thickness
    {
        get => (double)GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0)
        {
            return;
        }

        double radius = (size - Thickness) / 2;
        Point center = new(ActualWidth / 2, ActualHeight / 2);
        Pen trackPen = GetOrCreatePen(TrackBrush, Thickness, ref _trackPen);
        drawingContext.DrawEllipse(null, trackPen, center, radius, radius);

        double value = double.IsNaN(Value) ? 0 : Math.Clamp(Value, 0, 1);
        if (value <= 0.001)
        {
            return;
        }

        StreamGeometry geometry = GetOrCreateArcGeometry(value, radius, center);
        Pen accentPen = GetOrCreatePen(AccentBrush, Thickness, ref _accentPen);
        drawingContext.DrawGeometry(null, accentPen, geometry);
    }

    private StreamGeometry GetOrCreateArcGeometry(double value, double radius, Point center)
    {
        if (_arcGeometry is not null
            && _geometryValue == value
            && _geometryRadius == radius
            && _geometryCenter == center)
        {
            return _arcGeometry;
        }

        // 满值时留 0.01 度缺口，避免起终点重合导致圆弧消失。
        double sweep = value * 359.99;
        Point start = PointAt(center, radius, -90);
        Point end = PointAt(center, radius, -90 + sweep);

        StreamGeometry geometry = new();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(start, false, false);
            context.ArcTo(end, new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }

        geometry.Freeze();
        _arcGeometry = geometry;
        _geometryValue = value;
        _geometryRadius = radius;
        _geometryCenter = center;
        return geometry;
    }

    private static Pen GetOrCreatePen(Brush brush, double thickness, ref Pen? cache)
    {
        if (cache is null || cache.Thickness != thickness || !ReferenceEquals(cache.Brush, brush))
        {
            Pen pen = new(brush, thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            if (brush.IsFrozen)
            {
                pen.Freeze();
            }

            cache = pen;
        }

        return cache;
    }

    private static Point PointAt(Point center, double radius, double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
    }
}
