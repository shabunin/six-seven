using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Portable.Windows;
using SkiaSharp;

namespace SixSeven.TryApps;

internal sealed partial class OneApp
{
    private const string Screen = "Screensaver / image";
    private static void InvokeButton(FrameworkElement panel, string caption)
    {
        var button = PanelControls.Tree(panel).OfType<Button>().Single(b => Texts(b).Contains(caption) && b.IsEnabled);
        ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
    }

    // WAGO commits the module index and telegram delay to the project's binary
    // data on Export. Readers get only the project, never the exported XML.
    private void ExportWagoSettings(FrameworkElement ui)
    {
        var path = Path.Combine(_folder, "edited.xml");
        Portable.Windows.HiddenHost.Picker = ask =>
        {
            if (!ask.Save || ask.Folder) return null;
            Portable.Windows.HiddenHost.Picker = null;
            return [path];
        };
        InvokeButton(ui, "Export");
        _readyAt = Environment.TickCount64 + 10000;
        _ready = () => File.Exists(path) && new FileInfo(path).Length > 0;
    }

    private void PickTestImage(FrameworkElement panel, PanelCheck check)
    {
        check.Field = Screen;
        check.Before = ImageValue(panel);
        var path = Path.Combine(_folder, "sample.bmp");
        MakePattern(path, 320, 240);
        HiddenHost.Picker = ask =>
        {
            if (ask.Save || ask.Folder) return null;
            HiddenHost.Picker = null;
            return [path];
        };
        InvokeButton(panel, "Open Image");
    }

    // A one-bit bitmap. Check the preview displayed by the vendor, not the input file.
    private string ImagePattern => _read?.Step == ReaderStep.EditAgain ? "0100101110001101" : "1011010001110010";
    private void MakePattern(string path, int width, int height)
    {
        using var file = new BinaryWriter(File.Create(path));
        int stride = width / 8;
        file.Write((ushort)0x4D42);
        file.Write(62 + stride * height);
        file.Write(0);
        file.Write(62);
        file.Write(40);
        file.Write(width);
        file.Write(height);
        file.Write((ushort)1);
        file.Write((ushort)1);
        file.Write(0);
        file.Write(stride * height);
        file.Write(3780);
        file.Write(3780);
        file.Write(2);
        file.Write(2);
        file.Write(0);
        file.Write(0xFFFFFF);
        for (int y = height - 1; y >= 0; y--)
            for (int x = 0; x < stride; x++)
                file.Write((byte)(ImagePattern[4 * (y * 4 / height) + x * 4 / stride] == '1' ? 255 : 0));
    }

    private string? ImageValue(FrameworkElement ui)
    {
        var image = PanelControls.Tree(ui).OfType<Image>().FirstOrDefault(i =>
            i.Source != null && i.ActualWidth >= 255 && i.ActualHeight >= 190);
        if (image == null || Eyes.Draw(_window) is not { } pixels) return null;
        using var shot = SKBitmap.Decode(pixels);
        var p = image.TranslatePoint(new Point(), _window);
        var value = "";
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                int col = (int)(p.X + (x + .5) * image.ActualWidth / 4);
                int row = (int)(p.Y + (y + .5) * image.ActualHeight / 4);
                if (col < 0 || col >= shot.Width || row < 0 || row >= shot.Height) return null;
                var c = shot.GetPixel(col, row);
                value += c.Red + c.Blue + c.Green > 384 ? '1' : '0';
            }
        return value;
    }
}
