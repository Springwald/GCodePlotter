// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

namespace GCodePlotter.Text2Path
{
    public class PlotPath
    {
        public PlotPoint[] Points { get; set; }

        /// <summary>
        /// Optional original color of the path ("#RRGGBB"), e.g. from a SVG file. Used for the screen preview.
        /// </summary>
        public string ColorHex { get; set; }
    }
}
