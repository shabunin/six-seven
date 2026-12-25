using System.Globalization;
using System.Text;
using SixSeven.Tui;
using SkiaSharp;

namespace SixSeven.Tools;

/// <summary>
/// Runs the program in a terminal that is only in memory, does what a script says, and draws what the terminal shows into pictures:
/// ConsoleProbe "wait 2;click 5 1;shot menu" [-- options of the program | -- gallery]
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        var at = Array.IndexOf(args, "--");
        var script = args.Length > 0 && at != 0 ? args[0] : "wait 3;shot a";
        var size = (Environment.GetEnvironmentVariable("CELLS") ?? "120x36").Split('x');
        var screen = new MemoryScreen(int.Parse(size[0], CultureInfo.InvariantCulture), int.Parse(size[1], CultureInfo.InvariantCulture)) { Patience = TimeSpan.FromHours(1) };
        Portable.Windows.On.TerminalHost.Elsewhere = screen;
        Ansi.TrueColor = true;
        Environment.SetEnvironmentVariable("SIXSEVEN_UI", null);
        new Thread(() =>
        {
            try { Play(screen, script); }
            catch (Exception e) { Console.Error.WriteLine(e); }
            Environment.Exit(0);
        }) { IsBackground = true }.Start();
        if (at >= 0 && args[(at + 1)..] is ["gallery"]) return Gallery.Program.Main(["--ui", "console"]);
        return SixSeven.Program.Main([.. at < 0 ? [] : args[(at + 1)..], "--ui", "console"]);
    }

    private static void Play(MemoryScreen screen, string script)
    {
        var folder = Environment.GetEnvironmentVariable("SHOTS") ?? ".";
        foreach (var step in script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = step.Split(' ', 2);
            var rest = p.Length > 1 ? p[1] : "";
            int[] N() => [.. rest.Split(' ').Select(static s => int.Parse(s, CultureInfo.InvariantCulture))];
            void Button(MouseButton b, int times = 1)
            {
                var n = N();
                screen.Send(new MouseEvent(MouseKind.Move, n[0], n[1]));
                for (var i = 0; i < times; i++)
                {
                    screen.Send(new MouseEvent(MouseKind.Down, n[0], n[1], b));
                    Thread.Sleep(40);
                    screen.Send(new MouseEvent(MouseKind.Up, n[0], n[1], b));
                    Thread.Sleep(40);
                }
            }
            switch (p[0])
            {
                case "wait": Thread.Sleep((int)(1000 * double.Parse(rest, CultureInfo.InvariantCulture))); continue;
                case "move": screen.Send(new MouseEvent(MouseKind.Move, N()[0], N()[1])); break;
                case "click": Button(MouseButton.Left); break;
                case "double": Button(MouseButton.Left, 2); break;
                case "right": Button(MouseButton.Right); break;
                case "wheel": screen.Send(new MouseEvent(MouseKind.Wheel, N()[0], N()[1], WheelDelta: N()[2])); break;
                case "drag":
                    var d = N();
                    screen.Send(new MouseEvent(MouseKind.Down, d[0], d[1], MouseButton.Left));
                    for (var i = 1; i <= 5; i++) { Thread.Sleep(40); screen.Send(new MouseEvent(MouseKind.Drag, d[0] + (d[2] - d[0]) * i / 5, d[1] + (d[3] - d[1]) * i / 5, MouseButton.Left)); }
                    screen.Send(new MouseEvent(MouseKind.Up, d[2], d[3], MouseButton.Left));
                    break;
                case "type": foreach (var r in rest.EnumerateRunes()) screen.Send(new KeyEvent(Key.Char, r.ToString())); break;
                case "key":
                    var parts = rest.Split('+');
                    var mods = parts[..^1].Aggregate(KeyMods.None, static (m, s) => m | Enum.Parse<KeyMods>(s, true));
                    screen.Send(Enum.TryParse<Key>(parts[^1], true, out var k) && parts[^1].Length > 1 ? new KeyEvent(k, "", mods) : new KeyEvent(Key.Char, parts[^1] is "Space" ? " " : parts[^1], mods));
                    break;
                case "size": screen.Resize(N()[0], N()[1]); break;
                case "shot":
                    Thread.Sleep(150);
                    Save(screen, Path.Combine(folder, rest + ".png"));
                    continue;
                case "text": Console.WriteLine(screen.Text); continue;
                case "tree": Tree(rest); continue;
                default: throw new ArgumentException($"Unknown step {step}");
            }
            Thread.Sleep(250);
        }
    }

    /// <summary>Writes what the windows are made of, from the first element on whose type has this name.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Tree(string from) => System.Windows.Application.Current.Dispatcher.Invoke(() =>
    {
        foreach (System.Windows.Window w in System.Windows.Application.Current.Windows) Branch(w, 0, from.Length == 0);

        void Branch(System.Windows.DependencyObject e, int depth, bool on)
        {
            on |= e.GetType().Name == from;
            if (on && e is System.Windows.FrameworkElement f)
                Console.WriteLine($"{new string(' ', depth)}{f.GetType().Name} {f.Name} {f.ActualWidth}x{f.ActualHeight} wants {f.DesiredSize}{(f.Visibility == System.Windows.Visibility.Visible ? "" : " " + f.Visibility)}{(f is System.Windows.Controls.TextBlock t ? " \"" + t.Text + "\"" : "")}");
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(e); i++) Branch(System.Windows.Media.VisualTreeHelper.GetChild(e, i), on ? depth + 1 : depth, on);
        }
    });

    /// <summary>Draws the cells with a font of the system, as a terminal does.</summary>
    private static void Save(MemoryScreen screen, string path)
    {
        const int w = 9, h = 19;
        var canvas = screen.Canvas;
        using var bitmap = new SKBitmap(canvas.Cols * w, canvas.Rows * h);
        using var c = new SKCanvas(bitmap);
        // Whichever of them is there: a name that is not gives a font with letters of different widths.
        using var mono = new[] { "Cascadia Mono", "DejaVu Sans Mono", "Noto Sans Mono", "Liberation Mono" }.Select(n => SKFontManager.Default.MatchFamily(n)).First(t => t != null)!;
        using var bold = SKTypeface.FromFamilyName(mono.FamilyName, SKFontStyle.Bold);
        using var paint = new SKPaint { IsAntialias = true };
        static SKColor Of(CellColor x, SKColor none) => x.IsDefault ? none : Shades.Rgb(x) is var (r, g, b) ? new(r, g, b) : none;
        for (var y = 0; y < canvas.Rows; y++)
            for (var x = 0; x < canvas.Cols; x++)
            {
                var cell = canvas[x, y];
                var ground = Of(cell.Style.Bg, SKColors.Black);
                var ink = Of(cell.Style.Fg, SKColors.LightGray);
                if (cell.Width == 0) continue;
                paint.Color = ground;
                c.DrawRect(x * w, y * h, w * cell.Width, h, paint);
                paint.Color = ink;
                if (cell.Style.Underlined) c.DrawRect(x * w, y * h + h - 3, w * cell.Width, 1, paint);
                var sign = cell.Rune.Value;
                if (sign is 0 or ' ') continue;
                if (Block(c, paint, sign, x * w, y * h, w, h)) continue;
                var text = cell.Rune.ToString() + (cell.Mark.Value == 0 ? "" : cell.Mark.ToString());
                var face = cell.Style.Bold ? bold : mono;
                if (!face.ContainsGlyph(sign)) face = SKFontManager.Default.MatchCharacter(sign) ?? face;
                using var font = new SKFont(face, 15) { Edging = SKFontEdging.Antialias };
                c.DrawText(text, x * w, y * h + 14.5f, font, paint);
            }
        if (screen.Cursor is var (cx, cy)) { paint.Color = SKColors.White; c.DrawRect(cx * w, cy * h + 1, 2, h - 2, paint); }
        c.Flush();
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    /// <summary>Lines and blocks have to meet, whatever the font does.</summary>
    private static bool Block(SKCanvas c, SKPaint p, int sign, int x, int y, int w, int h)
    {
        void R(double l, double t, double r, double b) => c.DrawRect(new SKRect((float)(x + l * w), (float)(y + t * h), (float)(x + r * w), (float)(y + b * h)), p);
        var quarters = " ▘▝▀▖▌▞▛▗▚▐▜▄▙▟█".IndexOf((char)sign);
        if (quarters > 0)
        {
            for (var q = 0; q < 4; q++) if ((quarters >> q & 1) != 0) R(q % 2 / 2.0, q / 2 / 2.0, q % 2 / 2.0 + .5, q / 2 / 2.0 + .5);
            return true;
        }
        var lines = " ╴╶─╵┘└┴╷┐┌┬│┤├┼".IndexOf((char)sign);
        if (lines <= 0) return false;
        double mx = Math.Floor(w / 2.0) / w, my = Math.Floor(h / 2.0) / h, ox = 1.0 / w, oy = 1.0 / h;
        if ((lines & 1) != 0) R(0, my, mx + ox, my + oy);
        if ((lines & 2) != 0) R(mx, my, 1, my + oy);
        if ((lines & 4) != 0) R(mx, 0, mx + ox, my + oy);
        if ((lines & 8) != 0) R(mx, my, mx + ox, 1);
        return true;
    }
}
