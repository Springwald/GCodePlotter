// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using GCodePlotter.Plotter;
using GCodePlotter.Text2Path;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace GCodePlotter.Plotting
{
    public class PlotJobRunner
    {
        /// <summary>
        /// estimated effort per path for pen up/down and travel, in millimeter of drawing
        /// </summary>
        private const double PathOverheadMillimeters = 5;

        private bool canceled;

        /// <summary>
        /// Reports the progress (0..1) and the estimated remaining time (null if not yet known)
        /// </summary>
        public Action<double, TimeSpan?> Progress { get; set; }

        public void CancelJob()
        {
            this.canceled = true;
        }

        private static double PathEffort(PlotPath path)
        {
            double length = 0;
            for (int i = 1; i < path.Points.Length; i++)
            {
                var dx = path.Points[i].X - path.Points[i - 1].X;
                var dy = path.Points[i].Y - path.Points[i - 1].Y;
                length += Math.Sqrt(dx * dx + dy * dy);
            }
            return length + PathOverheadMillimeters;
        }

        public async Task<PlotResult> Run(PlotJobCompiled plotJob, IPlotter[] plotters)
        {
            this.canceled = false;

            foreach (var plotter in plotters)
            {
                var result = await plotter.GetReady();
                if (result.Success == false)
                {
                    return new PlotResult { Success = false, ErrorMessage = $"Unable to set up plotter '{plotter.Name}': {result.ErrorMessage}" };
                }
            }

            var totalEffort = plotJob.Paths.Sum(PathEffort);
            double doneEffort = 0;
            var stopwatch = Stopwatch.StartNew();
            this.Progress?.Invoke(0, null);

            foreach (var path in plotJob.Paths)
            {
                if (this.canceled) break;
                foreach (var plotter in plotters)
                {
                    if (!this.canceled)
                    {
                        await plotter.PlotPath(plotJob.Origin.X, plotJob.Origin.Y, path);
                    }
                }

                doneEffort += PathEffort(path);
                var progress = totalEffort > 0 ? Math.Min(1, doneEffort / totalEffort) : 1;
                TimeSpan? remaining = null;
                if (progress > 0.005 && stopwatch.Elapsed.TotalSeconds > 2)
                {
                    remaining = TimeSpan.FromSeconds(stopwatch.Elapsed.TotalSeconds / progress * (1 - progress));
                }
                this.Progress?.Invoke(progress, remaining);
            }

            foreach (var plotter in plotters) await plotter.FinishJob();

            

            if (canceled)
            {
                return new PlotResult { Success = false, ErrorMessage = "Job canceled" };
            }

            return new PlotResult { Success = true };

        }
    }
}
