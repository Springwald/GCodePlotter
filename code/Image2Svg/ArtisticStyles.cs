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
using System.Threading;
using System.Windows;

namespace GCodePlotter.Image2Svg
{
    /// <summary>
    /// Artistic drawing styles that follow the shapes of the image with long lines:
    /// contour lines (iso lines of the darkness), flow lines (following the edges) and a sketch combining both.
    /// </summary>
    internal static class ArtisticStyles
    {
        public static void Draw(ConversionResult result, ImageToSvgSettings s, Func<double, double, double> dark, CancellationToken ct)
        {
            var grid = DarknessGrid.Create(result.WidthMm, result.HeightMm, dark, s.SmoothingMm, ct);
            var paths = new List<Point[]>();

            if (s.Style == DrawStyle.Contours || s.Style == DrawStyle.Sketch)
            {
                var levels = s.Style == DrawStyle.Sketch ? Math.Max(2, s.ContourLevels / 2) : s.ContourLevels;
                paths.AddRange(Contours(grid, s, levels, ct));
            }
            if (s.Style == DrawStyle.FlowLines || s.Style == DrawStyle.Sketch)
            {
                var spacing = s.Style == DrawStyle.Sketch ? s.LineSpacingMm * 1.5 : s.LineSpacingMm;
                paths.AddRange(FlowLines(grid, s, spacing, ct));
            }

            if (s.FillDarkAreas) paths.AddRange(HatchFill(grid, s, ct));

            result.Paths.AddRange(paths);
        }

        #region hatch fill

        /// <summary>
        /// Hatches dark areas (based on the smoothed image, so the hatching follows the simplified shapes).
        /// Each darker level adds a layer with another angle.
        /// </summary>
        private static List<Point[]> HatchFill(DarknessGrid g, ImageToSvgSettings s, CancellationToken ct)
        {
            var paths = new List<Point[]>();
            double w = g.Width, h = g.Height;
            var spacing = s.HatchSpacingMm;
            var step = Math.Min(0.25, spacing / 2);
            var minLength = spacing;
            var diag = Math.Sqrt(w * w + h * h) / 2;
            double cx = w / 2, cy = h / 2;
            var angles = new[] { 30.0, 120.0, 75.0, 165.0 };
            var layers = Math.Clamp(s.HatchLayers, 1, 4);

            for (int layer = 0; layer < layers; layer++)
            {
                // the lightest areas are left to the outlines, hatching starts at medium darkness
                var threshold = 0.3 + 0.7 * layer / layers;
                threshold = s.WhiteThreshold + (1 - s.WhiteThreshold) * threshold;
                var angle = angles[layer] * Math.PI / 180;
                double dx = Math.Cos(angle), dy = Math.Sin(angle);
                double nx = -dy, ny = dx;
                var reverse = false;

                for (var t = -diag + spacing * layer / layers; t <= diag; t += spacing)
                {
                    ct.ThrowIfCancellationRequested();
                    var runs = new List<Point[]>();
                    Point? start = null;
                    var last = default(Point);
                    for (var sv = -diag; sv <= diag; sv += step)
                    {
                        var p = new Point(cx + sv * dx + t * nx, cy + sv * dy + t * ny);
                        var inside = p.X >= 0 && p.X <= w && p.Y >= 0 && p.Y <= h;
                        if (inside && g.Sample(p.X, p.Y) > threshold)
                        {
                            start ??= p;
                            last = p;
                        }
                        else if (start != null)
                        {
                            if ((last - start.Value).Length >= minLength) runs.Add(new[] { start.Value, last });
                            start = null;
                        }
                    }
                    if (start != null && (last - start.Value).Length >= minLength) runs.Add(new[] { start.Value, last });
                    if (reverse)
                    {
                        runs.Reverse();
                        foreach (var run in runs) Array.Reverse(run);
                    }
                    paths.AddRange(runs);
                    if (runs.Count > 0) reverse = !reverse;
                }
            }
            return paths;
        }

        #endregion

        #region contour lines

