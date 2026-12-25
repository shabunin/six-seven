using System.Collections.Concurrent;

namespace MS.Internal.Text.TextInterface;

/// <summary>Finds and opens fonts. The original asks DirectWrite.</summary>
internal sealed class Factory
{
    private readonly IFontSourceCollectionFactory _collections;
    private readonly IFontSourceFactory _sources;
    private readonly ConcurrentDictionary<(string, uint, FontSimulations), FontFace> _faces = [];

    private Factory(IFontSourceCollectionFactory collections, IFontSourceFactory sources) => (_collections, _sources) = (collections, sources);

    internal static Factory Create(FactoryType factoryType, IFontSourceCollectionFactory fontSourceCollectionFactory, IFontSourceFactory fontSourceFactory) => new(fontSourceCollectionFactory, fontSourceFactory);

    internal FontFace CreateFontFace(Uri filePathUri, uint faceIndex) => CreateFontFace(filePathUri, faceIndex, FontSimulations.None);
    internal FontFace CreateFontFace(Uri filePathUri, uint faceIndex, FontSimulations fontSimulationFlags) =>
        _faces.GetOrAdd((filePathUri.AbsoluteUri, faceIndex, fontSimulationFlags), k => FontFace.Open(_sources.Create(k.Item1), k.Item2, k.Item3));

    internal FontCollection GetSystemFontCollection() => FontCollection.System;
    internal FontCollection GetFontCollection(Uri uri) => new(_collections.Create(uri.AbsoluteUri));
    internal TextAnalyzer CreateTextAnalyzer() => new();
    internal static bool IsLocalUri(Uri uri) => uri.IsFile && uri.IsLoopback && !uri.IsUnc;
}
