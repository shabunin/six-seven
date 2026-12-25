// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Changed for SixSeven: see THIRD-PARTY-NOTICES.txt.

#nullable enable
using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Windows.Media.Imaging;

namespace System.Windows;

public static class Clipboard
{
    /// <summary>What this app has put there, for as long as nobody else puts something.</summary>
    private static (DataObject Data, string? Text)? s_own
    {
        get => Portable.Clipboard.Own is not { } d ? s_ofUser : d.CopiedData is ValueTuple<DataObject, string?> its ? its : null;
        set { if (Portable.Clipboard.Own is { } d) d.CopiedData = value; else s_ofUser = value; }
    }
    private static (DataObject Data, string? Text)? s_ofUser;

    public static void Clear()
    {
        s_own = null;
        Portable.Clipboard.SetText("");
    }

    public static IDataObject? GetDataObject()
    {
        var text = Portable.Clipboard.GetText();
        if (s_own is { } own && (own.Text ?? "") == (text ?? "")) return own.Data;
        s_own = null;
        var data = new DataObject();
        if (!string.IsNullOrEmpty(text)) data.SetData(DataFormats.UnicodeText, text, true);
        if (Portable.Clipboard.GetFiles() is { Length: > 0 } files) data.SetData(DataFormats.FileDrop, files, true);
        return data;
    }

    public static void SetDataObject(object data) => SetDataObject(data, false);
    public static void SetDataObject(object data, bool copy)
    {
        ArgumentNullException.ThrowIfNull(data);
        var d = data as DataObject ?? new DataObject(data);
        var text = d.GetData(DataFormats.UnicodeText, true) as string;
        s_own = (d, text);
        Portable.Clipboard.SetText(text ?? "");
    }

    public static bool IsCurrent(IDataObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return GetDataObject() is DataObject d && (d == data || d.Source == data);
    }
    public static void Flush() { }

    private static bool Contains(string format) => GetDataObject() is { } d && d.GetDataPresent(format, Converts(format) || IsText(format));
    private static bool Converts(string format) => format == DataFormats.FileDrop || format == DataFormats.Bitmap;
    private static bool IsText(string format) => format == DataFormats.Text || format == DataFormats.UnicodeText || format == DataFormats.OemText;
    private static object? Get(string format) => GetDataObject()?.GetData(format, Converts(format) || IsText(format));
    private static void Set(string format, object data)
    {
        var d = new DataObject();
        d.SetData(format, data, Converts(format) || IsText(format));
        SetDataObject(d, true);
    }

    public static bool ContainsAudio() => Contains(DataFormats.WaveAudio);
    public static bool ContainsData(string format)
    {
        ArgumentException.ThrowIfNullOrEmpty(format);
        return Contains(format);
    }
    public static bool ContainsFileDropList() => Contains(DataFormats.FileDrop);
    public static bool ContainsImage() => Contains(DataFormats.Bitmap);
    public static bool ContainsText() => Contains(DataFormats.UnicodeText);
    public static bool ContainsText(TextDataFormat format) => Contains(DataObject.Checked(format));

    public static Stream? GetAudioStream() => Get(DataFormats.WaveAudio) as Stream;
    public static object? GetData(string format)
    {
        ArgumentException.ThrowIfNullOrEmpty(format);
        return Get(format);
    }
    public static StringCollection GetFileDropList()
    {
        StringCollection files = [];
        if (Get(DataFormats.FileDrop) is string[] names) files.AddRange(names);
        return files;
    }
    public static BitmapSource? GetImage() => Get(DataFormats.Bitmap) as BitmapSource;
    public static string GetText() => GetText(TextDataFormat.UnicodeText);
    public static string GetText(TextDataFormat format) => Get(DataObject.Checked(format)) as string ?? string.Empty;

    public static void SetAudio(byte[] audioBytes)
    {
        ArgumentNullException.ThrowIfNull(audioBytes);
        SetAudio(new MemoryStream(audioBytes));
    }
    public static void SetAudio(Stream audioStream)
    {
        ArgumentNullException.ThrowIfNull(audioStream);
        Set(DataFormats.WaveAudio, audioStream);
    }
    public static void SetData(string format, object data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        ArgumentNullException.ThrowIfNull(data);
        Set(format, data);
    }
    public static void SetFileDropList(StringCollection fileDropList)
    {
        ArgumentNullException.ThrowIfNull(fileDropList);
        if (fileDropList.Count == 0) throw new ArgumentException(null, nameof(fileDropList));
        Set(DataFormats.FileDrop, fileDropList.Cast<string>().ToArray());
    }
    public static void SetImage(BitmapSource image)
    {
        ArgumentNullException.ThrowIfNull(image);
        Set(DataFormats.Bitmap, image);
    }
    public static void SetText(string text) => SetText(text, TextDataFormat.UnicodeText);
    public static void SetText(string text, TextDataFormat format)
    {
        ArgumentNullException.ThrowIfNull(text);
        Set(DataObject.Checked(format), text);
    }

    [CLSCompliant(false)]
    public static bool TryGetData<T>(string format, Func<TypeName, Type?> resolver, [NotNullWhen(true), MaybeNullWhen(false)] out T data)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return TryGetData(format, out data);
    }
    public static bool TryGetData<T>(string format, [NotNullWhen(true), MaybeNullWhen(false)] out T data)
    {
        data = default;
        return GetDataObject() is ITypedDataObject d && d.TryGetData(format, false, out data);
    }
    public static void SetDataAsJson<T>(string format, T data)
    {
        var d = new DataObject();
        d.SetDataAsJson(format, data);
        SetDataObject(d, true);
    }
}
