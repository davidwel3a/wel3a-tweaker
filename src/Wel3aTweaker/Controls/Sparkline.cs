using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Wel3aTweaker.Controls
{
    /// <summary>Small live line chart (0–100), newest value on the right, like Task Manager.</summary>
    public class Sparkline : FrameworkElement
    {
        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
            nameof(Stroke), typeof(Brush), typeof(Sparkline), new FrameworkPropertyMetadata(Brushes.Orange, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
            nameof(GridBrush), typeof(Brush), typeof(Sparkline), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
        public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

        public int Capacity { get; set; } = 60;
        private readonly List<double> _values = new List<double>();

        public void Push(double v)
        {
            _values.Add(Math.Max(0, Math.Min(100, v)));
            if (_values.Count > Capacity) _values.RemoveAt(0);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            var gridPen = new Pen(GridBrush, 1);
            gridPen.Freeze();
            for (int k = 1; k < 4; k++)
            {
                double y = Math.Round(h * k / 4) + 0.5;
                dc.DrawLine(gridPen, new Point(0, y), new Point(w, y));
            }

            if (_values.Count < 2) return;
            double step = w / (Capacity - 1);
            double x0 = w - step * (_values.Count - 1);
            Point P(int i) => new Point(x0 + i * step, h - 1 - _values[i] / 100.0 * (h - 2));

            var area = new StreamGeometry();
            using (var c = area.Open())
            {
                c.BeginFigure(new Point(x0, h), true, true);
                for (int i = 0; i < _values.Count; i++) c.LineTo(P(i), false, true);
                c.LineTo(new Point(w, h), false, true);
            }
            area.Freeze();

            var line = new StreamGeometry();
            using (var c = line.Open())
            {
                c.BeginFigure(P(0), false, false);
                for (int i = 1; i < _values.Count; i++) c.LineTo(P(i), true, true);
            }
            line.Freeze();

            var fill = Stroke.Clone();
            fill.Opacity = 0.10;
            fill.Freeze();
            dc.DrawGeometry(fill, null, area);
            var pen = new Pen(Stroke, 1.5) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, line);
        }
    }
}
