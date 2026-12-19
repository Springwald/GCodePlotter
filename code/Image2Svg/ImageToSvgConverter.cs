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
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GCodePlotter.Image2Svg
{
    public enum DrawStyle { Hatching, SquiggleLines, Spiral, Contours, FlowLines, Sketch }

    public class ImageToSvgSettings
    {
        public DrawStyle Style { get; set; } = DrawStyle.Hatching;
        public double WidthMm { get; set; } = 150;
        public double LineSpacingMm { get; set; } = 1.5;
        public double Brightness { get; set; } = 0;
        public double Contrast { get; set; } = 1;
        public double Gamma { get; set; } = 1;
        public bool Invert { get; set; }
        /// <summary>darkness below this value is treated as white (nothing is drawn)</summary>
        public double WhiteThreshold { get; set; } = 0.05;
        public int HatchLayers { get; set; } = 3;
        public double Amplitude { get; set; } = 1;
        /// <summary>wave cycles per mm at full darkness</summary>
        public double Frequency { get; set; } = 1;
        public double PenWidthMm { get; set; } = 0.3;
        /// <summary>number of darkness levels traced as contour lines</summary>
        public int ContourLevels { get; set; } = 6;
        /// <summary>blur radius to simplify the shapes before tracing</summary>
        public double SmoothingMm { get; set; } = 1;
        /// <summary>maximum length of a single flow line</summary>
        public double MaxLineLengthMm { get; set; } = 80;
        /// <summary>additionally hatch dark areas in the artistic styles</summary>
        public bool FillDarkAreas { get; set; } = true;
        /// <summary>distance between hatch lines in the artistic styles</summary>
        public double HatchSpacingMm { get; set; } = 3;

        /// <summary>
        /// Applies brightness, contrast, gamma and invert to a raw darkness value (0=white, 1=black)
        /// </summary>
        public double AdjustDarkness(double rawDarkness)
        {
            var v = 1 - rawDarkness;
            v += this.Brightness;
            v = (v - 0.5) * this.Contrast + 0.5;
            v = Math.Clamp(v, 0, 1);
            v = Math.Pow(v, this.Gamma);
            var d = 1 - v;
            return this.Invert ? 1 - d : d;
        }
    }

    public class ConversionResult
    {
        public List<Point[]> Paths { get; } = new List<Point[]>();
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double TotalLengthMm { get; set; }
    }

    /// <summary>
    /// Grayscale image as darkness values (0=white, 1=black)
    /// </summary>
    public class GrayImage
    {
        private const int MaxSize = 1200;
        private readonly float[] darkness;

        public int Width { get; }
        public int Height { get; }
        public BitmapSource Source { get; }

        private GrayImage(BitmapSource source, int width, int height, float[] darkness)
        {
            this.Source = source;
            this.Width = width;
            this.Height = height;
            this.darkness = darkness;
        }

        public static GrayImage Load(string filePath)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(filePath, UriKind.Absolute);
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.EndInit();
            bitmap.Freeze();

            BitmapSource source = bitmap;
            var scale = Math.Min(1.0, (double)MaxSize / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
            if (scale < 1) source = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));

            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = converted.PixelWidth, h = converted.PixelHeight;
            var pixels = new byte[w * h * 4];
            converted.CopyPixels(pixels, w * 4, 0);

            var darkness = new float[w * h];
            for (int i = 0; i < w * h; i++)
            {
                double b = pixels[i * 4], g = pixels[i * 4 + 1], r = pixels[i * 4 + 2], a = pixels[i * 4 + 3] / 255.0;
                var lum = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
                lum = lum * a + (1 - a); // transparent = white
                darkness[i] = (float)(1 - lum);
            }
            return new GrayImage(bitmap, w, h, darkness);
        }

        /// <summary>
        /// Bilinear sample at normalized coordinates (0..1)
        /// </summary>
        public double Sample(double u, double v)
        {
            var x = Math.Clamp(u, 0, 1) * (this.Width - 1);
            var y = Math.Clamp(v, 0, 1) * (this.Height - 1);
            int x0 = (int)x, y0 = (int)y;
            int x1 = Math.Min(x0 + 1, this.Width - 1), y1 = Math.Min(y0 + 1, this.Height - 1);
            double fx = x - x0, fy = y - y0;
            var top = this.darkness[y0 * this.Width + x0] * (1 - fx) + this.darkness[y0 * this.Width + x1] * fx;
            var bottom = this.darkness[y1 * this.Width + x0] * (1 - fx) + this.darkness[y1 * this.Width + x1] * fx;
            return top * (1 - fy) + bottom * fy;
        }
    }

    /// <summary>
    /// Converts a bitmap into plottable line paths
    /// </summary>
    public static class ImageToSvgConverter
    {
        /// <summary>
        /// paths ending/starting closer than this are joined to one line
        /// </summary>
        private const double JoinDistanceMm = 0.05;

        public static ConversionResult Convert(GrayImage image, ImageToSvgSettings settings, CancellationToken cancellationToken)
        {
            var width = settings.WidthMm;
            var height = width * image.Height / image.Width;
            double Dark(double x, double y) => settings.AdjustDarkness(image.Sample(x / width, y / height));

            var result = new ConversionResult { WidthMm = width, HeightMm = height };
            switch (settings.Style)
            {
                case DrawStyle.Hatching:
                    Hatching(result, settings, Dark, cancellationToken);
                    break;
                case DrawStyle.SquiggleLines:
                    Squiggle(result, settings, Dark, cancellationToken);
                    break;
                case DrawStyle.Spiral:
                    Spiral(result, settings, Dark, cancellationToken);
                    break;
                case DrawStyle.Contours:
                case DrawStyle.FlowLines:
                case DrawStyle.Sketch:
                    ArtisticStyles.Draw(result, settings, Dark, cancellationToken);
                    break;
            }

            // reduce pen lifts: order the paths by proximity and join those meeting at (nearly) the same point
            var joined = ArtisticStyles.JoinPaths(ArtisticStyles.SortPaths(result.Paths, cancellationToken), JoinDistanceMm);
            result.Paths.Clear();
            result.Paths.AddRange(joined);

            double length = 0;
            foreach (var path in result.Paths)
                for (int i = 1; i < path.Length; i++) length += (path[i] - path[i - 1]).Length;
            result.TotalLengthMm = length;
            return result;
        }

        private static void Hatching(ConversionResult result, ImageToSvgSettings s, Func<double, double, double> dark, CancellationToken ct)
        {
            double w = result.WidthMm, h = result.HeightMm;
            var spacing = s.LineSpacingMm;
            var step = Math.Min(0.25, spacing / 2);
            var minLength = spacing * 0.5;
            var diag = Math.Sqrt(w * w + h * h) / 2;
            double cx = w / 2, cy = h / 2;
            var angles = new[] { 45.0, 135.0, 0.0, 90.0 };
            var layers = Math.Clamp(s.HatchLayers, 1, 4);

            for (int layer = 0; layer < layers; layer++)
            {
                var threshold = s.WhiteThreshold + (1 - s.WhiteThreshold) * layer / layers;
                var angle = angles[layer] * Math.PI / 180;
                double dx = Math.Cos(angle), dy = Math.Sin(angle);
                double nx = -dy, ny = dx;
                var reverse = false;

                for (var t = -diag; t <= diag; t += spacing)
                {
                    ct.ThrowIfCancellationRequested();
                    var runs = new List<Point[]>();
                    Point? start = null;
                    var last = default(Point);
                    for (var sv = -diag; sv <= diag; sv += step)
                    {
                        var p = new Point(cx + sv * dx + t * nx, cy + sv * dy + t * ny);
                        var inside = p.X >= 0 && p.X <= w && p.Y >= 0 && p.Y <= h;
                        if (inside && dark(p.X, p.Y) > threshold)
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
                    result.Paths.AddRange(runs);
                    if (runs.Count > 0) reverse = !reverse;
                }
            }
        }

        private static void Squiggle(ConversionResult result, ImageToSvgSettings s, Func<double, double, double> dark, CancellationToken ct)
        {
            double w = result.WidthMm, h = result.HeightMm;
            var spacing = s.LineSpacingMm;
            var step = Math.Min(0.2, 1 / (Math.Max(s.Frequency, 0.01) * 8));
            var steps = (int)Math.Ceiling(w / step);
            var reverse = false;
            var points = new List<Point>();

            for (var y0 = spacing / 2; y0 < h; y0 += spacing)
            {
                ct.ThrowIfCancellationRequested();
                double phase = 0;
                for (int j = 0; j <= steps; j++)
                {
                    var x = Math.Min(j * step, w);
                    if (reverse) x = w - x;
                    var d = dark(x, y0);
                    if (d < s.WhiteThreshold)
                    {
                        Flush(result, points);
                        continue;
                    }
                    var amplitude = spacing * 0.5 * s.Amplitude * d;
                    phase += 2 * Math.PI * s.Frequency * step * d;
                    points.Add(new Point(x, Math.Clamp(y0 + amplitude * Math.Sin(phase), 0, h)));
                }
                Flush(result, points);
                reverse = !reverse;
            }
        }

        private static void Spiral(ConversionResult result, ImageToSvgSettings s, Func<double, double, double> dark, CancellationToken ct)
        {
            double w = result.WidthMm, h = result.HeightMm;
            var spacing = s.LineSpacingMm;
            double cx = w / 2, cy = h / 2;
            var maxRadius = Math.Sqrt(w * w + h * h) / 2;
            var step = Math.Min(0.2, 1 / (Math.Max(s.Frequency, 0.01) * 8));
            var points = new List<Point>();
            double theta = 0, phase = 0;
            int counter = 0;

            while (true)
            {
                if (++counter % 2000 == 0) ct.ThrowIfCancellationRequested();
                var r = spacing * theta / (2 * Math.PI);
                if (r > maxRadius) break;
                double cos = Math.Cos(theta), sin = Math.Sin(theta);
                double x = cx + r * cos, y = cy + r * sin;
                theta += step / Math.Max(r, spacing);

                if (x < 0 || x > w || y < 0 || y > h)
                {
                    Flush(result, points);
                    continue;
                }
                var d = dark(x, y);
                if (d < s.WhiteThreshold)
                {
                    Flush(result, points);
                    continue;
                }
                var amplitude = spacing * 0.5 * s.Amplitude * d;
                phase += 2 * Math.PI * s.Frequency * step * d;
                var rr = r + amplitude * Math.Sin(phase);
                points.Add(new Point(Math.Clamp(cx + rr * cos, 0, w), Math.Clamp(cy + rr * sin, 0, h)));
            }
            Flush(result, points);
        }

        private static void Flush(ConversionResult result, List<Point> points)
        {
            if (points.Count >= 2) result.Paths.Add(points.ToArray());
            points.Clear();
        }

        public static void WriteSvg(ConversionResult result, double penWidthMm, string filePath)
        {
            var c = CultureInfo.InvariantCulture;
            string F(double v) => v.ToString("0.###", c);

            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(result.WidthMm)}mm\" height=\"{F(result.HeightMm)}mm\" viewBox=\"0 0 {F(result.WidthMm)} {F(result.HeightMm)}\">");
            sb.AppendLine($"  <g fill=\"none\" stroke=\"#000000\" stroke-width=\"{F(penWidthMm)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\">");
            foreach (var path in result.Paths)
            {
                sb.Append("    <path d=\"M");
                for (int i = 0; i < path.Length; i++)
                {
                    if (i == 1) sb.Append(" L");
                    sb.Append(' ').Append(F(path[i].X)).Append(' ').Append(F(path[i].Y));
                }
                sb.AppendLine("\"/>");
            }
            sb.AppendLine("  </g>");
            sb.AppendLine("</svg>");
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
