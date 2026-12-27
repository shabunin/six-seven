using System.Text;

namespace SixSeven.Core;

/// <summary>
/// The standard input and output of a program when they lead to a file or to another program. On Windows .NET takes the code page
/// of the console for them, which has only some letters, and which nobody at the other end knows.
/// </summary>
public static class StandardStreams
{
    // Without a BOM, for readers of JSON do not expect one. A letter that was cut in two becomes a replacement, and is no error.
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>
    /// Makes those that are redirected UTF-8, and opens them for that. A console is left as it is: its code page belongs to all
    /// that run in it, and a change would outlast this program.
    /// </summary>
    public static void UseUtf8()
    {
        // A BOM at the beginning of the input is no part of the text, as in a file.
        if (Console.IsInputRedirected) Console.SetIn(new StreamReader(Console.OpenStandardInput(), Utf8));
        if (Console.IsOutputRedirected) Console.SetOut(Writer(Console.OpenStandardOutput()));
        if (Console.IsErrorRedirected) Console.SetError(Writer(Console.OpenStandardError()));

        // Whoever reads gets each line at once, as from .NET itself.
        static StreamWriter Writer(Stream to) => new(to, Utf8) { AutoFlush = true };
    }
}
