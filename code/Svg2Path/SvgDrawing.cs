// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using GCodePlotter.Text2Path;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace GCodePlotter.Svg2Path
{
    public class SvgColorInfo
    {
        /// <summary>
        /// Color in the form "#RRGGBB"
        /// </summary>
        public string ColorHex { get; set; }

        public int ShapeCount { get; set; }
    }

    /// <summary>
    /// The plottable content of a SVG file
    /// </summary>
    public class SvgDrawing
    {
        /// <summary>
        /// Curves are split into straight lines of this maximum length
        /// </summary>
        private const double MaxSegmentLengthMillimeters = 0.5;

        private Rect? bounds;

        public string FilePath { get; set; }

        public IReadOnlyList<SvgShape> Shapes { get; }

        /// <summary>
        /// All colors used in the drawing, in order of their first appearance
        /// </summary>
        public IReadOnlyList<SvgColorInfo> Colors { get; }

        public SvgDrawing(IEnumerable<SvgShape> shapes)
        {
            this.Shapes = shapes.ToList();
            this.Colors = this.Shapes
                .GroupBy(s => s.ColorHex)
                .Select(g => new SvgColorInfo { ColorHex = g.Key, ShapeCount = g.Count() })
                .ToList();
        }

        /// <summary>
        /// Bounding box of all shapes (of all colors) in SVG document coordinates
        /// </summary>
        public Rect Bounds => this.bounds ?? (this.bounds = this.CalculateBounds()).Value;

        /// <summary>
        /// Creates the plot paths of the shapes with the given colors, scaled to fit into the given area and centered.
        /// The fitting is always calculated with all colors, so plotting the colors one after another with different pens results in congruent drawings.
        /// </summary>
        public IEnumerable<PlotPath> CreatePlotPaths(double areaWidthMillimeters, double areaHeightMillimeters, ICollection<string> colorsToPlot, int rotationDegrees = 0)
        {
            var rotation = Matrix.Identity;
            rotation.Rotate(NormalizeRotation(rotationDegrees));
            var bounds = this.Bounds;
            if (bounds.IsEmpty || colorsToPlot == null || colorsToPlot.Count == 0) yield break;
            bounds.Transform(rotation); // exact for multiples of 90°

            var scaleX = bounds.Width > 0 ? areaWidthMillimeters / bounds.Width : double.PositiveInfinity;
            var scaleY = bounds.Height > 0 ? areaHeightMillimeters / bounds.Height : double.PositiveInfinity;
            var scale = Math.Min(scaleX, scaleY);
            if (double.IsInfinity(scale)) scale = 1;

            var offsetX = (areaWidthMillimeters - bounds.Width * scale) / 2 - bounds.X * scale;
            var offsetY = (areaHeightMillimeters - bounds.Height * scale) / 2 - bounds.Y * scale;
            var matrix = rotation * new Matrix(scale, 0, 0, scale, offsetX, offsetY);

            foreach (var shape in this.Shapes)
            {
                if (!colorsToPlot.Contains(shape.ColorHex)) continue;
                foreach (var subPath in shape.SubPaths)
                {
                    var points = subPath.Transform(matrix).Flatten(MaxSegmentLengthMillimeters);
                    if (points.Count < 2) continue;
                    yield return new PlotPath
                    {
                        ColorHex = shape.ColorHex,
                        Points = points.Select(p => new PlotPoint { X = p.X, Y = p.Y }).ToArray(),
                    };
                }
            }
        }

        /// <summary>
        /// Rounds to a multiple of 90° in the range 0..270
        /// </summary>
        public static int NormalizeRotation(int degrees) => ((int)Math.Round(degrees / 90d) * 90 % 360 + 360) % 360;

        private Rect CalculateBounds()
        {
            // rough bounds by the control points to get a suitable flattening precision for the exact bounds
            var rough = Rect.Empty;
            foreach (var point in this.Shapes.SelectMany(s => s.SubPaths).SelectMany(p => p.ControlPoints())) rough.Union(point);
            if (rough.IsEmpty) return rough;

            var precision = Math.Max(Math.Sqrt(rough.Width * rough.Width + rough.Height * rough.Height) / 2000d, 1e-9);
            var exact = Rect.Empty;
            foreach (var point in this.Shapes.SelectMany(s => s.SubPaths).SelectMany(p => p.Flatten(precision))) exact.Union(point);
            return exact;
        }
    }
}
