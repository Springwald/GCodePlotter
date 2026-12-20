// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GCodePlotter.Plotting
{
    /// <summary>
    /// The settings of a plot project, stored as JSON file
    /// </summary>
    public class PlotProject
    {
        public const string FileExtension = ".gplot.json";

        private static readonly JsonSerializerOptions jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public int Version { get; set; } = 1;
        public PlotSource Source { get; set; }
        public string Text { get; set; }
        public string FontName { get; set; }
        public double FontSizeMillimeters { get; set; }
        public TextAlignment TextAlignment { get; set; }
        public bool LineWrap { get; set; }
        public bool RemoveEmptyLines { get; set; } = true;
        public double AreaWidthMillimeters { get; set; }
        public double AreaHeightMillimeters { get; set; }
        public double RasterMillimeters { get; set; }
        public double StartPositionX { get; set; }
        public double StartPositionY { get; set; }
        public string SvgFilePath { get; set; }
        public int SvgRotationDegrees { get; set; }
        public List<string> SvgColors { get; set; } = new List<string>();

        public static PlotProject FromPlotJob(PlotJob job) => new PlotProject
        {
            Source = job.Source,
            Text = job.Text,
            FontName = job.FontName,
            FontSizeMillimeters = job.FontSizeMillimeters,
            TextAlignment = job.TextAlignment,
            LineWrap = job.LineWrap,
            RemoveEmptyLines = job.RemoveEmptyLines,
            AreaWidthMillimeters = job.LineWidthMillimeters,
            AreaHeightMillimeters = job.AreaHeightMillimeters,
            SvgRotationDegrees = job.SvgRotationDegrees,
            SvgColors = job.SvgColors?.OrderBy(c => c).ToList() ?? new List<string>(),
        };

        public void Save(string fileName) => File.WriteAllText(fileName, JsonSerializer.Serialize(this, jsonOptions));

        public static PlotProject Load(string fileName) =>
            JsonSerializer.Deserialize<PlotProject>(File.ReadAllText(fileName), jsonOptions) ?? throw new InvalidDataException("empty project file");
    }
}
