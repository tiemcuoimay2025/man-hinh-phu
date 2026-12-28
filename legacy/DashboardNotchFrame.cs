using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SecondScreen
{
    // The island and the miniature in Settings use the same screen-edge profile.
    internal class NotchFrame : Border
    {
        private readonly RectangleGeometry pill = new RectangleGeometry();
        private StreamGeometry dock;
        private double shoulder;

        internal double SetFrame(bool attached, double bodyWidth, double height, double radius)
        {
            // Add the concave corners outside the body, keeping its content width unchanged.
            double side = attached ? ShoulderWidth(height, radius) : 0;
            double width = bodyWidth + side * 2;
            if (Width == width && Height == height && shoulder == side && CornerRadius.BottomLeft == radius)
                return side;
            Width = width;
            Height = height;
            shoulder = side;
            if (attached)
            {
                CornerRadius = new CornerRadius(0, 0, radius, radius);
                dock = DockOutline(width, height, side, radius);
                Clip = dock;
            }
            else
            {
                dock = null;
                CornerRadius = new CornerRadius(radius);
                pill.Rect = new Rect(0, 0, width, height);
                pill.RadiusX = pill.RadiusY = radius;
                Clip = pill;
            }
            return side;
        }

        private static double ShoulderWidth(double height, double radius)
        {
            return Math.Min(height - radius, Math.Min(14, height * .25 + 1));
        }

        internal static Geometry Outline(bool attached, double bodyWidth, double height)
        {
            double radius = Math.Min(23, height / 2);
            if (!attached) return new RectangleGeometry(new Rect(0, 0, bodyWidth, height), radius, radius);
            double side = ShoulderWidth(height, radius);
            return DockOutline(bodyWidth + side * 2, height, side, radius);
        }

        private static StreamGeometry DockOutline(double width, double height, double side, double radius)
        {
            const double k = .5522847498307936; // Quarter-circle cubic control distance.
            double right = width - side;
            double y = height - radius;
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                // An open figure fills to the screen edge without drawing a rim across the top.
                g.BeginFigure(new Point(0, 0), true, false);
                g.BezierTo(new Point(side * k, 0), new Point(side, side * (1 - k)), new Point(side, side), true, true);
                g.LineTo(new Point(side, y), true, true);
                g.BezierTo(new Point(side, y + radius * k), new Point(side + radius * (1 - k), height),
                    new Point(side + radius, height), true, true);
                g.LineTo(new Point(right - radius, height), true, true);
                g.BezierTo(new Point(right - radius * (1 - k), height), new Point(right, y + radius * k),
                    new Point(right, y), true, true);
                g.LineTo(new Point(right, side), true, true);
                g.BezierTo(new Point(right, side * (1 - k)), new Point(width - side * k, 0), new Point(width, 0), true, true);
            }
            path.Freeze();
            return path;
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (dock == null) { base.OnRender(dc); return; }
            // Clip removes the outside half of the stroke, including in transparent windows.
            dc.DrawGeometry(Background, new Pen(BorderBrush, BorderThickness.Left * 2), dock);
        }
    }
}