        private static IEnumerable<Point[]> Contours(DarknessGrid g, ImageToSvgSettings s, int levelCount, CancellationToken ct)
        {
            var minLength = Math.Max(1, s.LineSpacingMm);
            levelCount = Math.Max(1, levelCount);
            for (int k = 1; k <= levelCount; k++)
            {
                var level = s.WhiteThreshold + (1 - s.WhiteThreshold) * (k - 0.5) / levelCount;
                foreach (var line in TraceLevel(g, level, ct))
                {
                    var smooth = Simplify(Chaikin(Chaikin(line)), 0.05);
                    if (Length(smooth) >= minLength) yield return smooth;
                }
            }
        }

        /// <summary>
        /// Marching squares: creates iso lines for the given level and joins the segments to long polylines
        /// </summary>
        private static List<Point[]> TraceLevel(DarknessGrid g, double level, CancellationToken ct)
        {
            int nx = g.Nx, ny = g.Ny;
            int H(int i, int j) => (j * nx + i) * 2;      // horizontal edge (i,j)-(i+1,j)
            int V(int i, int j) => (j * nx + i) * 2 + 1;  // vertical edge (i,j)-(i,j+1)

            var neighbours = new Dictionary<int, List<int>>();
            var positions = new Dictionary<int, Point>();

            Point EdgePoint(int id)
            {
                if (positions.TryGetValue(id, out var p)) return p;
                var cell = id / 2;
                int i = cell % nx, j = cell / nx;
                double a = g.Get(i, j), b = (id % 2 == 0) ? g.Get(i + 1, j) : g.Get(i, j + 1);
                var t = Math.Abs(b - a) < 1e-9 ? 0.5 : Math.Clamp((level - a) / (b - a), 0, 1);
                p = id % 2 == 0 ? new Point((i + t) * g.Cell, j * g.Cell) : new Point(i * g.Cell, (j + t) * g.Cell);
                positions[id] = p;
                return p;
            }

            void Link(int a, int b)
            {
                if (!neighbours.TryGetValue(a, out var la)) neighbours[a] = la = new List<int>(2);
                if (!neighbours.TryGetValue(b, out var lb)) neighbours[b] = lb = new List<int>(2);
                la.Add(b);
                lb.Add(a);
                EdgePoint(a);
                EdgePoint(b);
            }

            for (int j = 0; j < ny - 1; j++)
            {
                ct.ThrowIfCancellationRequested();
                for (int i = 0; i < nx - 1; i++)
                {
                    var c = (g.Get(i, j) >= level ? 8 : 0) | (g.Get(i + 1, j) >= level ? 4 : 0) | (g.Get(i + 1, j + 1) >= level ? 2 : 0) | (g.Get(i, j + 1) >= level ? 1 : 0);
                    int top = H(i, j), right = V(i + 1, j), bottom = H(i, j + 1), left = V(i, j);
                    switch (c)
                    {
                        case 1: case 14: Link(left, bottom); break;
                        case 2: case 13: Link(bottom, right); break;
                        case 3: case 12: Link(left, right); break;
                        case 4: case 11: Link(top, right); break;
                        case 6: case 9: Link(top, bottom); break;
                        case 7: case 8: Link(left, top); break;
                        case 5: Link(left, top); Link(bottom, right); break;
                        case 10: Link(top, right); Link(left, bottom); break;
                    }
                }
            }

            // join segments: open chains first, then closed loops
            var lines = new List<Point[]>();
            var visited = new HashSet<int>();
            foreach (var start in neighbours.Keys.OrderBy(k => neighbours[k].Count == 1 ? 0 : 1).ToList())
            {
                if (visited.Contains(start)) continue;
                var line = new List<Point> { positions[start] };
                visited.Add(start);
                var current = start;
                while (true)
                {
                    var next = neighbours[current].FirstOrDefault(n => !visited.Contains(n), -1);
                    if (next < 0)
                    {
                        if (neighbours[current].Contains(start) && line.Count > 2) line.Add(positions[start]); // close loop
                        break;
                    }
                    visited.Add(next);
                    line.Add(positions[next]);
                    current = next;
                }
                if (line.Count >= 2) lines.Add(line.ToArray());
            }
            return lines;
        }

