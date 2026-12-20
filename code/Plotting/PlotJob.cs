// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using GCodePlotter.Svg2Path;
using GCodePlotter.Text2Path;
using System.Collections.Generic;

namespace GCodePlotter.Plotting
{
    public enum PlotSource
    {
        Text,
        Svg
    }

    public enum TextAlignment
    {
        Left,
        Center,
        Right
    }

    /// <summary>
    /// A complete job to plot 
    /// </summary>
    public class PlotJob
    {
        /// <summary>
        /// Plot the text or the SVG drawing?
        /// </summary>
        public PlotSource Source { get; set; } = PlotSource.Text;

        /// <summary>
        /// The SVG drawing to plot when <see cref="Source"/> is <see cref="PlotSource.Svg"/>
        /// </summary>
        public SvgDrawing SvgDrawing { get; set; }

        /// <summary>
        /// The colors ("#RRGGBB") of the SVG drawing to plot
        /// </summary>
        public HashSet<string> SvgColors { get; set; } = new HashSet<string>();

        /// <summary>
        /// Clockwise rotation of the SVG drawing in degrees (0, 90, 180, 270), applied before fitting into the drawing area
        /// </summary>
        public int SvgRotationDegrees { get; set; }

        /// <summary>
        /// Height of the drawing area. The SVG drawing is fitted into width (<see cref="LineWidthMillimeters"/>) x height.
        /// </summary>
        public double AreaHeightMillimeters { get; set; } = 210;

        /// <summary>
        /// The top, left starting point when plotting physical
        /// </summary>
        public PlotPoint Origin { get; set; } = new PlotPoint { X = 0, Y = 0 };

        /// <summary>
        /// text to plot. Line breaks are \r\n. 
        /// </summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// maximum length of a line (= width of the drawing area)
        /// </summary>
        public double LineWidthMillimeters { get; set; } = 140;

        /// <summary>
        /// Wrap text before reaching the line width?
        /// </summary>
        public bool LineWrap { get; set; } = true;

        /// <summary>
        /// Remove empty lines from the text?
        /// </summary>
        public bool RemoveEmptyLines { get; set; } = true;

        /// <summary>
        /// Horizontal alignment of the text lines within the line width
        /// </summary>
        public TextAlignment TextAlignment { get; set; } = TextAlignment.Left;

        /// <summary>
        /// the font name e.g. "Arial".
        /// </summary>
        public string FontName { get; set; } = "Arial";

        /// <summary>
        /// The font size in mm
        /// </summary>
        public double FontSizeMillimeters { get; set; } = 9;
    }
}
