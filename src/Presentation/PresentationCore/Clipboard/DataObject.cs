// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Changed for SixSeven: see THIRD-PARTY-NOTICES.txt.

#nullable enable
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Media.Imaging;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace System.Windows;

/// <summary>Data in several forms, for the clipboard and for dragging. The data stay objects: there is no OLE underneath.</summary>
public sealed class DataObject : ITypedDataObject, ComTypes.IDataObject
{
    /// <summary>Data that were put as JSON, with the type they had.</summary>
    private sealed record Json(string Type, byte[] Text);

    private readonly Dictionary<string, (object? Data, bool Convert)> _data = new(StringComparer.OrdinalIgnoreCase);
    private readonly IDataObject? _source;

    private static readonly string[][] Same =
    [
        [DataFormatNames.String, DataFormatNames.UnicodeText, DataFormatNames.Text, DataFormatNames.OemText],
        [DataFormatNames.FileDrop, DataFormatNames.FileNameUnicode, DataFormatNames.FileNameAnsi],
        [DataFormatNames.Bitmap, "System.Windows.Media.Imaging.BitmapSource", DataFormatNames.BinaryFormatBitmap, DataFormatNames.Dib],
    ];

    public DataObject() { }
    public DataObject(object data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data is IDataObject source) _source = source;
        else SetData(data);
    }
    public DataObject(string format, object data) => SetData(format, data);
    public DataObject(Type format, object data) => SetData(format, data);
    public DataObject(string format, object data, bool autoConvert) => SetData(format, data, autoConvert);

    internal IDataObject? Source => _source;

    private (object? Data, bool Convert)? Find(string format, bool autoConvert)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (_data.TryGetValue(format, out var exact)) return exact;
        if (!autoConvert || Same.FirstOrDefault(s => s.Contains(format, StringComparer.OrdinalIgnoreCase)) is not { } group) return null;
        foreach (var other in group)
            if (_data.TryGetValue(other, out var d) && d.Convert) return d;
        return null;
    }

    public object? GetData(string format, bool autoConvert)
    {
        if (_source != null) return _source.GetData(format, autoConvert);
        var data = Find(format, autoConvert)?.Data;
        return format.ToUpperInvariant() switch
        {
            "FILENAME" or "FILENAMEW" when data is string[] { Length: > 0 } files => new[] { files[0] },
            _ => data is Json json ? new MemoryStream(json.Text) : data,
        };
    }
    public object? GetData(string format) => GetData(format, true);
    public object? GetData(Type format) => GetData(NameOf(format));

    private static string NameOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.FullName!;
    }

    [CLSCompliant(false)]
    public bool TryGetData<T>(string format, Func<TypeName, Type?> resolver, bool autoConvert, [NotNullWhen(true), MaybeNullWhen(false)] out T data)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return TryGetData(format, autoConvert, out data);
    }
    public bool TryGetData<T>(string format, bool autoConvert, [NotNullWhen(true), MaybeNullWhen(false)] out T data)
    {
        data = default;
        if (string.IsNullOrWhiteSpace(format)) return false;
        if (_source is ITypedDataObject typed) return typed.TryGetData(format, autoConvert, out data);
        var found = _source != null ? _source.GetData(format, autoConvert) : Find(format, autoConvert)?.Data;
        if (found is Json json)
        {
            if (json.Type != typeof(T).FullName && !typeof(T).IsAssignableFrom(Type.GetType(json.Type))) return false;
            data = Text.Json.JsonSerializer.Deserialize<T>(json.Text);
            return data is not null;
        }
        if (found is not T value) return false;
        data = value;
        return true;
    }
    public bool TryGetData<T>(string format, [NotNullWhen(true), MaybeNullWhen(false)] out T data) => TryGetData(format, true, out data);
    public bool TryGetData<T>([NotNullWhen(true), MaybeNullWhen(false)] out T data) => TryGetData(NameOf(typeof(T)), true, out data);

    public bool GetDataPresent(Type format) => GetDataPresent(NameOf(format));
    public bool GetDataPresent(string format, bool autoConvert) => _source != null ? _source.GetDataPresent(format, autoConvert) : Find(format, autoConvert) != null;
    public bool GetDataPresent(string format) => GetDataPresent(format, true);

    public string[] GetFormats(bool autoConvert)
    {
        if (_source != null) return _source.GetFormats(autoConvert);
        var all = new List<string>();
        foreach (var (format, d) in _data)
            all.AddRange(autoConvert && d.Convert && Same.FirstOrDefault(s => s.Contains(format, StringComparer.OrdinalIgnoreCase)) is { } group ? group.Prepend(format) : [format]);
        return [.. all.Distinct(StringComparer.OrdinalIgnoreCase)];
    }
    public string[] GetFormats() => GetFormats(true);

    public void SetData(object? data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data is BitmapSource) SetData(DataFormats.Bitmap, data, true);
        else SetData(data.GetType(), data);
    }
    public void SetData(string format, object? data) => SetData(format, data, true);
    public void SetData(Type format, object? data) => SetData(NameOf(format), data);
    public void SetData(string format, object? data, bool autoConvert)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        if (format == DataFormats.Dib && autoConvert && data is BitmapSource) format = DataFormats.Bitmap;
        if (_source != null) _source.SetData(format, data, autoConvert);
        else _data[format] = (data, autoConvert);
    }

    public void SetDataAsJson<T>(T data) => SetDataAsJson(NameOf(typeof(T)), data);
    public void SetDataAsJson<T>(string format, T data)
    {
        ArgumentNullException.ThrowIfNull(data);
        SetData(format, data is string or Array or ValueType ? data : new Json(typeof(T).AssemblyQualifiedName!, Text.Json.JsonSerializer.SerializeToUtf8Bytes(data)), false);
    }

    public bool ContainsAudio() => GetDataPresent(DataFormats.WaveAudio, false);
    public bool ContainsFileDropList() => GetDataPresent(DataFormats.FileDrop, false);
    public bool ContainsImage() => GetDataPresent(DataFormats.Bitmap, false);
    public bool ContainsText() => ContainsText(TextDataFormat.UnicodeText);
    public bool ContainsText(TextDataFormat format) => GetDataPresent(Checked(format), false);

    internal static string Checked(TextDataFormat format) =>
        DataFormats.IsValidTextDataFormat(format) ? DataFormats.ConvertToDataFormats(format) : throw new InvalidEnumArgumentException(nameof(format), (int)format, typeof(TextDataFormat));

    public Stream? GetAudioStream() => GetData(DataFormats.WaveAudio, false) as Stream;
    public StringCollection GetFileDropList()
    {
        StringCollection files = [];
        if (GetData(DataFormats.FileDrop, true) is string[] names) files.AddRange(names);
        return files;
    }
    public BitmapSource? GetImage() => GetData(DataFormats.Bitmap, true) as BitmapSource;
    public string GetText() => GetText(TextDataFormat.UnicodeText);
    public string GetText(TextDataFormat format) => GetData(Checked(format), false) as string ?? string.Empty;

    public void SetAudio(byte[] audioBytes)
    {
        ArgumentNullException.ThrowIfNull(audioBytes);
        SetAudio(new MemoryStream(audioBytes));
    }
    public void SetAudio(Stream audioStream) => SetData(DataFormats.WaveAudio, audioStream, false);
    public void SetFileDropList(StringCollection fileDropList)
    {
        ArgumentNullException.ThrowIfNull(fileDropList);
        SetData(DataFormats.FileDrop, fileDropList.Cast<string>().ToArray(), true);
    }
    public void SetImage(BitmapSource image) => SetData(DataFormats.Bitmap, image, true);
    public void SetText(string textData) => SetText(textData, TextDataFormat.UnicodeText);
    public void SetText(string textData, TextDataFormat format) => SetData(Checked(format), textData, false);

    public static void AddCopyingHandler(DependencyObject element, DataObjectCopyingEventHandler handler) => UIElement.AddHandler(element, CopyingEvent, handler);
    public static void RemoveCopyingHandler(DependencyObject element, DataObjectCopyingEventHandler handler) => UIElement.RemoveHandler(element, CopyingEvent, handler);
    public static void AddPastingHandler(DependencyObject element, DataObjectPastingEventHandler handler) => UIElement.AddHandler(element, PastingEvent, handler);
    public static void RemovePastingHandler(DependencyObject element, DataObjectPastingEventHandler handler) => UIElement.RemoveHandler(element, PastingEvent, handler);
    public static void AddSettingDataHandler(DependencyObject element, DataObjectSettingDataEventHandler handler) => UIElement.AddHandler(element, SettingDataEvent, handler);
    public static void RemoveSettingDataHandler(DependencyObject element, DataObjectSettingDataEventHandler handler) => UIElement.RemoveHandler(element, SettingDataEvent, handler);

    public static readonly RoutedEvent CopyingEvent = EventManager.RegisterRoutedEvent("Copying", RoutingStrategy.Bubble, typeof(DataObjectCopyingEventHandler), typeof(DataObject));
    public static readonly RoutedEvent PastingEvent = EventManager.RegisterRoutedEvent("Pasting", RoutingStrategy.Bubble, typeof(DataObjectPastingEventHandler), typeof(DataObject));
    public static readonly RoutedEvent SettingDataEvent = EventManager.RegisterRoutedEvent("SettingData", RoutingStrategy.Bubble, typeof(DataObjectSettingDataEventHandler), typeof(DataObject));

    private const int NotHere = unchecked((int)0x80004001);
    int ComTypes.IDataObject.DAdvise(ref FORMATETC pFormatetc, ADVF advf, IAdviseSink adviseSink, out int connection) { connection = 0; return NotHere; }
    void ComTypes.IDataObject.DUnadvise(int connection) => throw new NotImplementedException();
    int ComTypes.IDataObject.EnumDAdvise(out IEnumSTATDATA? enumAdvise) { enumAdvise = null; return NotHere; }
    IEnumFORMATETC ComTypes.IDataObject.EnumFormatEtc(DATADIR direction) => throw new NotImplementedException();
    int ComTypes.IDataObject.GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut) { formatOut = formatIn; return NotHere; }
    void ComTypes.IDataObject.GetData(ref FORMATETC format, out STGMEDIUM medium) => throw new NotImplementedException();
    void ComTypes.IDataObject.GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new NotImplementedException();
    int ComTypes.IDataObject.QueryGetData(ref FORMATETC format) => GetDataPresent(DataFormats.GetDataFormat((ushort)format.cfFormat).Name) ? 0 : unchecked((int)0x80040064);
    void ComTypes.IDataObject.SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release) => throw new NotImplementedException();
}
