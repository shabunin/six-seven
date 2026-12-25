# System.Drawing outside Windows

`System.Drawing` from Microsoft draws through GDI+, and that is only in Windows: on Linux and macOS the library throws an exception at once. 10 apps need it: pictures, icons, print forms, their own controls of Windows Forms.

Now on the other systems our library draws, on top of Skia. On Windows the real GDI+ still does everything.

## How it is made

1. `System.Drawing.Common` is taken from the package of Microsoft (MIT) as it is. All types, checks and exceptions stay its own.
2. At build time, `tools/DrawingPatch` changes every call of Windows in it: if our library is turned on, the call goes to it, otherwise to where it went before.
3. Our library is in `src/Compat/Drawing`. It has 570 functions with the names of Windows: drawing, pictures, fonts, icons, device contexts.
4. The library of Microsoft wants to hear when the user changes the colors of the system. .NET throws at that outside Windows, so the same tool leads this call to our library too. There it does nothing: the colors of the system stay as they are while the program runs.

The changed files are put next to the program instead of the files of the package (`TakeOwnDrawing` in `Directory.Build.targets`). Apps know nothing about this.

With `SIXSEVEN_DRAWING=own` our library works on Windows too. This makes it easy to compare with the real one.

## What is checked against GDI+

The same scenes are drawn by the real GDI+ and by our library. The last column has the points that differ by more than 40 of 255.

| Scene | Differs |
|---|---|
| Shapes without smoothing | 0.6 % |
| Shapes with smoothing | 1.5 % |
| Shapes at an angle | 0.5 % |
| Brushes and gradients | 0.8 % |
| Pictures | 2.8 % |
| Text | 9.6 % |

In text the sizes, line breaks and places of lines are the same, only the edges of letters differ.

The same tests (`tests/SixSeven.Toolkits.Tests/Pictures.cs`) pass on Windows with GDI+, on Windows with our library, on Linux and on macOS.

## Printing

Outside Windows, `System.Drawing.Printing` prints to the printers of the WPF port, see [wpf-port.md](wpf-port.md#printing): "PDF file" is always there, on Linux and macOS the printers of CUPS are added to it. The printer context collects the pages and gives them to the printer at the end of the document. `PrinterSettings` and `PageSettings` know the paper, margins, orientation and number of copies of the printer, `PrintDialog` from Windows Forms shows the same dialog as WPF. On Windows everything stays with Windows itself, also with our drawing (`SIXSEVEN_DRAWING=own`): printing gives the same numbers.

Tests: `tests/SixSeven.Toolkits.Tests/Printed.cs`.

## What is missing

- EMF and WMF metafiles, and without them the print preview (`PrintPreviewDialog`, `PreviewPrintController`).
- Effects (`System.Drawing.Imaging.Effects`).
- The clipboard through OLE. The WPF clipboard works.

In all, 107 functions are left without a replacement. Such a call answers "no" and is seen in the messages of the program.

## Small differences

- A picture with a palette of 1, 4 or 8 bits gets another palette and pattern of points.
- PNG, JPEG, GIF and TIFF files have fewer metadata properties.
- There are no Windows fonts on Linux: instead of Segoe UI or Arial a similar one is taken, and the width of text is a little different.
