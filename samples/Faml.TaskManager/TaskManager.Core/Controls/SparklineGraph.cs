using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace TaskManager.Core.Controls;

/// <summary>Lightweight history graph drawn in OnRender (no visual tree per sample).</summary>
public sealed class SparklineGraph : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double>), typeof(SparklineGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnValuesChanged));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(SparklineGraph),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(nameof(Capacity), typeof(int), typeof(SparklineGraph),
        new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(SparklineGraph),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SparklineGraph)d)._pen = null));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(SparklineGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(SparklineGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SparklineGraph)d)._gridPen = null));

    private Pen? _pen, _gridPen;
    private readonly EventHandler _changed;

    public SparklineGraph() => _changed = (_, _) => InvalidateVisual();

    // A SampleHistory is bound once and announces new samples itself: redraw without a new collection per tick.
    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var graph = (SparklineGraph)d;
        if (e.OldValue is TaskManager.Core.ViewModels.SampleHistory oldHistory) oldHistory.Changed -= graph._changed;
        if (e.NewValue is TaskManager.Core.ViewModels.SampleHistory newHistory) newHistory.Changed += graph._changed;
    }

    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public int Capacity { get => (int)GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        if (GridBrush != null)
        {
            _gridPen ??= Freeze(new Pen(GridBrush, 1));
            for (int i = 1; i < 4; i++) { double y = Math.Round(h * i / 4) + 0.5; dc.DrawLine(_gridPen, new Point(0, y), new Point(w, y)); }
            for (int i = 1; i < 6; i++) { double x = Math.Round(w * i / 6) + 0.5; dc.DrawLine(_gridPen, new Point(x, 0), new Point(x, h)); }
        }
        var values = Values;
        if (values == null || values.Count < 2) return;
        int capacity = values is TaskManager.Core.ViewModels.SampleHistory history ? history.Capacity : Capacity;
        double max = Maximum > 0 ? Maximum : 1, step = w / Math.Max(1, capacity - 1), x0 = w - step * (values.Count - 1);
        var line = new StreamGeometry();
        var area = Fill == null ? null : new StreamGeometry();
        using (var g = line.Open())
        using (var a = area?.Open())
        {
            for (int i = 0; i < values.Count; i++)
            {
                var p = new Point(x0 + step * i, h - Math.Clamp(values[i] / max, 0, 1) * (h - 1));
                if (i == 0) { g.BeginFigure(p, false, false); a?.BeginFigure(new Point(p.X, h), true, true); a?.LineTo(p, false, false); }
                else { g.LineTo(p, true, true); a?.LineTo(p, false, false); }
            }
            a?.LineTo(new Point(w, h), false, false);
        }
        line.Freeze();
        if (area != null) { area.Freeze(); dc.DrawGeometry(Fill, null, area); }
        _pen ??= Freeze(new Pen(Stroke, 1.5) { LineJoin = PenLineJoin.Round });
        dc.DrawGeometry(null, _pen, line);
    }

    private static Pen Freeze(Pen pen) { pen.Freeze(); return pen; }
}