        #endregion

        #region flow lines

        /// <summary>
        /// Long lines following the edges / shapes of the image. Density depends on the darkness.
        /// </summary>
        private static List<Point[]> FlowLines(DarknessGrid g, ImageToSvgSettings s, double spacing, CancellationToken ct)
        {
            var field = g.CreateFlowField(Math.Max(s.SmoothingMm * 2, spacing * 2));
            var occupied = new SpatialHash(spacing);
            var lines = new List<Point[]>();
            var step = Math.Max(g.Cell, spacing * 0.4);
            var maxSeparation = spacing * 6;
            double Separation(double d) => Math.Min(maxSeparation, spacing / (0.1 + d));

            var random = new Random(42);
            var seedCount = (int)(g.Width * g.Height / (spacing * spacing) * 1.5);
            for (int n = 0; n < seedCount; n++)
            {
                if (n % 200 == 0) ct.ThrowIfCancellationRequested();
                var seed = new Point(random.NextDouble() * g.Width, random.NextDouble() * g.Height);
                var d = g.Sample(seed.X, seed.Y);
                if (d < s.WhiteThreshold || occupied.HasPointNear(seed, Separation(d))) continue;

                var forward = Trace(seed, 1);
                var backward = Trace(seed, -1);
                backward.Reverse();
                backward.Add(seed);
                backward.AddRange(forward);
                var line = backward.ToArray();
                if (line.Length < 3 || Length(line) < spacing * 3) continue;

                line = Simplify(line, 0.05);
                foreach (var p in backward) occupied.Add(p);
                lines.Add(line);
            }
            return lines;

            List<Point> Trace(Point start, int sign)
            {
                var points = new List<Point>();
                var dir = field(start.X, start.Y) * sign;
                var p = start;
                double length = 0;
                while (length < s.MaxLineLengthMm / 2)
                {
                    var next = p + dir * step;
                    if (next.X < 0 || next.Y < 0 || next.X > g.Width || next.Y > g.Height) break;
                    var d = g.Sample(next.X, next.Y);
                    if (d < s.WhiteThreshold) break;
                    if (occupied.HasPointNear(next, Separation(d) * 0.5)) break;

                    var newDir = field(next.X, next.Y);
                    var dot = newDir.X * dir.X + newDir.Y * dir.Y;
                    if (dot < 0) { newDir = -newDir; dot = -dot; }
                    if (dot < 0.5) break; // too sharp turn
                    dir = newDir;
                    points.Add(next);
                    p = next;
                    length += step;
                }
                return points;
            }
        }

        private class SpatialHash
        {
            private readonly double cellSize;
            private readonly Dictionary<long, List<Point>> cells = new Dictionary<long, List<Point>>();

            public SpatialHash(double cellSize) => this.cellSize = cellSize;

            private static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;

            public void Add(Point p)
            {
                var key = Key((int)Math.Floor(p.X / cellSize), (int)Math.Floor(p.Y / cellSize));
                if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<Point>();
                list.Add(p);
            }

            public bool HasPointNear(Point p, double radius)
            {
                var r2 = radius * radius;
                int x0 = (int)Math.Floor((p.X - radius) / cellSize), x1 = (int)Math.Floor((p.X + radius) / cellSize);
                int y0 = (int)Math.Floor((p.Y - radius) / cellSize), y1 = (int)Math.Floor((p.Y + radius) / cellSize);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        if (cells.TryGetValue(Key(x, y), out var list))
                            foreach (var q in list)
                                if ((q - p).LengthSquared < r2) return true;
                return false;
            }
        }

        #endregion

        #region darkness grid

        private class DarknessGrid
        {
            public int Nx, Ny;
            public double Cell, Width, Height;
            public double[] Values;

