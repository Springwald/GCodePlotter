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
using System.Globalization;
using System.Windows;

namespace GCodePlotter.Svg2Path
{
    /// <summary>
    /// Parses the "d" attribute of a SVG path element (M, L, H, V, C, S, Q, T, A, Z - absolute and relative)
    /// </summary>
    public static class SvgPathDataParser
    {
        private const string Commands = "MmZzLlHhVvCcSsQqTtAa";

        public static List<SvgSubPath> Parse(string data)
        {
            var result = new List<SvgSubPath>();
            if (string.IsNullOrWhiteSpace(data)) return result;

            var reader = new Tokenizer(data);
            SvgSubPath subPath = null;
            var current = new Point();
            var subPathStart = new Point();
            Point? lastCubicControl = null;
            Point? lastQuadControl = null;
            char command = '\0';

            void EnsureSubPath()
            {
                if (subPath != null) return;
                subPath = new SvgSubPath { Start = current };
                result.Add(subPath);
            }

            try
            {
                while (true)
                {
                    reader.SkipSeparators();
                    if (reader.End) break;
                    var c = reader.Peek();
                    if (Commands.IndexOf(c) >= 0)
                    {
                        command = c;
                        reader.Advance();
                    }
                    else if (command == '\0' || command == 'Z' || command == 'z')
                    {
                        break; // invalid data: render up to the error
                    }

                    var relative = char.IsLower(command);
                    var origin = relative ? current : new Point();
                    Point? newCubicControl = null;
                    Point? newQuadControl = null;

                    switch (char.ToUpperInvariant(command))
                    {
                        case 'M':
                            {
                                var p = Offset(reader.ReadPoint(), origin);
                                subPath = new SvgSubPath { Start = p };
                                result.Add(subPath);
                                current = subPathStart = p;
                                command = relative ? 'l' : 'L'; // following coordinate pairs are implicit line-to commands
                                break;
                            }
                        case 'L':
                            {
                                var p = Offset(reader.ReadPoint(), origin);
                                EnsureSubPath();
                                subPath.Segments.Add(SvgSegment.Line(p));
                                current = p;
                                break;
                            }
                        case 'H':
                            {
                                var x = reader.ReadNumber();
                                var p = new Point(relative ? current.X + x : x, current.Y);
                                EnsureSubPath();
                                subPath.Segments.Add(SvgSegment.Line(p));
                                current = p;
                                break;
                            }
                        case 'V':
                            {
                                var y = reader.ReadNumber();
                                var p = new Point(current.X, relative ? current.Y + y : y);
                                EnsureSubPath();
                                subPath.Segments.Add(SvgSegment.Line(p));
                                current = p;
                                break;
                            }
                        case 'C':
                            {
                                var c1 = Offset(reader.ReadPoint(), origin);
                                var c2 = Offset(reader.ReadPoint(), origin);
                                var p = Offset(reader.ReadPoint(), origin);
                                EnsureSubPath();
                                subPath.Segments.Add(SvgSegment.Cubic(c1, c2, p));
                                newCubicControl = c2;
                                current = p;
                                break;
                            }
                        case 'S':
                            {
                                var c1 = lastCubicControl.HasValue ? Reflect(lastCubicControl.Value, current) : current;
                                var c2 = Offset(reader.ReadPoint(), origin);
                                var p = Offset(reader.ReadPoint(), origin);
                                EnsureSubPath();
                                subPath.Segments.Add(SvgSegment.Cubic(c1, c2, p));
                                newCubicControl = c2;
                                current = p;
                                break;
                            }
                        case 'Q':
                            {
                                var q = Offset(reader.ReadPoint(), origin);
                                var p = Offset(reader.ReadPoint(), origin);
                                EnsureSubPath();
                                subPath.Segments.Add(QuadToCubic(current, q, p));
                                newQuadControl = q;
                                current = p;
                                break;
                            }
                        case 'T':
                            {
                                var q = lastQuadControl.HasValue ? Reflect(lastQuadControl.Value, current) : current;
                                var p = Offset(reader.ReadPoint(), origin);
                                EnsureSubPath();
                                subPath.Segments.Add(QuadToCubic(current, q, p));
                                newQuadControl = q;
                                current = p;
                                break;
                            }
                        case 'A':
                            {
                                var rx = reader.ReadNumber();
                                var ry = reader.ReadNumber();
                                var rotation = reader.ReadNumber();
                                var largeArc = reader.ReadFlag();
                                var sweep = reader.ReadFlag();
                                var p = Offset(reader.ReadPoint(), origin);
                                EnsureSubPath();
                                subPath.Segments.AddRange(ArcToCubics(current, rx, ry, rotation, largeArc, sweep, p));
                                current = p;
                                break;
                            }
                        case 'Z':
                            {
                                if (subPath != null && current != subPathStart) subPath.Segments.Add(SvgSegment.Line(subPathStart));
                                current = subPathStart;
                                subPath = null;
                                break;
                            }
                    }

                    lastCubicControl = newCubicControl;
                    lastQuadControl = newQuadControl;
                }
            }
            catch (FormatException)
            {
                // invalid path data: keep everything parsed until the error (like browsers do)
            }

            return result;
        }

        private static Point Offset(Point p, Point origin) => new Point(p.X + origin.X, p.Y + origin.Y);

        private static Point Reflect(Point control, Point center) => new Point(2 * center.X - control.X, 2 * center.Y - control.Y);

