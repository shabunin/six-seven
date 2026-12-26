using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Color = System.Drawing.Color;
using FontStyle = System.Drawing.FontStyle;
using Image = System.Drawing.Image;
using Pen = System.Drawing.Pen;
using Brushes = System.Drawing.Brushes;
using Pens = System.Drawing.Pens;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace SixSeven.Toolkits.Tests;

/// <summary>
/// System.Drawing. On Windows it is GDI+ that draws, elsewhere it is our library: the same numbers have to come out. With SIXSEVEN_DRAWING=own
/// ours is tested on Windows too.
/// </summary>
#pragma warning disable CA1416
public class Pictures : Desk
{
    private static Bitmap Draw(int width, int height, Action<Graphics> draw)
    {
        var b = new Bitmap(width, height);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.White);
        draw(g);
        return b;
    }
    private static readonly int White = Color.White.ToArgb(), Red = Color.Red.ToArgb(), Black = Color.Black.ToArgb(), Blue = Color.Blue.ToArgb();
    private static void At(Bitmap b, int color, params (int X, int Y)[] all) { foreach (var (x, y) in all) Assert.Equal((x, y, color.ToString("X")), (x, y, b.GetPixel(x, y).ToArgb().ToString("X"))); }
    private static void Near(double expected, double actual, double far) => Assert.InRange(actual, expected - far, expected + far);

    /// <summary>With numbers of whole points every one of them is known.</summary>
    [Fact]
    public void Shapes_cover_the_same_points()
    {
        using var b = Draw(60, 60, g =>
        {
            g.FillRectangle(Brushes.Red, 2, 3, 10, 5);
            g.DrawRectangle(Pens.Black, 20, 3, 10, 5);
            g.DrawLine(Pens.Blue, 2, 20, 12, 20);
            using var wide = new Pen(Color.Blue, 3);
            g.DrawLine(wide, 20, 20, 30, 20);
            g.FillPolygon(Brushes.Red, new Point[] { new(40, 10), new(50, 10), new(50, 20), new(40, 20) });
            using var dots = new Pen(Color.Black) { DashStyle = DashStyle.Dot };
            g.DrawLine(dots, 2, 30, 12, 30);
            g.TranslateTransform(30, 40);
            g.RotateTransform(90);
            g.FillRectangle(Brushes.Blue, 0, 0, 10, 4);
        });
        At(b, Red, (2, 3), (11, 7), (40, 10), (49, 19));
        At(b, White, (1, 3), (12, 7), (2, 2), (11, 8), (50, 19), (21, 4), (2, 21));
        At(b, Black, (20, 3), (30, 3), (30, 8), (20, 8), (25, 3), (2, 30), (4, 30), (10, 30));
        At(b, White, (31, 3), (3, 30), (5, 30));
        At(b, Blue, (2, 20), (12, 20), (20, 19), (20, 21), (29, 20), (26, 40), (29, 49));
        At(b, White, (20, 18), (20, 22), (30, 45), (25, 45), (28, 51));
    }

    [Fact]
    public void Smooth_edges_are_grey_and_halves_show_through()
    {
        using var b = Draw(40, 40, g =>
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.Black, 5, 5, 30, 30);
        });
        At(b, Black, (20, 20), (10, 20));
        Assert.Contains(Enumerable.Range(0, 40), x => b.GetPixel(x, 8).R is > 30 and < 220);
        using var h = new Bitmap(10, 10);
        using var g = Graphics.FromImage(h);
        using var half = new SolidBrush(Color.FromArgb(128, 255, 0, 0));
        g.FillRectangle(half, 0, 0, 10, 10);
        Assert.Equal(Color.FromArgb(128, 255, 0, 0).ToArgb(), h.GetPixel(5, 5).ToArgb());
        g.FillRectangle(Brushes.White, 0, 0, 5, 10);
        g.FillRectangle(half, 0, 0, 5, 10);
        Near(127, h.GetPixel(2, 2).G, 1);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.FillRectangle(Brushes.Transparent, 0, 0, 10, 10);
        Assert.Equal(0, h.GetPixel(5, 5).A);
    }

    [Fact]
    public void Brushes_run_from_one_colour_to_the_other()
    {
        using var line = new LinearGradientBrush(new Rectangle(0, 0, 100, 10), Color.Black, Color.White, LinearGradientMode.Horizontal);
        using var path = new GraphicsPath();
        path.AddRectangle(new Rectangle(0, 20, 40, 40));
        using var around = new PathGradientBrush(path) { CenterColor = Color.Black, SurroundColors = [Color.White] };
        using var hatch = new HatchBrush(HatchStyle.Horizontal, Color.Black, Color.White);
        using var tile = new Bitmap(2, 2);
        tile.SetPixel(0, 0, Color.Red); tile.SetPixel(1, 1, Color.Red); tile.SetPixel(1, 0, Color.Blue); tile.SetPixel(0, 1, Color.Blue);
        using var picture = new TextureBrush(tile);
        using var b = Draw(100, 100, g =>
        {
            g.FillRectangle(line, 0, 0, 100, 10);
            g.FillRectangle(around, 0, 20, 40, 40);
            g.FillRectangle(hatch, 50, 24, 16, 16);
            g.FillRectangle(picture, 50, 50, 10, 10);
        });
        Near(0, b.GetPixel(0, 5).R, 2); Near(128, b.GetPixel(50, 5).R, 2); Near(252, b.GetPixel(99, 5).R, 2);
        Near(0, b.GetPixel(20, 40).R, 16); Near(250, b.GetPixel(0, 40).R, 12); Near(128, b.GetPixel(10, 40).R, 12);
        At(b, Black, (50, 24), (60, 24), (60, 32));
        At(b, White, (50, 25), (60, 31));
        At(b, Red, (50, 50), (51, 51));
        At(b, Blue, (51, 50), (50, 51));
    }

    [Fact]
    public void Text_has_a_size_and_stays_in_its_box()
    {
        using var b = new Bitmap(300, 200);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.White);
        using var f = new Font("Arial", 20, GraphicsUnit.Pixel);
        var one = g.MeasureString("Hello", f);
        Near(25, one.Height, 4);
        Near(55, one.Width, 8);
        // Each more line is as high as the font says.
        Near(2 * f.GetHeight(g), g.MeasureString("a\nb\nc", f).Height - g.MeasureString("a", f).Height, 3);
        Assert.Equal(SizeF.Empty, g.MeasureString("", f));
        Assert.True(g.MeasureString("Hello", f, 1000, StringFormat.GenericTypographic).Width < one.Width);
        Assert.Equal(g.MeasureString("x", f).Width, g.MeasureString("x  ", f).Width, .01);
        g.MeasureString("one two three four five six", f, new SizeF(90, 60), null, out var fitted, out var lines);
        Assert.Equal(3, lines);
        Assert.InRange(fitted, 10, 25);

        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("HHH", f, Brushes.Black, new RectangleF(100, 100, 100, 50), middle);
        var (left, top, right, bottom) = Dark(b);
        Near(150, (left + right) / 2.0, 3);
        Near(125, (top + bottom) / 2.0, 5);
        Assert.InRange(right - left, 35, 60);

        middle.SetMeasurableCharacterRanges([new(0, 1), new(2, 1)]);
        var parts = g.MeasureCharacterRanges("HHH", f, new RectangleF(100, 100, 100, 50), middle).Select(r => r.GetBounds(g)).ToList();
        Assert.True(parts[0].Right < parts[1].Left);
        Near(parts[0].Width, parts[1].Width, 1.1);
    }
    private static (int, int, int, int) Dark(Bitmap b)
    {
        var all = from x in Enumerable.Range(0, b.Width) from y in Enumerable.Range(0, b.Height) where b.GetPixel(x, y).R < 128 select (x, y);
        return (all.Min(p => p.x), all.Min(p => p.y), all.Max(p => p.x), all.Max(p => p.y));
    }

    [Fact]
    public void Text_can_be_a_path_stand_upright_and_lose_its_end()
    {
        using var path = new GraphicsPath();
        path.AddString("H", FontFamily.GenericSansSerif, (int)FontStyle.Bold, 100, new Point(0, 0), StringFormat.GenericTypographic);
        var r = path.GetBounds();
        Assert.InRange(r.Height, 60, 85);
        Assert.InRange(r.Width, 45, 80);
        using var f = new Font("Arial", 20, GraphicsUnit.Pixel);
        using var upright = new StringFormat(StringFormatFlags.DirectionVertical);
        using var b = Draw(200, 100, g => g.DrawString("HHHHH", f, Brushes.Black, 50, 5, upright));
        var (left, top, right, bottom) = Dark(b);
        Assert.True(bottom - top > 2 * (right - left) && left > 45);
        using var cut = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
        using var c = Draw(200, 40, g => g.DrawString("a text that is much too long for this", f, Brushes.Black, new RectangleF(10, 5, 80, 30), cut));
        (left, _, right, _) = Dark(c);
        Assert.InRange(right, 70, 90);
    }

    [Fact]
    public void Clips_states_and_containers_come_and_go()
    {
        using var b = Draw(100, 100, g =>
        {
            g.SetClip(new Rectangle(10, 10, 20, 20));
            g.TranslateTransform(5, 5);
            Assert.Equal(new RectangleF(5, 5, 20, 20), g.ClipBounds);
            Assert.True(g.IsVisible(5, 5));
            Assert.False(g.IsVisible(25, 25));
            var was = g.Save();
            g.ResetTransform();
            g.ResetClip();
            g.Restore(was);
            Assert.Equal(5, g.Transform.OffsetX);
            g.FillRectangle(Brushes.Red, 0, 0, 100, 100);
            g.ResetClip();
            g.ResetTransform();
            using var ring = new Region(new Rectangle(50, 50, 30, 30));
            ring.Exclude(new Rectangle(60, 60, 10, 10));
            g.FillRegion(Brushes.Blue, ring);
            var inner = g.BeginContainer(new Rectangle(0, 80, 10, 10), new Rectangle(0, 0, 100, 100), GraphicsUnit.Pixel);
            Assert.True(g.Transform.IsIdentity);
            g.FillRectangle(Brushes.Black, 0, 0, 100, 100);
            g.EndContainer(inner);
            g.PageUnit = GraphicsUnit.Inch;
            var p = new PointF[] { new(1, .5f) };
            g.TransformPoints(CoordinateSpace.Device, CoordinateSpace.World, p);
            Assert.Equal(new PointF(96, 48), p[0]);
        });
        At(b, Red, (10, 10), (29, 29));
        At(b, White, (9, 10), (30, 29), (60, 60), (69, 69), (11, 85));
        At(b, Blue, (50, 50), (59, 60), (70, 69), (79, 79));
        At(b, Black, (0, 80), (9, 89));
    }

    [Fact]
    public void Pictures_go_into_files_and_come_back()
    {
        using var b = new Bitmap(16, 12);
        for (var y = 0; y < 12; y++) for (var x = 0; x < 16; x++) b.SetPixel(x, y, Color.FromArgb(x < 3 ? 100 : 255, 16 * x, 20 * y, 50));
        foreach (var format in new[] { ImageFormat.Png, ImageFormat.Bmp, ImageFormat.Tiff, ImageFormat.Jpeg, ImageFormat.Gif })
        {
            var s = new MemoryStream();
            b.Save(s, format);
            s.Position = 0;
            using var back = (Bitmap)Image.FromStream(s);
            Assert.Equal((16, 12), (back.Width, back.Height));
            Assert.Equal(format.Guid, back.RawFormat.Guid);
            var (is_, was) = (back.GetPixel(10, 5), b.GetPixel(10, 5));
            var far = format == ImageFormat.Jpeg || format == ImageFormat.Gif ? 60 : 0;
            Near(was.R, is_.R, far); Near(was.G, is_.G, far); Near(was.B, is_.B, far);
        }
        var file = Path.Combine(Path.GetTempPath(), $"net-{Environment.ProcessId}.png");
        try
        {
            b.Save(file);
            using var again = Image.FromFile(file);
            Assert.Equal(b.Size, again.Size);
        }
        finally { File.Delete(file); }
        Assert.Throws<ArgumentException>(() => Image.FromStream(new MemoryStream([1, 2, 3, 4])));
    }

    [Fact]
    public void Points_can_be_had_turned_and_changed()
    {
        using var b = new Bitmap(3, 2);
        b.SetPixel(0, 0, Color.Red); b.SetPixel(2, 0, Color.Blue); b.SetPixel(0, 1, Color.Black);
        var d = b.LockBits(new Rectangle(0, 0, 3, 2), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        Assert.Equal(12, d.Stride);
        Assert.Equal(Red, Marshal.ReadInt32(d.Scan0));
        Marshal.WriteInt32(d.Scan0, 4, White);
        b.UnlockBits(d);
        At(b, White, (1, 0));
        d = b.LockBits(new Rectangle(0, 0, 3, 2), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        Assert.Equal((12, 255, 0), (d.Stride, Marshal.ReadByte(d.Scan0, 2), Marshal.ReadByte(d.Scan0, 0)));
        b.UnlockBits(d);

        using (var t = (Bitmap)b.Clone())
        {
            t.RotateFlip(RotateFlipType.Rotate90FlipNone);
            Assert.Equal(new Size(2, 3), t.Size);
            At(t, Red, (1, 0)); At(t, Black, (0, 0)); At(t, Blue, (1, 2));
            t.RotateFlip(RotateFlipType.Rotate270FlipX);
            Assert.Equal(new Size(3, 2), t.Size);
        }
        using (var part = b.Clone(new Rectangle(1, 0, 2, 1), PixelFormat.Format32bppArgb)) { Assert.Equal(new Size(2, 1), part.Size); At(part, Blue, (1, 0)); }
        using (var large = new Bitmap(b, 30, 20)) Assert.Equal(new Size(30, 20), large.Size);

        using var grey = new ImageAttributes();
        grey.SetColorMatrix(new([[.3f, .3f, .3f, 0, 0], [.59f, .59f, .59f, 0, 0], [.11f, .11f, .11f, 0, 0], [0, 0, 0, 1, 0], [0, 0, 0, 0, 1]]));
        using var c = Draw(10, 10, g => g.DrawImage(b, new Rectangle(0, 0, 3, 2), 0, 0, 3, 2, GraphicsUnit.Pixel, grey));
        Near(76, c.GetPixel(0, 0).R, 2); Near(76, c.GetPixel(0, 0).B, 2);
        b.MakeTransparent(Color.Blue);
        Assert.Equal(0, b.GetPixel(2, 0).A);
    }

    [Fact]
    public void Fonts_and_icons_of_the_system_are_there()
    {
        using (var f = new Font("No such font is anywhere", 10)) Assert.False(string.IsNullOrEmpty(f.Name));
        Assert.Throws<ArgumentException>(() => new FontFamily("No such font is anywhere"));
        Assert.NotEmpty(FontFamily.Families);
        using (var all = new InstalledFontCollection()) Assert.NotEmpty(all.Families);
        Assert.Equal(9, System.Drawing.SystemFonts.MessageBoxFont!.SizeInPoints, .1);
        Assert.Equal(new Size(32, 32), SystemIcons.Warning.Size);
        using var b = Draw(40, 40, g => g.DrawIcon(SystemIcons.Error, 4, 4));
        Assert.NotEqual(White, b.GetPixel(20, 10).ToArgb());
        At(b, White, (1, 1));
        var s = new MemoryStream();
        SystemIcons.Information.Save(s);
        s.Position = 0;
        using var back = new Icon(s);
        Assert.Equal(new Size(32, 32), back.Size);
        using var picture = back.ToBitmap();
        Assert.Equal(0, picture.GetPixel(0, 0).A);
        Assert.Contains(ImageCodecInfo.GetImageEncoders(), c => c.MimeType == "image/png" && c.FormatID == ImageFormat.Png.Guid);
        Assert.Equal(Color.FromArgb(255, 136, 0), ColorTranslator.FromHtml("#FF8800"));
    }

    /// <summary>The way that most apps take from one to the other.</summary>
    [Fact]
    public void Bitmaps_and_icons_go_over_to_WPF() => On(() =>
    {
        using var b = Draw(8, 6, g => g.FillRectangle(Brushes.Red, 0, 0, 4, 6));
        var of = Imaging.CreateBitmapSourceFromHBitmap(b.GetHbitmap(), 0, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        Assert.Equal((8, 6), (of.PixelWidth, of.PixelHeight));
        var row = new int[8];
        of.CopyPixels(new(0, 3, 8, 1), row, 32, 0);
        Assert.Equal((Red, White), (row[1], row[6]));
        var icon = Imaging.CreateBitmapSourceFromHIcon(SystemIcons.Information.Handle, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        Assert.Equal((32, 32), (icon.PixelWidth, icon.PixelHeight));
        var middle = new int[1];
        new FormatConvertedBitmap(icon, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(new(8, 16, 1, 1), middle, 4, 0);
        Assert.Equal(255, middle[0] >> 24 & 255);
    });

    /// <summary>
    /// An icon is a picture of its own. Most apps make one of a bitmap for a window or for the tray, and put the bitmap
    /// away at once: the icon has to stay as it was made.
    /// </summary>
    [Fact]
    public void An_icon_keeps_its_points_when_its_bitmap_is_gone()
    {
        nint icon;
        using (var b = Draw(16, 16, g => g.Clear(Color.Red)))
        {
            icon = b.GetHicon();
            // The bitmap may also change after that.
            using var g = Graphics.FromImage(b);
            g.Clear(Color.Blue);
        }
        // Others come after it. They are as large, so one of them gets the memory that the bitmap had.
        var others = Enumerable.Range(0, 300).Select(_ => Draw(16, 16, g => g.Clear(Color.Blue))).ToList();
        try
        {
            using (var all = Draw(16, 16, g => others.ForEach(o => g.DrawImage(o, 0, 0)))) At(all, Blue, (8, 8));
            using var back = Bitmap.FromHicon(icon);
            At(back, Red, (0, 0), (8, 8), (15, 15));
        }
        finally { others.ForEach(o => o.Dispose()); }
    }

    [Fact]
    public void Drawing_behind_the_scene_comes_out_at_once()
    {
        using var b = Draw(30, 20, g =>
        {
            using var buffer = BufferedGraphicsManager.Current.Allocate(g, new Rectangle(0, 0, 30, 20));
            buffer.Graphics.Clear(Color.Blue);
            buffer.Graphics.FillRectangle(Brushes.Red, 5, 5, 5, 5);
            buffer.Render();
        });
        At(b, Blue, (0, 0), (29, 19), (10, 10));
        At(b, Red, (5, 5), (9, 9));
    }
}
