// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using GCodeFontPainter;
using GCodePlotter.Plotter;
using GCodePlotter.Text2Path;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace GCodePlotter.Plotting
{
    public class SovolS01Plotter : IPlotter, IManualMovable
    {
        private const double JoinDistanceMillimeters = 0.03;

        private string comPortName;
        private double actualX = double.MaxValue;
        private double actualY = double.MaxValue;
        private SovolS01Hardware plotterHardware;

        public string Name => $"SovolS01 on com port '{this.comPortName}'";

        /// <summary>
        /// Receives debug / status messages about the connection
        /// </summary>
        public Action<string> Log { get; set; }

        public SovolS01Plotter(string comPortName)
        {
            this.comPortName = comPortName;
        }

        public async Task<PlotResult> GetReady()
        {
            if (this.plotterHardware == null)
            {
                var hardware = new SovolS01Hardware { Log = msg => this.Log?.Invoke(msg) };
                try
                {
                    await hardware.Init(this.comPortName, autoHome: false);
                }
                catch (Exception e)
                {
                    return new PlotResult { Success = false, ErrorMessage = e.Message };
                }
                this.plotterHardware = hardware;
                await this.plotterHardware.PenUp();
                await this.plotterHardware.TravelSpeed();
            }
            return new PlotResult { Success = true };
        }


        public async Task<PlotResult> PlotPath(double x, double y, PlotPath path)
        {
            var ready = await this.GetReady();
            if (!ready.Success) return ready;

            bool fast = true; // simplify the path?

            var points = fast && path.Points.Length > 2 ? PathSimplifier.SimplifyPathsPoints(path.Points, tolerance: PathSimplifier.PlotTolerance).ToArray() : path.Points;

            if (points.Length < 2) return new PlotResult { Success = false, ErrorMessage = "path contains less than 2 points" };

            for (int i = 0; i < points.Length; i++)
            {
                var plotX = x + points[i].X;
                var plotY = y - points[i].Y;

                if (i == 0)
                {
                    var dx = actualX - plotX;
                    var dy = actualY - plotY;
                    if (!this.plotterHardware.PenIsUp && dx * dx + dy * dy < JoinDistanceMillimeters * JoinDistanceMillimeters)
                    {
                        // the path starts where the last one ended: continue the stroke without lifting the pen
                        continue;
                    }
                    if (!this.plotterHardware.PenIsUp) await this.plotterHardware.PenUp();
                    await this.plotterHardware.TravelSpeed();
                }
                if (!await this.plotterHardware.MoveTo(plotX, plotY)) 
                {
                    // timeout happened, try again!
                    await Task.Delay(10000); // Wait for the plotter com port to set up

                    var penWasDown = !this.plotterHardware.PenIsUp;

                    await this.plotterHardware.PenUp();
                    await this.plotterHardware.AutoHome();
                    this.actualX = 0; 
                    this.actualY = 0;

                    if (await this.plotterHardware.MoveTo(plotX, plotY))
                    {
                        if (penWasDown) await this.plotterHardware.PenDown();
                    } else
                    {
                        // timeout happened again 😱
                        throw new Exception("unable to fix timeout problem!");
                    }

                }
                this.actualX = plotX;
                this.actualY = plotY;
                if (this.plotterHardware.PenIsUp)
                {
                    await this.plotterHardware.PenDown();
                    await this.plotterHardware.PaintSpeed();
                }
            }

            // the pen stays down: the next path may start at the end of this one. FinishJob lifts the pen.
            return new PlotResult { Success = true };
        }

        public async Task FinishJob()
        {
            if (this.plotterHardware != null && !this.plotterHardware.PenIsUp) await this.plotterHardware.PenUp();
        }

        public async void Dispose()
        {
            await this.plotterHardware?.PenUp();
            await this.plotterHardware?.MoveTo(0, 0);
            this.plotterHardware?.Dispose();
            this.plotterHardware = null;
        }

        public async Task<PlotResult> AutoHome()
        {
            var ready = await this.GetReady();
            if (!ready.Success) return ready;
            try
            {
                await this.plotterHardware.AutoHome();
            }
            catch (Exception e)
            {
                return new PlotResult { Success = false, ErrorMessage = e.Message };
            }
            return new PlotResult { Success = true };
        }

        public async Task<PlotResult> MovoTo(double x, double y)
        {
            var ready = await this.GetReady();
            if (!ready.Success) return ready;
            try
            {
                await this.plotterHardware.MoveTo(x, y);
            }
            catch (Exception e)
            {
                return new PlotResult { Success = false, ErrorMessage = e.Message };
            }
            return new PlotResult { Success = true };
        }
    }
}
