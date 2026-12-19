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
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace GCodePlotter.Svg2Path
{
    /// <summary>
    /// Reads the drawable shapes of a SVG file including their colors.
    /// Supported: path, rect, circle, ellipse, line, polyline, polygon, g, use, nested svg,
    /// transforms, presentation attributes, style attributes and simple CSS selectors (.class, #id, tag).
    /// Text, images, clipping and masks are ignored.
    /// </summary>
    public class SvgReader
    {
        private const string DefaultColor = "#000000";
        private const int MaxUseDepth = 20;

        private static readonly string[] InheritedProperties = { "fill", "stroke", "visibility", "color" };
        private static readonly string[] StyleProperties = { "fill", "stroke", "visibility", "color", "display" };

        private static readonly Regex NumberRegex = new Regex(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?", RegexOptions.Compiled);
        private static readonly Regex TransformRegex = new Regex(@"(matrix|translate|scale|rotate|skewX|skewY)\s*\(([^)]*)\)", RegexOptions.Compiled);
        private static readonly Regex LengthRegex = new Regex(@"^\s*([-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?)\s*([a-zA-Z%]*)\s*$", RegexOptions.Compiled);
        private static readonly Regex CssRuleRegex = new Regex(@"([^{}]+)\{([^{}]*)\}", RegexOptions.Compiled);

        private readonly List<SvgShape> shapes = new List<SvgShape>();
        private readonly Dictionary<string, XElement> elementsById = new Dictionary<string, XElement>();
        private readonly List<CssRule> cssRules = new List<CssRule>();
        private double viewportWidth = 100;
        private double viewportHeight = 100;

        public static SvgDrawing ReadFile(string filePath)
        {
            using (var stream = File.OpenRead(filePath))
            {
                var drawing = Read(stream);
                drawing.FilePath = filePath;
                return drawing;
            }
        }

        public static SvgDrawing Read(Stream stream)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using (var xmlReader = XmlReader.Create(stream, settings))
            {
                return new SvgReader().Read(XDocument.Load(xmlReader));
            }
        }

        private SvgDrawing Read(XDocument document)
        {
            var root = document.Root;
            if (root == null || root.Name.LocalName != "svg") throw new InvalidDataException("The file is not a SVG document.");

            foreach (var element in root.DescendantsAndSelf())
            {
                var id = (string)element.Attribute("id");
                if (!string.IsNullOrEmpty(id) && !this.elementsById.ContainsKey(id)) this.elementsById.Add(id, element);
            }

            this.ReadCss(root);
            this.ReadViewport(root);
            this.Traverse(root, Matrix.Identity, new Dictionary<string, string>(), isRoot: true, viaUse: false, useDepth: 0);

            return new SvgDrawing(this.shapes);
        }

        private void ReadViewport(XElement root)
        {
            var viewBox = ParseNumbers((string)root.Attribute("viewBox"));
            if (viewBox.Count == 4 && viewBox[2] > 0 && viewBox[3] > 0)
            {
                this.viewportWidth = viewBox[2];
                this.viewportHeight = viewBox[3];
                return;
            }
            var width = this.ParseLength((string)root.Attribute("width"), 0, 0);
            var height = this.ParseLength((string)root.Attribute("height"), 0, 0);
            if (width > 0) this.viewportWidth = width;
            if (height > 0) this.viewportHeight = height;
        }

        #region traversing

        private void Traverse(XElement element, Matrix parentMatrix, Dictionary<string, string> parentStyle, bool isRoot, bool viaUse, int useDepth)
        {
            var name = element.Name.LocalName;
            if (name == "symbol" && !viaUse) return;

            var style = this.ComputeStyle(element, parentStyle);
            if (style.TryGetValue("display", out var display) && display == "none") return;

            var matrix = ParseTransform((string)element.Attribute("transform")) * parentMatrix;

            switch (name)
            {
                case "svg":
                    if (!isRoot)
                    {
                        matrix = new Matrix(1, 0, 0, 1, this.LengthAttribute(element, "x", this.viewportWidth), this.LengthAttribute(element, "y", this.viewportHeight)) * matrix;
                    }
                    this.TraverseChildren(element, matrix, style, useDepth);
                    break;

                case "g":
                case "a":
                case "switch":
                case "symbol":
                    this.TraverseChildren(element, matrix, style, useDepth);
                    break;

                case "use":
                    {
                        if (useDepth >= MaxUseDepth) return;
                        var href = element.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value;
                        if (string.IsNullOrEmpty(href) || !href.StartsWith("#")) return;
                        if (!this.elementsById.TryGetValue(href.Substring(1), out var target)) return;
                        if (target == element || target.AncestorsAndSelf().Contains(element) || element.Ancestors().Contains(target)) return; // circular reference
                        var useMatrix = new Matrix(1, 0, 0, 1, this.LengthAttribute(element, "x", this.viewportWidth), this.LengthAttribute(element, "y", this.viewportHeight)) * matrix;
                        this.Traverse(target, useMatrix, style, isRoot: false, viaUse: true, useDepth: useDepth + 1);
                        break;
                    }

                case "path":
                    this.AddShape(SvgPathDataParser.Parse((string)element.Attribute("d")), style, matrix, hasFill: true);
                    break;

                case "rect":
                case "circle":
                case "ellipse":
                case "polygon":
                    this.AddShape(SvgPathDataParser.Parse(this.CreatePathData(element)), style, matrix, hasFill: true);
                    break;

                case "polyline":
                    this.AddShape(SvgPathDataParser.Parse(this.CreatePathData(element)), style, matrix, hasFill: true);
                    break;

                case "line":
                    this.AddShape(SvgPathDataParser.Parse(this.CreatePathData(element)), style, matrix, hasFill: false);
                    break;

                    // all other elements (defs, clipPath, mask, marker, pattern, text, image, metadata, ...) are not plotted
            }
        }

        private void TraverseChildren(XElement element, Matrix matrix, Dictionary<string, string> style, int useDepth)
        {
            foreach (var child in element.Elements())
            {
                this.Traverse(child, matrix, style, isRoot: false, viaUse: false, useDepth: useDepth);
            }
        }

        private void AddShape(List<SvgSubPath> subPaths, Dictionary<string, string> style, Matrix matrix, bool hasFill)
        {
            if (subPaths.Count == 0) return;
            if (style.TryGetValue("visibility", out var visibility) && (visibility == "hidden" || visibility == "collapse")) return;

            // the plotter draws outlines: so the stroke color wins, otherwise the fill color is used
            var color = this.ResolveColor(style, "stroke", null);
            if (color == null && hasFill) color = this.ResolveColor(style, "fill", DefaultColor);
            if (color == null) return; // invisible shape

            this.shapes.Add(new SvgShape
            {
                ColorHex = color,
                SubPaths = subPaths.Select(p => p.Transform(matrix)).ToList(),
            });
        }

        #endregion

        #region basic shapes

        private string CreatePathData(XElement element)
        {
            var w = this.viewportWidth;
            var h = this.viewportHeight;
            var diagonal = Math.Sqrt((w * w + h * h) / 2);

            switch (element.Name.LocalName)
            {
                case "rect":
                    {
                        var x = this.LengthAttribute(element, "x", w);
                        var y = this.LengthAttribute(element, "y", h);
                        var width = this.LengthAttribute(element, "width", w);
                        var height = this.LengthAttribute(element, "height", h);
                        if (width <= 0 || height <= 0) return null;
                        var rxAttribute = (string)element.Attribute("rx");
                        var ryAttribute = (string)element.Attribute("ry");
                        var rx = this.ParseLength(rxAttribute, w, 0);
                        var ry = this.ParseLength(ryAttribute, h, 0);
                        if (rxAttribute == null) rx = ry;
                        if (ryAttribute == null) ry = rx;
                        rx = Math.Min(Math.Max(0, rx), width / 2);
                        ry = Math.Min(Math.Max(0, ry), height / 2);
                        if (rx == 0 || ry == 0)
                        {
                            return Format("M{0},{1} H{2} V{3} H{0} Z", x, y, x + width, y + height);
                        }
                        return Format("M{0},{1} H{2} A{4},{5} 0 0 1 {6},{7} V{8} A{4},{5} 0 0 1 {2},{9} H{0} A{4},{5} 0 0 1 {10},{8} V{7} A{4},{5} 0 0 1 {0},{1} Z",
                            x + rx, y, x + width - rx, 0, rx, ry, x + width, y + ry, y + height - ry, y + height, x);
                    }
                case "circle":
                    {
                        var r = this.LengthAttribute(element, "r", diagonal);
                        return Ellipse(this.LengthAttribute(element, "cx", w), this.LengthAttribute(element, "cy", h), r, r);
                    }
                case "ellipse":
                    {
                        var rx = this.LengthAttribute(element, "rx", w);
                        var ry = this.LengthAttribute(element, "ry", h);
                        return Ellipse(this.LengthAttribute(element, "cx", w), this.LengthAttribute(element, "cy", h), rx, ry);
                    }
                case "line":
                    return Format("M{0},{1} L{2},{3}",
                        this.LengthAttribute(element, "x1", w), this.LengthAttribute(element, "y1", h),
                        this.LengthAttribute(element, "x2", w), this.LengthAttribute(element, "y2", h));
                case "polyline":
                case "polygon":
                    {
                        var numbers = ParseNumbers((string)element.Attribute("points"));
                        if (numbers.Count < 4) return null;
                        var data = new StringBuilder("M");
                        for (int i = 0; i + 1 < numbers.Count; i += 2)
                        {
                            data.Append(Format(" {0},{1}", numbers[i], numbers[i + 1]));
                        }
                        if (element.Name.LocalName == "polygon") data.Append(" Z");
                        return data.ToString();
                    }
            }
            return null;
        }

        private static string Ellipse(double cx, double cy, double rx, double ry)
        {
            if (rx <= 0 || ry <= 0) return null;
            return Format("M{0},{1} A{2},{3} 0 1 0 {4},{1} A{2},{3} 0 1 0 {0},{1} Z", cx - rx, cy, rx, ry, cx + rx);
        }

        private static string Format(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

        #endregion

        #region styles and colors

        private Dictionary<string, string> ComputeStyle(XElement element, Dictionary<string, string> parentStyle)
        {
            var style = new Dictionary<string, string>();
            foreach (var property in InheritedProperties)
            {
                if (parentStyle.TryGetValue(property, out var value)) style[property] = value;
            }

            // precedence: presentation attributes < CSS rules < style attribute
            foreach (var property in StyleProperties)
            {
                var value = (string)element.Attribute(property);
                if (value != null) SetStyleValue(style, parentStyle, property, value);
            }

            foreach (var rule in this.cssRules.Where(r => r.Matches(element)))
            {
                foreach (var declaration in rule.Declarations) SetStyleValue(style, parentStyle, declaration.Key, declaration.Value);
            }

            foreach (var declaration in ParseDeclarations((string)element.Attribute("style")))
            {
                SetStyleValue(style, parentStyle, declaration.Key, declaration.Value);
            }

            return style;
        }

        private static void SetStyleValue(Dictionary<string, string> style, Dictionary<string, string> parentStyle, string property, string value)
        {
            value = value.Replace("!important", string.Empty).Trim();
            if (value == "inherit")
            {
                if (parentStyle.TryGetValue(property, out var parentValue)) style[property] = parentValue;
                else style.Remove(property);
                return;
            }
            style[property] = value;
        }

        private static IEnumerable<KeyValuePair<string, string>> ParseDeclarations(string declarations)
        {
            if (string.IsNullOrWhiteSpace(declarations)) yield break;
            foreach (var declaration in declarations.Split(';'))
            {
                var colon = declaration.IndexOf(':');
                if (colon <= 0) continue;
                yield return new KeyValuePair<string, string>(declaration.Substring(0, colon).Trim().ToLowerInvariant(), declaration.Substring(colon + 1).Trim());
            }
        }

        private void ReadCss(XElement root)
        {
            var css = string.Join("\n", root.Descendants().Where(e => e.Name.LocalName == "style").Select(e => e.Value));
            css = Regex.Replace(css, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            var order = 0;
            foreach (Match match in CssRuleRegex.Matches(css))
            {
                var declarations = ParseDeclarations(match.Groups[2].Value).ToList();
                foreach (var selector in match.Groups[1].Value.Split(','))
                {
                    var rule = CssRule.TryCreate(selector.Trim(), declarations, order++);
                    if (rule != null) this.cssRules.Add(rule);
                }
            }
            this.cssRules.Sort((a, b) => a.Specificity != b.Specificity ? a.Specificity.CompareTo(b.Specificity) : a.Order.CompareTo(b.Order));
        }

        /// <summary>
        /// Resolves a color property to "#RRGGBB" or null if it is "none"
        /// </summary>
        private string ResolveColor(Dictionary<string, string> style, string property, string defaultColor)
        {
            if (!style.TryGetValue(property, out var value)) return defaultColor;
            value = value.Trim();
            if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
            {
                return style.TryGetValue("color", out var color) && !color.Equals("currentColor", StringComparison.OrdinalIgnoreCase)
                    ? ParseColor(color) ?? DefaultColor
                    : DefaultColor;
            }
            if (value.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) return this.ResolvePaintServerColor(value);
            if (value.Equals("none", StringComparison.OrdinalIgnoreCase) || value.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return null;
            return ParseColor(value) ?? DefaultColor;
        }

        /// <summary>
        /// Gradients and patterns can't be plotted: use the first gradient stop color or the fallback color
        /// </summary>
        private string ResolvePaintServerColor(string value)
        {
            var close = value.IndexOf(')');
            if (close > 0)
            {
                var fallback = value.Substring(close + 1).Trim();
                if (fallback.Length > 0)
                {
                    if (fallback.Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
                    var fallbackColor = ParseColor(fallback);
                    if (fallbackColor != null) return fallbackColor;
                }

                var id = value.Substring(4, close - 4).Trim().Trim('\'', '"').TrimStart('#');
                for (int depth = 0; depth < 10 && this.elementsById.TryGetValue(id, out var server); depth++)
                {
                    var stop = server.Elements().FirstOrDefault(e => e.Name.LocalName == "stop");
                    if (stop != null)
                    {
                        var stopColor = (string)stop.Attribute("stop-color");
                        var styleStopColor = ParseDeclarations((string)stop.Attribute("style")).FirstOrDefault(d => d.Key == "stop-color").Value;
                        return ParseColor(styleStopColor ?? stopColor ?? "black") ?? DefaultColor;
                    }
                    var href = server.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value;
                    if (string.IsNullOrEmpty(href) || !href.StartsWith("#")) break;
                    id = href.Substring(1);
                }
            }
            return DefaultColor;
        }

        /// <summary>
        /// Parses a CSS color to "#RRGGBB"; returns null if not parseable
        /// </summary>
        public static string ParseColor(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim();

            if (value.StartsWith("#"))
            {
                var hex = value.Substring(1);
                if (hex.Length == 3 || hex.Length == 4) hex = string.Concat(hex.Take(3).Select(c => $"{c}{c}"));
                if (hex.Length == 8) hex = hex.Substring(0, 6);
                if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)) return "#" + hex.ToUpperInvariant();
                return null;
            }

            if (value.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
            {
                var open = value.IndexOf('(');
                var close = value.IndexOf(')');
                if (open < 0 || close < open) return null;
                var parts = value.Substring(open + 1, close - open - 1).Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3) return null;
                var rgb = new int[3];
                for (int i = 0; i < 3; i++)
                {
                    var part = parts[i].Trim();
                    var percent = part.EndsWith("%");
                    if (!double.TryParse(part.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return null;
                    if (percent) number = number * 255d / 100d;
                    rgb[i] = (int)Math.Round(Math.Min(255, Math.Max(0, number)));
                }
                return $"#{rgb[0]:X2}{rgb[1]:X2}{rgb[2]:X2}";
            }

            try
            {
                if (ColorConverter.ConvertFromString(value) is Color color) return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            }
            catch (FormatException)
            {
            }
            return null;
        }

        #endregion

        #region numbers, lengths and transforms

        private static List<double> ParseNumbers(string value)
        {
            var result = new List<double>();
            if (string.IsNullOrWhiteSpace(value)) return result;
            foreach (Match match in NumberRegex.Matches(value))
            {
                result.Add(double.Parse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture));
            }
            return result;
        }

        private double LengthAttribute(XElement element, string attributeName, double percentBase) => this.ParseLength((string)element.Attribute(attributeName), percentBase, 0);

        private double ParseLength(string value, double percentBase, double defaultValue)
        {
            if (string.IsNullOrWhiteSpace(value)) return defaultValue;
            var match = LengthRegex.Match(value);
            if (!match.Success) return defaultValue;
            var number = double.Parse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
            switch (match.Groups[2].Value.ToLowerInvariant())
            {
                case "mm": return number * 96d / 25.4d;
                case "cm": return number * 96d / 2.54d;
                case "in": return number * 96d;
                case "pt": return number * 96d / 72d;
                case "pc": return number * 16d;
                case "em": return number * 16d;
                case "ex": return number * 8d;
                case "%": return number * percentBase / 100d;
                default: return number;
            }
        }

        /// <summary>
        /// Converts a SVG transform list to a matrix (WPF row vector convention: the first transform in the list is applied last)
        /// </summary>
        public static Matrix ParseTransform(string value)
        {
            var result = Matrix.Identity;
            if (string.IsNullOrWhiteSpace(value)) return result;

            foreach (Match match in TransformRegex.Matches(value))
            {
                var args = ParseNumbers(match.Groups[2].Value);
                Matrix transform;
                switch (match.Groups[1].Value)
                {
                    case "matrix":
                        if (args.Count != 6) continue;
                        transform = new Matrix(args[0], args[1], args[2], args[3], args[4], args[5]);
                        break;
                    case "translate":
                        if (args.Count < 1) continue;
                        transform = new Matrix(1, 0, 0, 1, args[0], args.Count > 1 ? args[1] : 0);
                        break;
                    case "scale":
                        if (args.Count < 1) continue;
                        transform = new Matrix(args[0], 0, 0, args.Count > 1 ? args[1] : args[0], 0, 0);
                        break;
                    case "rotate":
                        {
                            if (args.Count < 1) continue;
                            var angle = args[0] * Math.PI / 180d;
                            var rotation = new Matrix(Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), 0, 0);
                            if (args.Count >= 3)
                            {
                                transform = new Matrix(1, 0, 0, 1, -args[1], -args[2]) * rotation * new Matrix(1, 0, 0, 1, args[1], args[2]);
                            }
                            else
                            {
                                transform = rotation;
                            }
                            break;
                        }
                    case "skewX":
                        if (args.Count < 1) continue;
                        transform = new Matrix(1, 0, Math.Tan(args[0] * Math.PI / 180d), 1, 0, 0);
                        break;
                    case "skewY":
                        if (args.Count < 1) continue;
                        transform = new Matrix(1, Math.Tan(args[0] * Math.PI / 180d), 0, 1, 0, 0);
                        break;
                    default:
                        continue;
                }
                result = transform * result;
            }
            return result;
        }

        #endregion

        /// <summary>
        /// A CSS rule with a simple selector: "tag", ".class", "#id" or "tag.class"
        /// </summary>
        private class CssRule
        {
            private string tag;
            private string[] classes;
            private string id;

            public List<KeyValuePair<string, string>> Declarations { get; private set; }
            public int Specificity { get; private set; }
            public int Order { get; private set; }

            public static CssRule TryCreate(string selector, List<KeyValuePair<string, string>> declarations, int order)
            {
                if (string.IsNullOrEmpty(selector) || selector.StartsWith("@")) return null;
                if (!Regex.IsMatch(selector, @"^[a-zA-Z*]?[\w\-]*([.#][\w\-]+)*$")) return null; // combinators, pseudo classes etc. are not supported

                var rule = new CssRule { Declarations = declarations, Order = order };
                var parts = Regex.Matches(selector, @"([.#]?)([\w\-*]+)");
                var classes = new List<string>();
                foreach (Match part in parts)
                {
                    switch (part.Groups[1].Value)
                    {
                        case ".": classes.Add(part.Groups[2].Value); rule.Specificity += 10; break;
                        case "#": rule.id = part.Groups[2].Value; rule.Specificity += 100; break;
                        default:
                            if (part.Groups[2].Value != "*") { rule.tag = part.Groups[2].Value; rule.Specificity += 1; }
                            break;
                    }
                }
                rule.classes = classes.ToArray();
                return rule;
            }

            public bool Matches(XElement element)
            {
                if (this.tag != null && element.Name.LocalName != this.tag) return false;
                if (this.id != null && (string)element.Attribute("id") != this.id) return false;
                if (this.classes.Length > 0)
                {
                    var elementClasses = ((string)element.Attribute("class") ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (!this.classes.All(c => elementClasses.Contains(c))) return false;
                }
                return true;
            }
        }
    }
}
