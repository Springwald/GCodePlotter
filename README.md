# GCodePlotter

Edits and sends written text or SVG drawings to a 2D plotter (e.g. the Sovol SO-1).

![Screenshot](images/screenshot.png)

## Features

### Plot text
- Free text editor with any installed font (single-line plotter fonts such as *1CAMBam_Stick* are preferred automatically)
- Font size in mm
- Horizontal alignment: left, center, right
- Optional word wrap at the end of the drawing area
- Optional removal of empty lines

### Plot SVG files
- Load SVG files and plot their paths
- Select which colors of the drawing should be plotted
- Rotate the drawing in 90° steps; it is fitted into the drawing area automatically

### Convert images to SVG
- Separate window to convert JPG/PNG images into plotter-friendly SVG files
- Live preview before saving
- Technical styles (hatching, squiggle lines, spiral) and artistic styles (contour lines, flow lines, sketch)
- Simple settings: size, lightness, contrast, detail, shading, pen width, invert – with a reset button
- Paths are sorted and joined to keep pen lifts and plot time low; an estimated plot time is shown

### Projects
- Save the current project (text, font, alignment, drawing area, start position, SVG file, colors, rotation) as JSON file (`*.gplot.json`)
- Load saved projects again

### Plotting
- Selectable COM port (Bluetooth and virtual ports are hidden)
- Connection log with diagnostic output
- Manual positioning of the pen and "use as start position"
- Preview and simulation on screen before plotting
- Fewer pen lifts: paths whose end and start are closer than 0.03 mm are plotted as one line
- Progress in percent and estimated remaining time

### Layout
- Compact layout: project, position and plotter controls at the top, drawing area and font settings side by side
- Text and SVG options are only shown for the selected source

![Paper](images/paper.jpg)

![Sovol](images/sovol.jpg)
