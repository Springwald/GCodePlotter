// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using System;
using System.Diagnostics;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GCodeFontPainter
{
    public class SovolS01Hardware : IDisposable
    {
        /// <summary>
        /// How long to wait on ok result?
        /// </summary>
        private const int timeoutMs = 3000;

        /// <summary>
        /// How long to wait on ok result for long running commands (e.g. auto home)?
        /// </summary>
        private const int longTimeoutMs = 60000;

        public enum Pens { up, down };

        private string portName;
        private SerialPort comport;
        private readonly object lockObj = new object();
        private readonly StringBuilder receiveBuffer = new StringBuilder();
        private TaskCompletionSource<bool> okReceived;

        public bool PenIsUp { get; private set; }

        public bool WasTimeout { get; private set; }

        /// <summary>
        /// Receives debug / status messages about the serial communication
        /// </summary>
        public Action<string> Log { get; set; }

        private void WriteLog(string message)
        {
            Debug.WriteLine(message);
            try { this.Log?.Invoke(message); } catch (Exception) { }
        }

        public async Task Init(string portName, bool autoHome)
        {
            this.portName = portName;

            var availablePorts = SerialPort.GetPortNames();
            WriteLog($"Available COM ports: {(availablePorts.Length == 0 ? "none" : string.Join(", ", availablePorts))}");
            if (!availablePorts.Contains(portName, StringComparer.OrdinalIgnoreCase))
            {
                throw new Exception($"COM port '{portName}' not found. Available: {string.Join(", ", availablePorts)}");
            }

            comport = new SerialPort
            {
                PortName = portName,
                BaudRate = 115200,
                DataBits = 8,
                Parity = Parity.None,
                StopBits = StopBits.One,
                Handshake = Handshake.None,
                DtrEnable = true,
                RtsEnable = true,
                NewLine = "\n",
                ReadTimeout = 500,
                WriteTimeout = 2000,
            };
            comport.DataReceived += Comport_DataReceived;

            WriteLog($"Opening {portName} @ {comport.BaudRate} baud...");
            try
            {
                await Task.Run(() => comport.Open());
            }
            catch (Exception)
            {
                WriteLog($"Unable to open {portName}.");
                try { comport.Close(); } catch (Exception) { }
                comport = null;
                throw;
            }
            WriteLog($"{portName} opened. Waiting for plotter to boot...");

            // opening the port with DTR resets the board - give the firmware time to boot
            await Task.Delay(2500);
            lock (lockObj) receiveBuffer.Clear();
            try { comport.DiscardInBuffer(); } catch (Exception) { }

            // handshake
            var connected = false;
            for (int attempt = 1; attempt <= 5 && !connected; attempt++)
            {
                WriteLog($"Handshake attempt {attempt}...");
                connected = await this.SendComCommandOnce("M400", timeoutMs);
            }
            if (!connected)
            {
                WriteLog("No response from plotter.");
                this.Dispose();
                throw new Exception($"No response from plotter on '{portName}' (wrong port or baud rate?)");
            }
            WriteLog("Plotter connected.");

            await this.SendComCommand("G90"); // set all axes to absolute
            await this.SendComCommand("G21"); // set units to millimeters
            await this.Pen(Pens.up);
            if (autoHome) await this.AutoHome();
        }

        public async Task PenUp() => await this.Pen(Pens.up);
        public async Task PenDown() => await this.Pen(Pens.down);

        public async Task Pen(Pens pen)
        {
            await this.SendComCommand("G4 P50"); // pause
            await this.SendComCommand(pen == Pens.down ? "M280P0S0" : "M280P0S30");
            await this.SendComCommand("G4 P50"); // pause
            this.PenIsUp = pen == Pens.up;
        }

        public async Task<bool> MoveTo(double x, double y) => await this.SendComCommand($"G1 X{x:0.###} Y{y:0.###}".Replace(",", "."));
        public async Task AutoHome() => await this.SendComCommand($"G28", longTimeoutMs);
        public async Task PaintSpeed() => await this.SendComCommand("G1 F6000"); // speed rate
        public async Task TravelSpeed() => await this.SendComCommand("G1 F10000"); // speed rate

        public void Dispose()
        {
            var port = this.comport;
            this.comport = null;
            if (port != null)
            {
                port.DataReceived -= Comport_DataReceived;
                try { port.Close(); } catch (Exception) { }
                port.Dispose();
                WriteLog($"{portName} closed.");
            }
        }

        private async Task<bool> SendComCommand(string command, int timeout = timeoutMs)
        {
            this.WasTimeout = false;
            if (await this.SendComCommandOnce(command, timeout)) return true;

            WriteLog($"## Timeout on '{command}'! Try again... ##");
            if (await this.SendComCommandOnce(command, timeout)) return true;

            this.WasTimeout = true;
            WriteLog($"#### Timeout on '{command}'! Final failure! ####");
            return false;
        }

        private async Task<bool> SendComCommandOnce(string command, int timeout)
        {
            var port = this.comport;
            if (port == null || !port.IsOpen)
            {
                WriteLog("COM port is not open!");
                return false;
            }

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (lockObj) this.okReceived = tcs;

            WriteLog($"> {command}");
            try
            {
                await Task.Run(() => port.WriteLine(command));
            }
            catch (Exception e)
            {
                WriteLog($"Write error: {e.Message}");
                return false;
            }

            var finished = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
            lock (lockObj) if (this.okReceived == tcs) this.okReceived = null;
            return finished == tcs.Task;
        }

        private void Comport_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            string data;
            try
            {
                var port = (SerialPort)sender;
                if (!port.IsOpen || port.BytesToRead == 0) return;
                data = port.ReadExisting();
            }
            catch (Exception ex)
            {
                WriteLog($"Read error: {ex.Message}");
                return;
            }

            lock (lockObj)
            {
                receiveBuffer.Append(data);
                var text = receiveBuffer.ToString();
                int newLine;
                while ((newLine = text.IndexOf('\n')) >= 0)
                {
                    var line = text.Substring(0, newLine).Trim();
                    text = text.Substring(newLine + 1);
                    if (line.Length == 0) continue;
                    WriteLog($"< {line}");
                    if (line.StartsWith("ok", StringComparison.OrdinalIgnoreCase))
                    {
                        this.okReceived?.TrySetResult(true);
                        this.okReceived = null;
                    }
                }
                receiveBuffer.Clear();
                receiveBuffer.Append(text);
            }
        }
    }
}
