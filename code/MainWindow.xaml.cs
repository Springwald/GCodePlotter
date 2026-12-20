// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using GCodePlotter.Controls;
using GCodePlotter.Plotter;
using GCodePlotter.Plotting;
using GCodePlotter.Svg2Path;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace GCodeFontPainter
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private int redrawPreviewCounter; // to prevent overlapping preview rendering

        private IPlotter plotterRealHardware;           // the real hardware plotter
        private ScreenPlotter plotterScreenPreview;     // virtual preview plotter
        private ScreenPlotter plotterScreenLivePlot;    // virtual live progress view plotter
        private PlotJobRunner actualRobRunner;          // the actual plot job runner
        private PlotJob plotJobFromControlValues;       // values for a plot job taken from the control inputs
        private string svgFilePath;                     // path of the loaded SVG file
        private string projectFilePath;                 // path of the last saved project file
        private readonly ObservableCollection<SvgColorItem> svgColorItems = new ObservableCollection<SvgColorItem>();

        private bool loaded = false;

        public MainWindow()
        {
            InitializeComponent();
            this.plotJobFromControlValues = new PlotJob();
            this.SvgColorList.ItemsSource = this.svgColorItems;
            this.Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            this.Loaded -= MainWindow_Loaded;
            this.SizeChanged += SizesChanged;
            this.Closing += MainWindow_Closing;
            this.RefreshComPorts();

            this.plotterScreenLivePlot = new ScreenPlotter(this.MyPreviewRenderer.LiveCanvas, Brushes.Red, strokeThickness: 2, "Live plotter");
            this.plotterScreenPreview = new ScreenPlotter(this.MyPreviewRenderer.PreviewCanvas, Brushes.Gray, strokeThickness: 1, "Preview plotter") { UsePathColors = true };

            this.loaded = true;
            this.FastPreviewCheckbox.IsChecked = Debugger.IsAttached;

            await this.RecalculateSizes();
            await this.RecalculateJobValues();
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            this.Closing -= MainWindow_Closing;
            this.SizeChanged -= SizesChanged;
            this.plotterScreenPreview?.Dispose();
            this.plotterScreenLivePlot?.Dispose();
            this.plotterRealHardware?.Dispose();
        }

        /// <summary>
        /// Only numbers allowed in this text input
        /// </summary>
        private void NumberValidationTextBox(object sender, TextCompositionEventArgs e)
        {
            Regex regex = new Regex("[^0-9]+");
            e.Handled = regex.IsMatch(e.Text);
        }

        private async void SizesChanged(object sender, EventArgs e) => await this.RecalculateSizes();
        private async void ValuesChanged(object sender, EventArgs e) => await this.RecalculateJobValues();
        private async void MyFontSelector_FontChanged(object sender, RoutedEventArgs e) => await this.RecalculateJobValues();

        private async void MyFontSelector_FontChanged(object sender, EventArgs e)
        {
            await this.RecalculateJobValues();
        }

        private async Task RecalculateSizes()
        {
            if (!loaded) return;
            if (int.TryParse(this.WidthInput.Text, out int width)) this.plotJobFromControlValues.LineWidthMillimeters = this.MyPreviewRenderer.WidthMillimeter = Math.Min(500, Math.Max(5, width));
            if (int.TryParse(this.HeightInput.Text, out int height)) this.plotJobFromControlValues.AreaHeightMillimeters = this.MyPreviewRenderer.HeightMillimeter = Math.Min(1000, Math.Max(5, height));
            if (int.TryParse(this.RasterSizeInput.Text, out int raster)) this.MyPreviewRenderer.RasterMillimeter = Math.Min(50, Math.Max(1, raster));
            this.plotterScreenLivePlot.ZoomFactor = this.MyPreviewRenderer.ZoomFactor;
            this.plotterScreenPreview.ZoomFactor = this.MyPreviewRenderer.ZoomFactor;
            await this.MyPreviewRenderer.UpdateRaster();
            await this.MyPreviewRenderer.ClearLiveView();
            await this.DrawPreview();
        }

        private async Task RecalculateJobValues()
        {
            if (!loaded) return;
            this.plotJobFromControlValues.Text = TextInput.Text;
            this.plotJobFromControlValues.FontName = this.MyFontSelector.FontName;
            this.plotJobFromControlValues.TextAlignment = (GCodePlotter.Plotting.TextAlignment)Math.Max(0, this.TextAlignInput.SelectedIndex);
            if (int.TryParse(this.FontSizeInput.Text, out int fontSize)) this.plotJobFromControlValues.FontSizeMillimeters = Math.Min(200, Math.Max(2, fontSize));
            await this.MyPreviewRenderer.ClearLiveView();
            await this.DrawPreview();
        }

        private async Task DrawPreview()
        {
            if (plotterScreenPreview != null)  this.plotterScreenPreview.FastPreview = this.FastPreviewCheckbox.IsChecked == true;
            var counter = ++this.redrawPreviewCounter;
            await Task.Delay(200);
            if (counter != this.redrawPreviewCounter) return; // another preview request came meanwhile
            await this.MyPreviewRenderer.ClearPreview();
            await this.RunJob(new[] { plotterScreenPreview }, this.plotJobFromControlValues);
        }

        private async void FastPreviewCheckbox_Checked(object sender, RoutedEventArgs e)
        {
            if (plotterScreenPreview != null)
            {
                await this.MyPreviewRenderer.ClearPreview();
                this.plotterScreenPreview.FastPreview = this.FastPreviewCheckbox.IsChecked == true;
                await this.DrawPreview();
            }
        }

        private async void WrapTextInput_Checked(object sender, RoutedEventArgs e)
        {
            if (plotterScreenPreview != null)
            {
                await this.MyPreviewRenderer.ClearPreview();
                this.plotJobFromControlValues.LineWrap = this.WrapTextInput.IsChecked == true;
                await this.DrawPreview();
            }
        }

        private async void RemoveEmptyLinesInput_Checked(object sender, RoutedEventArgs e)
        {
            if (this.plotJobFromControlValues == null) return;
            this.plotJobFromControlValues.RemoveEmptyLines = this.RemoveEmptyLinesInput.IsChecked == true;
            if (plotterScreenPreview != null && loaded)
            {
                await this.MyPreviewRenderer.ClearPreview();
                await this.DrawPreview();
            }
        }

        #region SVG

        private async void ButtonLoadProject_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = $"Plot project (*{PlotProject.FileExtension})|*{PlotProject.FileExtension}|JSON files (*.json)|*.json|All files (*.*)|*.*",
                Title = "Load project",
            };
            if (this.projectFilePath != null) dialog.InitialDirectory = Path.GetDirectoryName(this.projectFilePath);
            if (dialog.ShowDialog(this) != true) return;

            PlotProject project;
            try
            {
                project = PlotProject.Load(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to load project '{dialog.FileName}': {ex.Message}");
                return;
            }

            this.projectFilePath = dialog.FileName;
            var job = this.plotJobFromControlValues;
            var inv = System.Globalization.CultureInfo.InvariantCulture;

            this.loaded = false; // suppress intermediate redraws
            try
            {
                this.WidthInput.Text = Math.Round(project.AreaWidthMillimeters).ToString(inv);
                this.HeightInput.Text = Math.Round(project.AreaHeightMillimeters).ToString(inv);
                if (project.RasterMillimeters > 0) this.RasterSizeInput.Text = Math.Round(project.RasterMillimeters).ToString(inv);
                this.StartPosXInput.Text = Math.Round(project.StartPositionX).ToString(inv);
                this.StartPosYInput.Text = Math.Round(project.StartPositionY).ToString(inv);
                this.TextInput.Text = project.Text ?? string.Empty;
                this.FontSizeInput.Text = Math.Round(project.FontSizeMillimeters).ToString(inv);
                this.TextAlignInput.SelectedIndex = (int)project.TextAlignment;
                this.WrapTextInput.IsChecked = project.LineWrap;
                job.LineWrap = project.LineWrap;
                this.RemoveEmptyLinesInput.IsChecked = project.RemoveEmptyLines;
                job.RemoveEmptyLines = project.RemoveEmptyLines;
                if (!string.IsNullOrEmpty(project.FontName) && !this.MyFontSelector.SelectFont(project.FontName))
                    MessageBox.Show($"The font '{project.FontName}' is not installed.");
            }
            finally
            {
                this.loaded = true;
            }

            job.SvgRotationDegrees = SvgDrawing.NormalizeRotation(project.SvgRotationDegrees);
            this.SvgRotationText.Text = $"{job.SvgRotationDegrees}°";

            if (!string.IsNullOrEmpty(project.SvgFilePath))
            {
                if (File.Exists(project.SvgFilePath))
                {
                    await this.LoadSvgFile(project.SvgFilePath);
                    if (project.SvgColors != null && project.SvgColors.Count > 0)
                    {
                        var colors = new HashSet<string>(project.SvgColors);
                        foreach (var item in this.svgColorItems) item.IsSelected = colors.Contains(item.ColorHex);
                        job.SvgColors = this.GetSelectedSvgColors();
                    }
                }
                else MessageBox.Show($"The SVG file '{project.SvgFilePath}' was not found.");
            }

            if (project.Source == PlotSource.Svg && job.SvgDrawing != null) this.SourceSvgRadio.IsChecked = true;
            else this.SourceTextRadio.IsChecked = true;
            job.Source = this.SourceSvgRadio.IsChecked == true ? PlotSource.Svg : PlotSource.Text;

            await this.RecalculateSizes();
            await this.RecalculateJobValues();
        }

        private void ButtonSaveProject_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Filter = $"Plot project (*{PlotProject.FileExtension})|*{PlotProject.FileExtension}|JSON files (*.json)|*.json|All files (*.*)|*.*",
                Title = "Save project",
                FileName = this.projectFilePath != null ? Path.GetFileName(this.projectFilePath) : "project" + PlotProject.FileExtension,
            };
            if (this.projectFilePath != null) dialog.InitialDirectory = Path.GetDirectoryName(this.projectFilePath);
            if (dialog.ShowDialog(this) != true) return;

            var project = PlotProject.FromPlotJob(this.plotJobFromControlValues);
            project.SvgFilePath = this.svgFilePath;
            if (double.TryParse(this.RasterSizeInput.Text, out double raster)) project.RasterMillimeters = raster;
            if (double.TryParse(this.StartPosXInput.Text, out double startX)) project.StartPositionX = startX;
            if (double.TryParse(this.StartPosYInput.Text, out double startY)) project.StartPositionY = startY;

            try
            {
                project.Save(dialog.FileName);
                this.projectFilePath = dialog.FileName;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to save project '{dialog.FileName}': {ex.Message}");
            }
        }

        private void UpdateSourceVisibility()
        {
            if (this.SvgOptions == null || this.Editor == null || this.FontBox == null || this.WrapTextOptions == null) return;
            var svg = this.SourceSvgRadio.IsChecked == true;
            var textVisibility = svg ? Visibility.Collapsed : Visibility.Visible;
            this.SvgOptions.Visibility = svg ? Visibility.Visible : Visibility.Collapsed;
            this.Editor.Visibility = textVisibility;
            this.FontBox.Visibility = textVisibility;
            this.WrapTextOptions.Visibility = textVisibility;
        }

        /// <summary>
        /// Switch between plotting the text and the SVG file
        /// </summary>
        private async void Source_Checked(object sender, RoutedEventArgs e)
        {
            this.UpdateSourceVisibility();
            if (!loaded) return;
            this.plotJobFromControlValues.Source = this.SourceSvgRadio.IsChecked == true ? PlotSource.Svg : PlotSource.Text;
            await this.MyPreviewRenderer.ClearLiveView();
            await this.DrawPreview();
        }

        private async void ButtonLoadSvg_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "SVG files (*.svg)|*.svg|All files (*.*)|*.*",
                Title = "Load SVG file",
            };
            if (dialog.ShowDialog(this) != true) return;
            await this.LoadSvgFile(dialog.FileName);
        }

        private async void ButtonImageToSvg_Click(object sender, RoutedEventArgs e)
        {
            var window = new GCodePlotter.Image2Svg.ImageToSvgWindow { Owner = this };
            if (window.ShowDialog() == true && window.SavedFilePath != null) await this.LoadSvgFile(window.SavedFilePath);
        }

        private async Task LoadSvgFile(string fileName)
        {
            SvgDrawing drawing;
            try
            {
                drawing = SvgReader.ReadFile(fileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to read SVG file '{fileName}': {ex.Message}");
                return;
            }

            if (drawing.Shapes.Count == 0)
            {
                MessageBox.Show($"The SVG file '{fileName}' contains no plottable paths.");
                return;
            }

            this.plotJobFromControlValues.SvgDrawing = drawing;
            this.svgFilePath = fileName;
            this.svgColorItems.Clear();
            foreach (var color in drawing.Colors) this.svgColorItems.Add(new SvgColorItem(color.ColorHex, color.ShapeCount));
            this.plotJobFromControlValues.SvgColors = this.GetSelectedSvgColors();

            this.SvgFileNameText.Text = Path.GetFileName(fileName);
            this.SvgFileNameText.ToolTip = fileName;
            this.SvgColorsLabel.Visibility = Visibility.Visible;
            this.ButtonSvgAllColors.IsEnabled = true;
            this.ButtonSvgNoColors.IsEnabled = true;
            this.ButtonSvgRotateLeft.IsEnabled = true;
            this.ButtonSvgRotateRight.IsEnabled = true;
            this.SourceSvgRadio.IsEnabled = true;

            if (this.SourceSvgRadio.IsChecked == true)
            {
                await this.MyPreviewRenderer.ClearLiveView();
                await this.DrawPreview();
            }
            else
            {
                this.SourceSvgRadio.IsChecked = true; // triggers redraw
            }
        }

        private async void SvgColorCheckBox_Click(object sender, RoutedEventArgs e) => await this.SvgColorSelectionChanged();

        private async void ButtonSvgAllColors_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in this.svgColorItems) item.IsSelected = true;
            await this.SvgColorSelectionChanged();
        }

        private async void ButtonSvgNoColors_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in this.svgColorItems) item.IsSelected = false;
            await this.SvgColorSelectionChanged();
        }

        private async void ButtonSvgRotateLeft_Click(object sender, RoutedEventArgs e) => await this.RotateSvg(-90);

        private async void ButtonSvgRotateRight_Click(object sender, RoutedEventArgs e) => await this.RotateSvg(90);

        private async Task RotateSvg(int degrees)
        {
            var rotation = SvgDrawing.NormalizeRotation(this.plotJobFromControlValues.SvgRotationDegrees + degrees);
            this.plotJobFromControlValues.SvgRotationDegrees = rotation;
            this.SvgRotationText.Text = $"{rotation}°";
            if (this.plotJobFromControlValues.Source != PlotSource.Svg) return;
            await this.MyPreviewRenderer.ClearLiveView();
            await this.DrawPreview();
        }

        private async Task SvgColorSelectionChanged()
        {
            this.plotJobFromControlValues.SvgColors = this.GetSelectedSvgColors();
            if (this.plotJobFromControlValues.Source != PlotSource.Svg) return;
            await this.MyPreviewRenderer.ClearLiveView();
            await this.DrawPreview();
        }

        private HashSet<string> GetSelectedSvgColors() =>
            new HashSet<string>(this.svgColorItems.Where(i => i.IsSelected).Select(i => i.ColorHex));

        #endregion

        #region Action buttons

        /// <summary>
        /// Connect to the real plotter hardware
        /// </summary>
        private async void ButtonConnect_Click(object sender, RoutedEventArgs e)
        {
            this.ButtonConnect.IsEnabled = false;
            if (this.plotterRealHardware == null)
            {
                // set up plotter hardware
                var comportName = this.ComPortInput.SelectedItem as string;
                if (string.IsNullOrWhiteSpace(comportName))
                {
                    MessageBox.Show("No COM port selected!");
                    this.ButtonConnect.IsEnabled = true;
                    return;
                }
                var hardware = new SovolS01Plotter(comportName) { Log = this.AppendConnectionLog };
                this.AppendConnectionLog($"Connecting to '{comportName}'...");
                var result = await hardware.GetReady();
                if (result.Success == false)
                {
                    MessageBox.Show($"Error set up plotter on port '{comportName}':{result.ErrorMessage}");
                    this.ButtonConnect.IsEnabled = true;
                    return;
                }
                this.plotterRealHardware = hardware;
                this.ManualMover.Plotter = hardware;
                this.ComPortInput.IsEnabled = false; // can't change com port after init
                this.ButtonRefreshPorts.IsEnabled = false;
                this.PositionBox.IsEnabled = true;
                this.ButtonPlot.IsEnabled = true;
            }
        }

        private void ButtonRefreshPorts_Click(object sender, RoutedEventArgs e) => this.RefreshComPorts();

        private void RefreshComPorts()
        {
            var selected = this.ComPortInput.SelectedItem as string;
            var ports = ComPortFinder.GetUsablePortNames();
            this.ComPortInput.ItemsSource = ports;
            this.ComPortInput.SelectedItem = ports.Contains(selected) ? selected : ports.LastOrDefault();
            this.AppendConnectionLog(ports.Length == 0 ? "No usable COM ports found." : $"COM ports found: {string.Join(", ", ports)}");
        }

        private void AppendConnectionLog(string message)
        {
            this.Dispatcher.BeginInvoke(() =>
            {
                var lines = this.ConnectionLog.LineCount;
                if (lines > 500) this.ConnectionLog.Text = this.ConnectionLog.Text.Substring(this.ConnectionLog.GetCharacterIndexFromLineIndex(lines - 400));
                this.ConnectionLog.AppendText($"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
                this.ConnectionLog.ScrollToEnd();
            });
        }

        /// <summary>
        /// Run the plot job on the real plotter hardware
        /// </summary>
        private async void ButtonPlot_Click(object sender, RoutedEventArgs e)
        {
            this.plotterScreenLivePlot.DelayMsPerPath = 1;

            if (int.TryParse(this.StartPosXInput.Text, out int x))
            {
                if (int.TryParse(this.StartPosYInput.Text, out int y))
                {
                    this.plotJobFromControlValues.Origin = new GCodePlotter.Text2Path.PlotPoint { X = x, Y = y };
                    await this.RunJob(new[] { plotterScreenLivePlot, plotterRealHardware }, this.plotJobFromControlValues);
                }
            }
        }

        /// <summary>
        /// Simulate the plot job virtual on screen
        /// </summary>
        private async void ButtonSimulate_Click(object sender, RoutedEventArgs e)
        {
            this.plotterScreenLivePlot.DelayMsPerPath = 25;
            await this.RunJob(new[] { this.plotterScreenLivePlot }, this.plotJobFromControlValues);
        }

        /// <summary>
        /// Stop the actual plot job
        /// </summary>
        private void ButtonCancel_Click(object sender, RoutedEventArgs e) => this.actualRobRunner?.CancelJob();

        /// <summary>
        /// Take the manual plotter position as origin of the plot job
        /// </summary>
        private void ButtonUseAsStartPos_Click(object sender, RoutedEventArgs e)
        {
            this.StartPosXInput.Text = ((int)ManualMover.ActualX).ToString();
            this.StartPosYInput.Text = ((int)ManualMover.ActualY).ToString();
        }

        #endregion

        #region job running

        /// <summary>
        /// Run the given job on the given plotters
        /// </summary>
        private async Task RunJob(IPlotter[] plotters, PlotJob plotJob)
        {
            var showProgress = !plotters.Contains(this.plotterScreenPreview);
            this.SetRunStatus(true);
            var complier = new PlotJobCompiler();
            var plotJobCompliled = complier.Compile(plotJob);
            this.actualRobRunner = new PlotJobRunner();
            if (showProgress)
            {
                this.PlotProgressPanel.Visibility = Visibility.Visible;
                this.actualRobRunner.Progress = (progress, remaining) =>
                {
                    this.PlotProgressBar.Value = progress * 100;
                    this.PlotProgressText.Text = remaining.HasValue
                        ? $"{progress:P0} - remaining approx. {(int)remaining.Value.TotalHours}:{remaining.Value.Minutes:00}:{remaining.Value.Seconds:00}"
                        : $"{progress:P0} - estimating remaining time...";
                };
            }
            var plotResult = await this.actualRobRunner.Run(plotJobCompliled, plotters);
            this.actualRobRunner = null;
            if (showProgress) this.PlotProgressText.Text = plotResult.Success ? "100% - finished" : $"{this.PlotProgressBar.Value / 100:P0} - stopped";
            if (!plotResult.Success)
            {
                MessageBox.Show($"Plot not successful! {plotResult.ErrorMessage}");
            }
            this.SetRunStatus(false);
        }

        /// <summary>
        /// Enables or disables the buttons due to the actual 
        /// </summary>
        /// <param name="running"></param>
        private void SetRunStatus(bool running)
        {
            this.Editor.IsEnabled = !running;
            this.SourceBox.IsEnabled = !running;
            this.ButtonSimulate.IsEnabled = !running;
            this.ButtonPlot.IsEnabled = this.plotterRealHardware != null && running == false;
            this.ButtonCancel.IsEnabled = running;
        }

     


        #endregion


    }
}