        private static SvgSegment QuadToCubic(Point start, Point control, Point end) => SvgSegment.Cubic(
            new Point(start.X + 2d / 3d * (control.X - start.X), start.Y + 2d / 3d * (control.Y - start.Y)),
            new Point(end.X + 2d / 3d * (control.X - end.X), end.Y + 2d / 3d * (control.Y - end.Y)),
            end);

        /// <summary>
        /// Converts an elliptical arc to cubic bezier segments (see SVG spec, appendix "implementation notes")
        /// </summary>
        public static IEnumerable<SvgSegment> ArcToCubics(Point start, double rx, double ry, double rotationDegrees, bool largeArc, bool sweep, Point end)
        {
            if (start == end) yield break;
            rx = Math.Abs(rx);
            ry = Math.Abs(ry);
            if (rx == 0 || ry == 0)
            {
                yield return SvgSegment.Line(end);
                yield break;
            }

            var phi = rotationDegrees * Math.PI / 180d;
            var cos = Math.Cos(phi);
            var sin = Math.Sin(phi);

            var dx2 = (start.X - end.X) / 2d;
            var dy2 = (start.Y - end.Y) / 2d;
            var x1 = cos * dx2 + sin * dy2;
            var y1 = -sin * dx2 + cos * dy2;

            var lambda = (x1 * x1) / (rx * rx) + (y1 * y1) / (ry * ry);
            if (lambda > 1)
            {
                var scale = Math.Sqrt(lambda);
                rx *= scale;
                ry *= scale;
            }

            var numerator = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1;
            var denominator = rx * rx * y1 * y1 + ry * ry * x1 * x1;
            var coefficient = denominator == 0 ? 0 : Math.Sqrt(Math.Max(0, numerator / denominator));
            if (largeArc == sweep) coefficient = -coefficient;

            var cxp = coefficient * rx * y1 / ry;
            var cyp = -coefficient * ry * x1 / rx;
            var cx = cos * cxp - sin * cyp + (start.X + end.X) / 2d;
            var cy = sin * cxp + cos * cyp + (start.Y + end.Y) / 2d;

            var theta1 = Angle(1, 0, (x1 - cxp) / rx, (y1 - cyp) / ry);
            var deltaTheta = Angle((x1 - cxp) / rx, (y1 - cyp) / ry, (-x1 - cxp) / rx, (-y1 - cyp) / ry);
            if (!sweep && deltaTheta > 0) deltaTheta -= 2 * Math.PI;
            else if (sweep && deltaTheta < 0) deltaTheta += 2 * Math.PI;

            var segmentCount = Math.Max(1, (int)Math.Ceiling(Math.Abs(deltaTheta) / (Math.PI / 2) - 1e-9));
            var delta = deltaTheta / segmentCount;
            var k = 4d / 3d * Math.Tan(delta / 4d);

            Point Map(double u, double v) => new Point(cx + rx * u * cos - ry * v * sin, cy + rx * u * sin + ry * v * cos);

            for (int i = 0; i < segmentCount; i++)
            {
                var t1 = theta1 + i * delta;
                var t2 = t1 + delta;
                var cos1 = Math.Cos(t1);
                var sin1 = Math.Sin(t1);
                var cos2 = Math.Cos(t2);
                var sin2 = Math.Sin(t2);
                var c1 = Map(cos1 - k * sin1, sin1 + k * cos1);
                var c2 = Map(cos2 + k * sin2, sin2 - k * cos2);
                var p = i == segmentCount - 1 ? end : Map(cos2, sin2);
                yield return SvgSegment.Cubic(c1, c2, p);
            }
        }

        private static double Angle(double ux, double uy, double vx, double vy) => Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);

        private class Tokenizer
        {
            private readonly string data;
            private int pos;

            public Tokenizer(string data) { this.data = data; }

            public bool End => this.pos >= this.data.Length;

            public char Peek() => this.data[this.pos];

            public void Advance() => this.pos++;

            public void SkipSeparators()
            {
                while (!End && (char.IsWhiteSpace(data[pos]) || data[pos] == ',')) pos++;
            }

            public Point ReadPoint() => new Point(ReadNumber(), ReadNumber());

            public bool ReadFlag()
            {
                SkipSeparators();
                if (End) throw new FormatException("flag expected");
                var c = data[pos];
                if (c != '0' && c != '1') throw new FormatException("flag expected");
                pos++;
                return c == '1';
            }

            public double ReadNumber()
            {
                SkipSeparators();
                var start = pos;
                if (!End && (data[pos] == '+' || data[pos] == '-')) pos++;
                var digits = false;
                while (!End && char.IsDigit(data[pos])) { pos++; digits = true; }
                if (!End && data[pos] == '.')
                {
                    pos++;
                    while (!End && char.IsDigit(data[pos])) { pos++; digits = true; }
                }
                if (!digits)
                {
                    pos = start;
                    throw new FormatException("number expected");
                }
                if (!End && (data[pos] == 'e' || data[pos] == 'E'))
                {
                    var expStart = pos;
                    pos++;
                    if (!End && (data[pos] == '+' || data[pos] == '-')) pos++;
                    if (!End && char.IsDigit(data[pos]))
                    {
                        while (!End && char.IsDigit(data[pos])) pos++;
                    }
                    else
                    {
                        pos = expStart;
                    }
                }
                return double.Parse(data.Substring(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}
