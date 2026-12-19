// GCode plotter
// https://github.com/Springwald/GCodePlotter
//
// (C) 2021 Daniel Springwald, Bochum Germany
// Springwald Software  -   www.springwald.de
// daniel@springwald.de -  +49 234 298 788 46
// All rights reserved
// Licensed under MIT License

using System.ComponentModel;
using System.Windows.Media;

namespace GCodePlotter.Controls
{
    /// <summary>
    /// A selectable color of the loaded SVG drawing
    /// </summary>
    public class SvgColorItem : INotifyPropertyChanged
    {
        private bool isSelected = true;

        public event PropertyChangedEventHandler PropertyChanged;

        public SvgColorItem(string colorHex, int shapeCount)
        {
            this.ColorHex = colorHex;
            this.ShapeCount = shapeCount;
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorHex));
            brush.Freeze();
            this.Brush = brush;
        }

        public string ColorHex { get; }

        public int ShapeCount { get; }

        public Brush Brush { get; }

        public string Label => $"{this.ColorHex}  ({this.ShapeCount} {(this.ShapeCount == 1 ? "shape" : "shapes")})";

        public bool IsSelected
        {
            get => this.isSelected;
            set
            {
                if (this.isSelected == value) return;
                this.isSelected = value;
                this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }
}