            public static DarknessGrid Create(double width, double height, Func<double, double, double> dark, double smoothingMm, CancellationToken ct)
            {
                var cell = Math.Max(0.4, Math.Sqrt(width * height / 1_000_000));
                var g = new DarknessGrid { Cell = cell, Width = width, Height = height, Nx = (int)(width / cell) + 1, Ny = (int)(height / cell) + 1 };
                g.Values = new double[g.Nx * g.Ny];
                for (int j = 0; j < g.Ny; j++)
                {
                    ct.ThrowIfCancellationRequested();
                    for (int i = 0; i < g.Nx; i++) g.Values[j * g.Nx + i] = dark(Math.Min(i * cell, width), Math.Min(j * cell, height));
                }
                Blur(g.Values, g.Nx, g.Ny, (int)Math.Round(smoothingMm / cell));
                return g;
            }

            public double Get(int i, int j) => this.Values[Math.Clamp(j, 0, Ny - 1) * Nx + Math.Clamp(i, 0, Nx - 1)];

            public double Sample(double x, double y)
            {
                var fx = Math.Clamp(x / Cell, 0, Nx - 1);
                var fy = Math.Clamp(y / Cell, 0, Ny - 1);
                int i = (int)fx, j = (int)fy;
                double tx = fx - i, ty = fy - j;
                return (Get(i, j) * (1 - tx) + Get(i + 1, j) * tx) * (1 - ty) + (Get(i, j + 1) * (1 - tx) + Get(i + 1, j + 1) * tx) * ty;
            }

            /// <summary>
            /// Direction field along the edges (perpendicular to the smoothed gradient, using the structure tensor)
            /// </summary>
            public Func<double, double, Vector> CreateFlowField(double smoothingMm)
            {
                var n = Nx * Ny;
                var jxx = new double[n];
                var jyy = new double[n];
                var jxy = new double[n];
                for (int j = 0; j < Ny; j++)
                    for (int i = 0; i < Nx; i++)
                    {
                        var gx = (Get(i + 1, j) - Get(i - 1, j)) / (2 * Cell);
                        var gy = (Get(i, j + 1) - Get(i, j - 1)) / (2 * Cell);
                        var idx = j * Nx + i;
                        jxx[idx] = gx * gx + 1e-6; // slight bias for flat areas
                        jyy[idx] = gy * gy;
                        jxy[idx] = gx * gy;
                    }
                var radius = (int)Math.Round(smoothingMm / Cell);
                Blur(jxx, Nx, Ny, radius);
                Blur(jyy, Nx, Ny, radius);
                Blur(jxy, Nx, Ny, radius);

                var dirs = new Vector[n];
                for (int idx = 0; idx < n; idx++)
                {
                    var angle = 0.5 * Math.Atan2(2 * jxy[idx], jxx[idx] - jyy[idx]) + Math.PI / 2;
                    dirs[idx] = new Vector(Math.Cos(angle), Math.Sin(angle));
                }
                return (x, y) =>
                {
                    var i = Math.Clamp((int)Math.Round(x / Cell), 0, Nx - 1);
                    var j = Math.Clamp((int)Math.Round(y / Cell), 0, Ny - 1);
                    return dirs[j * Nx + i];
                };
            }

            /// <summary>
            /// 3 passes of a separable box blur (approximates a gaussian blur)
            /// </summary>
            private static void Blur(double[] values, int nx, int ny, int radius)
            {
                if (radius < 1) return;
                var temp = new double[Math.Max(nx, ny)];
                for (int pass = 0; pass < 3; pass++)
                {
                    for (int j = 0; j < ny; j++) BlurLine(values, j * nx, 1, nx, radius, temp);
                    for (int i = 0; i < nx; i++) BlurLine(values, i, nx, ny, radius, temp);
                }
            }

            private static void BlurLine(double[] values, int offset, int stride, int count, int radius, double[] temp)
            {
                for (int k = 0; k < count; k++) temp[k] = values[offset + k * stride];
                double sum = 0;
                for (int k = -radius; k <= radius; k++) sum += temp[Math.Clamp(k, 0, count - 1)];
                for (int k = 0; k < count; k++)
                {
                    values[offset + k * stride] = sum / (2 * radius + 1);
                    sum += temp[Math.Min(k + radius + 1, count - 1)] - temp[Math.Max(k - radius, 0)];
                }
            }
        }

