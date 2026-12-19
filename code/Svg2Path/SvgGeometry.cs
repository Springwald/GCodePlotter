// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace GCodePlotter.Svg2Path
{
    /// <summary>
    /// A straight line or cubic bezier segment. The start point is the end point of the previous segment.
    /// </summary>
    public class SvgSegment
    {
        public bool IsLine { get; private set; }
        public Point Control1 { get; private set; }
        public Point Control2 { get; private set; }
        public Point End { get; private set; }

        public static SvgSegment Line(Point end) => new SvgSegment { IsLine = true, End = end, Control1 = end, Control2 = end };

        public static SvgSegment Cubic(Point control1, Point control2, Point end) => new SvgSegment { IsLine = false, Control1 = control1, Control2 = control2, End = end };

        public SvgSegment Transform(Matrix matrix) => new SvgSegment
        {
            IsLine = this.IsLine,
            Control1 = matrix.Transform(this.Control1),
            Control2 = matrix.Transform(this.Control2),
            End = matrix.Transform(this.End),
        };
    }

    /// <summary>
    /// A continuous figure of segments (between two "move to" commands)
    /// </summary>
    public class SvgSubPath
    {
        public Point Start { get; set; }

        public List<SvgSegment> Segments { get; } = new List<SvgSegment>();

        public SvgSubPath Transform(Matrix matrix)
        {
            var result = new SvgSubPath { Start = matrix.Transform(this.Start) };
            result.Segments.AddRange(this.Segments.Select(s => s.Transform(matrix)));
            return result;
        }

        public IEnumerable<Point> ControlPoints()
        {
            yield return this.Start;
            foreach (var segment in this.Segments)
            {
                if (!segment.IsLine)
                {
                    yield return segment.Control1;
                    yield return segment.Control2;
                }
                yield return segment.End;
            }
        }

        /// <summary>
        /// Converts the curves to a polyline. Curves are split into pieces of at most the given length.
        /// </summary>
        public List<Point> Flatten(double maxSegmentLength)
        {
            var points = new List<Point> { this.Start };
            var current = this.Start;
            foreach (var segment in this.Segments)
            {
                if (segment.IsLine)
                {
                    AddPoint(points, segment.End);
                }
                else
                {
                    var length = Distance(current, segment.Control1) + Distance(segment.Control1, segment.Control2) + Distance(segment.Control2, segment.End);
                    var steps = (int)Math.Min(1000, Math.Max(1, Math.Ceiling(length / maxSegmentLength)));
                    for (int i = 1; i <= steps; i++)
                    {
                        AddPoint(points, Bezier(current, segment.Control1, segment.Control2, segment.End, (double)i / steps));
                    }
                }
                current = segment.End;
            }
            return points;
        }

        private static void AddPoint(List<Point> points, Point point)
        {
            if (points[points.Count - 1] != point) points.Add(point);
        }

        private static double Distance(Point a, Point b) => (b - a).Length;

        private static Point Bezier(Point p0, Point p1, Point p2, Point p3, double t)
        {
            var u = 1 - t;
            var a = u * u * u;
            var b = 3 * u * u * t;
            var c = 3 * u * t * t;
            var d = t * t * t;
            return new Point(
                a * p0.X + b * p1.X + c * p2.X + d * p3.X,
                a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
        }
    }

    /// <summary>
    /// A drawable SVG element (path, rect, circle...) in document coordinates with its plot color
    /// </summary>
    public class SvgShape
    {
        /// <summary>
        /// Color in the form "#RRGGBB"
        /// </summary>
        public string ColorHex { get; set; }

        public List<SvgSubPath> SubPaths { get; set; } = new List<SvgSubPath>();
    }
}
