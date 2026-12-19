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
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GCodePlotter.Image2Svg
{
    /// <summary>
    /// Converts a bitmap (jpg/png) into a plottable SVG file with preview
    /// </summary>
    public partial class ImageToSvgWindow : Window
    {
        private readonly DispatcherTimer updateTimer;
        private GrayImage image;
        private string imageFilePath;
        private ConversionResult currentResult;
        private CancellationTokenSource cancellation;

        /// <summary>
        /// Path of the saved SVG file, if the user wants to load it for plotting
        /// </summary>
        public string SavedFilePath { get; private set; }

        public ImageToSvgWindow()
        {
            InitializeComponent();
            this.updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            this.updateTimer.Tick += async (s, e) =>
            {
                this.updateTimer.Stop();
                await this.Regenerate();
            };
        }

        private void ButtonOpenImage_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "Images (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png|All files (*.*)|*.*",
                Title = "Open image",
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                this.image = GrayImage.Load(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Unable to read image '{dialog.FileName}': {ex.Message}");
                return;
            }
            this.imageFilePath = dialog.FileName;
            this.ImageFileNameText.Text = Path.GetFileName(dialog.FileName);
            this.ImageFileNameText.ToolTip = dialog.FileName;
            this.OriginalImage.Source = this.image.Source;
            this.TriggerUpdate();
        }

        private void Setting_Changed(object sender, RoutedEventArgs e) => this.TriggerUpdate();

        private void ButtonReset_Click(object sender, RoutedEventArgs e)
        {
            this.StyleCombo.SelectedIndex = (int)DrawStyle.Sketch;
            this.WidthSlider.Value = 150;
            this.LightnessSlider.Value = 0;
            this.ContrastSlider.Value = 0.4;
            this.DetailSlider.Value = 0.5;
            this.ShadingSlider.Value = 0.4;
            this.PenWidthSlider.Value = 0.3;
            this.InvertCheck.IsChecked = false;
            this.TriggerUpdate();
        }

        private void ShowOriginalCheck_Click(object sender, RoutedEventArgs e) =>
            this.OriginalImage.Visibility = this.ShowOriginalCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        private void TriggerUpdate()
        {
            if (this.updateTimer == null || this.image == null) return;
            this.updateTimer.Stop();
            this.updateTimer.Start();
        }

        private static double Lerp(double from, double to, double t) => from + (to - from) * Math.Clamp(t, 0, 1);

        /// <summary>
        /// Derives the detailed converter settings from the few abstract user controls
        /// (detail: rough..fine, shading: none..strong, contrast: soft..hard)
        /// </summary>
        private ImageToSvgSettings ReadSettings()
        {
            var style = (DrawStyle)Math.Max(0, this.StyleCombo.SelectedIndex);
            var detail = this.DetailSlider.Value;
            var shading = this.ShadingSlider.Value;
            var contrast = this.ContrastSlider.Value;
            var artistic = style >= DrawStyle.Contours;

            return new ImageToSvgSettings
            {
                Style = style,
                WidthMm = this.WidthSlider.Value,
                PenWidthMm = this.PenWidthSlider.Value,
                Invert = this.InvertCheck.IsChecked == true,

                // tonal values
                Brightness = this.LightnessSlider.Value,
                Contrast = contrast < 0.5 ? Lerp(0.4, 1, contrast * 2) : Lerp(1, 3, (contrast - 0.5) * 2),
                Gamma = 1,
                WhiteThreshold = Lerp(0.2, 0.04, shading),

                // detail: spacing of the main lines, simplification of shapes
                LineSpacingMm = artistic ? Lerp(3.0, 1.0, detail) : Lerp(2.5, 0.7, detail),
                SmoothingMm = Lerp(4.0, 0.3, detail),
                ContourLevels = (int)Math.Round(Lerp(2, 10, detail)),
                MaxLineLengthMm = Lerp(150, 50, detail),
                Frequency = Lerp(0.4, 1.8, detail),

                // shading: how much dark areas are filled
                FillDarkAreas = shading > 0.05,
                HatchLayers = Math.Max(1, (int)Math.Round(Lerp(artistic ? 0 : 1, 4, shading))),
                HatchSpacingMm = Lerp(6, 1.8, shading),
                Amplitude = Lerp(0.5, 1.6, shading),
            };
        }

        private async Task Regenerate()
        {
            if (this.image == null) return;
            var settings = this.ReadSettings();
            var image = this.image;

            this.cancellation?.Cancel();
            var cts = new CancellationTokenSource();
            this.cancellation = cts;

            this.StatusText.Text = "Calculating...";
            this.ButtonSave.IsEnabled = false;

            ConversionResult result;
            try
            {
                result = await Task.Run(() => ImageToSvgConverter.Convert(image, settings, cts.Token), cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                this.StatusText.Text = $"Error: {ex.Message}";
                return;
            }
            if (cts.IsCancellationRequested) return;

            this.currentResult = result;
            this.DrawPreview(result, settings.PenWidthMm);
            this.ButtonSave.IsEnabled = result.Paths.Count > 0;
            // rough estimate: paint speed F6000 (100 mm/s) + ~0.5 s per pen up/down and travel
            var estimate = TimeSpan.FromSeconds(result.TotalLengthMm / 100 + result.Paths.Count * 0.5);
            this.StatusText.Text = $"{result.WidthMm:0} x {result.HeightMm:0} mm, {result.Paths.Count} lines, {result.TotalLengthMm / 1000:0.0} m pen down, approx. plot time {(int)estimate.TotalHours}:{estimate.Minutes:00} h";
        }

        private void DrawPreview(ConversionResult result, double penWidth)
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                foreach (var path in result.Paths)
                {
                    ctx.BeginFigure(path[0], isFilled: false, isClosed: false);
                    ctx.PolyLineTo(path[1..], isStroked: true, isSmoothJoin: false);
                }
            }
            geometry.Freeze();

            this.PreviewCanvas.Width = result.WidthMm;
            this.PreviewCanvas.Height = result.HeightMm;
            this.OriginalImage.Width = result.WidthMm;
            this.OriginalImage.Height = result.HeightMm;
            this.PreviewPath.StrokeThickness = penWidth;
            this.PreviewPath.Data = geometry;
        }

        private void ButtonSave_Click(object sender, RoutedEventArgs e)
        {
            if (this.currentResult == null) return;
            var dialog = new SaveFileDialog
            {
                Filter = "SVG files (*.svg)|*.svg",
                Title = "Save SVG file",
                FileName = Path.GetFileNameWithoutExtension(this.imageFilePath) + ".svg",
                InitialDirectory = Path.GetDirectoryName(this.imageFilePath),
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                ImageToSvgConverter.WriteSvg(this.currentResult, this.PenWidthSlider.Value, dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Unable to save SVG file: {ex.Message}");
                return;
            }

            if (MessageBox.Show(this, "SVG file saved. Load it into the plotter now?", "Saved", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                this.SavedFilePath = dialog.FileName;
                this.DialogResult = true;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            this.updateTimer.Stop();
            this.cancellation?.Cancel();
            base.OnClosed(e);
        }
    }
}
