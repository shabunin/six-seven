// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Changed for SixSeven: see THIRD-PARTY-NOTICES.txt.

using System.Collections.Concurrent;
using System.Linq;
using Interlocked = System.Threading.Interlocked;

namespace System.Windows;

/// <summary>The names under which Windows and .NET know the kinds of data on the clipboard.</summary>
internal static class DataFormatNames
{
    internal const string Text = "Text", UnicodeText = "UnicodeText", Dib = "DeviceIndependentBitmap", Bitmap = "Bitmap", Emf = "EnhancedMetafile", Wmf = "MetaFilePict",
        SymbolicLink = "SymbolicLink", Dif = "DataInterchangeFormat", Tiff = "TaggedImageFileFormat", OemText = "OEMText", Palette = "Palette", PenData = "PenData", Riff = "RiffAudio",
        WaveAudio = "WaveAudio", FileDrop = "FileDrop", Locale = "Locale", Html = "HTML Format", Rtf = "Rich Text Format", Csv = "CSV", String = "System.String", Serializable = "PersistentObject",
        Xaml = "Xaml", XamlPackage = "XamlPackage", InkSerializedFormat = "Ink Serialized Format", FileNameAnsi = "FileName", FileNameUnicode = "FileNameW", BinaryFormatBitmap = "System.Drawing.Bitmap",
        BinaryFormatMetafile = "System.Drawing.Imaging.Metafile";
}

public sealed class DataFormat
{
    public DataFormat(string name, int id)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0) throw new ArgumentException(SR.DataObject_EmptyFormatNotAllowed);
        (Name, Id) = (name, id);
    }

    public string Name { get; }
    public int Id { get; }
}

public static class DataFormats
{
    private static readonly ConcurrentDictionary<string, DataFormat> ByName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<int, DataFormat> ById = [];
    private static int s_next = 0xC100;

    static DataFormats()
    {
        (string, int)[] known =
        [
            (DataFormatNames.Text, 1), (DataFormatNames.Bitmap, 2), (DataFormatNames.Wmf, 3), (DataFormatNames.SymbolicLink, 4), (DataFormatNames.Dif, 5), (DataFormatNames.Tiff, 6), (DataFormatNames.OemText, 7),
            (DataFormatNames.Dib, 8), (DataFormatNames.Palette, 9), (DataFormatNames.PenData, 10), (DataFormatNames.Riff, 11), (DataFormatNames.WaveAudio, 12), (DataFormatNames.UnicodeText, 13),
            (DataFormatNames.Emf, 14), (DataFormatNames.FileDrop, 15), (DataFormatNames.Locale, 16),
        ];
        foreach (var (name, id) in known) ById[id] = ByName[name] = new(name, id);
        foreach (var name in new[] { DataFormatNames.Xaml, DataFormatNames.InkSerializedFormat }) GetDataFormat(name);
    }

    public static DataFormat GetDataFormat(int id) => ById.GetOrAdd(id, static i => new($"Format{i}", i));

    public static DataFormat GetDataFormat(string format)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (format.Length == 0) throw new ArgumentException(SR.DataObject_EmptyFormatNotAllowed);
        return ByName.GetOrAdd(format, static name =>
        {
            var made = new DataFormat(name, Interlocked.Increment(ref s_next));
            return ById[made.Id] = made;
        });
    }

    public static readonly string Text = DataFormatNames.Text;
    public static readonly string UnicodeText = DataFormatNames.UnicodeText;
    public static readonly string Dib = DataFormatNames.Dib;
    public static readonly string Bitmap = DataFormatNames.Bitmap;
    public static readonly string EnhancedMetafile = DataFormatNames.Emf;
    public static readonly string MetafilePicture = DataFormatNames.Wmf;
    public static readonly string SymbolicLink = DataFormatNames.SymbolicLink;
    public static readonly string Dif = DataFormatNames.Dif;
    public static readonly string Tiff = DataFormatNames.Tiff;
    public static readonly string OemText = DataFormatNames.OemText;
    public static readonly string Palette = DataFormatNames.Palette;
    public static readonly string PenData = DataFormatNames.PenData;
    public static readonly string Riff = DataFormatNames.Riff;
    public static readonly string WaveAudio = DataFormatNames.WaveAudio;
    public static readonly string FileDrop = DataFormatNames.FileDrop;
    public static readonly string Locale = DataFormatNames.Locale;
    public static readonly string Html = DataFormatNames.Html;
    public static readonly string Rtf = DataFormatNames.Rtf;
    public static readonly string CommaSeparatedValue = DataFormatNames.Csv;
    public static readonly string StringFormat = DataFormatNames.String;
    public static readonly string Serializable = DataFormatNames.Serializable;
    public static readonly string Xaml = DataFormatNames.Xaml;
    public static readonly string XamlPackage = DataFormatNames.XamlPackage;

    internal static string ConvertToDataFormats(TextDataFormat format) => format switch
    {
        TextDataFormat.Text => Text, TextDataFormat.Rtf => Rtf, TextDataFormat.Html => Html, TextDataFormat.CommaSeparatedValue => CommaSeparatedValue, TextDataFormat.Xaml => Xaml, _ => UnicodeText,
    };

    internal static bool IsValidTextDataFormat(TextDataFormat format) => format is >= TextDataFormat.Text and <= TextDataFormat.Xaml;
}