        #endregion

        #region path helpers

        private static double Length(Point[] path)
        {
            double length = 0;
            for (int i = 1; i < path.Length; i++) length += (path[i] - path[i - 1]).Length;
            return length;
        }

        /// <summary>
        /// Chaikin corner cutting for smooth, organic lines
        /// </summary>
        private static Point[] Chaikin(Point[] points)
        {
            if (points.Length < 3) return points;
            var closed = points[0] == points[^1];
            var result = new List<Point>(points.Length * 2);
            if (!closed) result.Add(points[0]);
            for (int i = 0; i < points.Length - 1; i++)
            {
                Point a = points[i], b = points[i + 1];
                result.Add(new Point(0.75 * a.X + 0.25 * b.X, 0.75 * a.Y + 0.25 * b.Y));
                result.Add(new Point(0.25 * a.X + 0.75 * b.X, 0.25 * a.Y + 0.75 * b.Y));
            }
            if (closed) result.Add(result[0]); else result.Add(points[^1]);
            return result.ToArray();
        }

        /// <summary>
        /// Douglas-Peucker simplification (iterative)
        /// </summary>
        private static Point[] Simplify(Point[] points, double tolerance)
        {
            if (points.Length < 3) return points;
            var keep = new bool[points.Length];
            keep[0] = keep[^1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, points.Length - 1));
            while (stack.Count > 0)
            {
                var (first, last) = stack.Pop();
                double maxDist = 0;
                int index = -1;
                var a = points[first];
                var ab = points[last] - a;
                var abLen = ab.Length;
                for (int i = first + 1; i < last; i++)
                {
                    var ap = points[i] - a;
                    var dist = abLen < 1e-9 ? ap.Length : Math.Abs(Vector.CrossProduct(ab, ap)) / abLen;
                    if (dist > maxDist) { maxDist = dist; index = i; }
                }
                if (index >= 0 && maxDist > tolerance)
                {
                    keep[index] = true;
                    stack.Push((first, index));
                    stack.Push((index, last));
                }
            }
            return points.Where((p, i) => keep[i]).ToArray();
        }

        /// <summary>
        /// Joins (already sorted) paths to one continuous line if one ends near the start of the next one
        /// </summary>
        internal static List<Point[]> JoinPaths(List<Point[]> paths, double maxDistance)
        {
            var result = new List<Point[]>(paths.Count);
            List<Point> current = null;
            var max2 = maxDistance * maxDistance;
            foreach (var path in paths)
            {
                if (current != null && (path[0] - current[^1]).LengthSquared <= max2)
                {
                    current.AddRange(path.Skip(1));
                    continue;
                }
                if (current != null) result.Add(current.ToArray());
                current = new List<Point>(path);
            }
            if (current != null) result.Add(current.ToArray());
            return result;
        }

        /// <summary>
        /// Greedy nearest neighbour ordering to reduce pen up travel
        /// </summary>
        internal static List<Point[]> SortPaths(List<Point[]> paths, CancellationToken ct)
        {
            var result = new List<Point[]>(paths.Count);
            var remaining = new List<Point[]>(paths);
            var position = new Point(0, 0);
            while (remaining.Count > 0)
            {
                if (result.Count % 100 == 0) ct.ThrowIfCancellationRequested();
                int best = 0;
                bool reverse = false;
                double bestDist = double.MaxValue;
                for (int i = 0; i < remaining.Count; i++)
                {
                    var ds = (remaining[i][0] - position).LengthSquared;
                    var de = (remaining[i][^1] - position).LengthSquared;
                    if (ds < bestDist) { bestDist = ds; best = i; reverse = false; }
                    if (de < bestDist) { bestDist = de; best = i; reverse = true; }
                }
                var path = remaining[best];
                remaining[best] = remaining[^1];
                remaining.RemoveAt(remaining.Count - 1);
                if (reverse) path = path.Reverse().ToArray();
                result.Add(path);
                position = path[^1];
            }
            return result;
        }

        #endregion
    }
}
