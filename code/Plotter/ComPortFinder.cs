// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;

namespace GCodePlotter.Plotter
{
    /// <summary>
    /// Lists COM ports that are useful for a plotter (e.g. USB serial adapters) and skips Bluetooth / virtual ports
    /// </summary>
    public static class ComPortFinder
    {
        private static readonly string[] ignoredDevicePrefixes =
        {
            @"\Device\BthModem",    // Bluetooth serial ports
            @"\Device\BtModem",
            @"\Device\com0com",     // virtual null modem
            @"\Device\VSerial",
        };

        public static string[] GetUsablePortNames()
        {
            var ports = new List<string>();
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
                if (key != null)
                {
                    foreach (var deviceName in key.GetValueNames())
                    {
                        if (ignoredDevicePrefixes.Any(p => deviceName.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;
                        if (key.GetValue(deviceName) is string portName && !string.IsNullOrWhiteSpace(portName)) ports.Add(portName.Trim());
                    }
                }
            }
            catch (Exception)
            {
                // fallback: unable to read registry -> no filtering possible
                ports.AddRange(SerialPort.GetPortNames());
            }

            return ports
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => int.TryParse(p.Substring(3), out var n) ? n : int.MaxValue)
                .ToArray();
        }
    }
}
