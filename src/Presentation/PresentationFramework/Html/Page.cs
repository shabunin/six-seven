#nullable enable
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Threading;

namespace Portable.Html;

/// <summary>
/// Shows pages as they are written, without scripts: what a WebBrowser has where there is no Internet Explorer, and what the help of the apps
/// needs. It is enough for the help and the reports that apps make, not for the sites of today.
/// </summary>
public sealed class Page
{
    private sealed record Place(Uri? Uri, byte[]? Content);
    private sealed record Content(string Text, Uri? At, Parcel? Parcel = null);

    private static readonly HttpClient Web = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
    private readonly List<Place> _been = [];
    private int _at = -1;
    private int _turn;
    private Dictionary<string, TextElement> _places = [];
    private Uri? _base;
    private Parcel? _parcel;

    public Page() => Viewer = new()
    {
        IsToolBarVisible = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        Document = new() { Background = System.Windows.Media.Brushes.White },
    };

    /// <summary>Whether the browser of the system cannot be put into our windows.</summary>
    internal static bool IsNeeded => !Portable.Windows.Host.Current.ShowsOthers;

    public FlowDocumentScrollViewer Viewer { get; }
    public string Title { get; private set; } = "";
    public Uri? Source => _at >= 0 ? _been[_at].Uri : null;
    public bool CanGoBack => _at > 0;
    public bool CanGoForward => _at < _been.Count - 1;

    /// <summary>Has pages and pictures that are in no file and not in the net, and says where they really are. It is asked first.</summary>
    public Func<Uri, (byte[] Content, Uri At)?>? Reader { get; init; }
    /// <summary>How pages are written that do not say it themselves.</summary>
    public string? Charset { get; init; }

    public event Action<NavigatingCancelEventArgs>? Navigating;
    public event Action<NavigationEventArgs>? Navigated;
    public event Action<NavigationEventArgs>? Loaded;

    public void Go(Uri uri) => Go(new Place(uri, null), true);
    public void Go(Stream page)
    {
        var all = new MemoryStream();
        page.CopyTo(all);
        Go(new Place(null, all.ToArray()), true);
    }
    /// <summary>Back when it is negative.</summary>
    public void Go(int steps)
    {
        if (_at + steps < 0 || _at + steps >= _been.Count) throw new COMException("There is no such page.", unchecked((int)0x80004005));
        Go(_been[_at += steps], false);
    }
    public void Refresh() { if (_at >= 0) Go(_been[_at], false); }

    private void Go(Place to, bool isNew)
    {
        var asked = new NavigatingCancelEventArgs(to.Uri, null, null, null, NavigationMode.New, null, null, true);
        Navigating?.Invoke(asked);
        if (asked.Cancel) return;
        if (isNew)
        {
            _been.RemoveRange(_at + 1, _been.Count - _at - 1);
            _been.Add(to);
            _at = _been.Count - 1;
        }
        var turn = ++_turn;
        // The one who asks goes on meanwhile, as ever.
        Viewer.Dispatcher.BeginInvoke(DispatcherPriority.Normal, async () =>
        {
            var content = to.Content != null ? Open(to.Content, null) : await Read(to.Uri!);
            var page = Node.Read(content.Text);
            var at = page.All.FirstOrDefault(n => n.Name == "base")?["href"] is { Length: > 0 } other && Uri.TryCreate(other, UriKind.Absolute, out var b) ? b : content.At;
            // One that was made from a path takes the # of a link for a part of the name.
            if (at is { IsFile: true }) at = new(at.AbsoluteUri);
            var styles = new Dictionary<string, string>();
            foreach (var sheet in page.All.Where(n => n.Name == "link" && n["rel"]?.Contains("stylesheet", StringComparison.OrdinalIgnoreCase) == true && n["href"] is { Length: > 0 }).Select(n => n["href"]!).Distinct())
                if (await Find(sheet, at, content.Parcel) is { } css) styles[sheet] = Node.Decode(css);
            if (turn != _turn) return;
            Navigated?.Invoke(new(to.Uri, null, null, null, null, true));
            (_base, _parcel) = (at, content.Parcel);
            var builder = new Builder(Follow, Picture, styles);
            Viewer.Document = builder.Build(page);
            (_places, Title) = (builder.Places, builder.Title);
            if (to.Uri is { IsAbsoluteUri: true, Fragment: ['#', _, ..] and var place }) Jump(Uri.UnescapeDataString(place[1..]));
            Loaded?.Invoke(new(to.Uri, null, null, null, null, true));
        });
    }

    private void Jump(string place)
    {
        if (_places.TryGetValue(place, out var there)) Viewer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, there.BringIntoView);
    }

    private void Follow(string to, string? window)
    {
        if (to.StartsWith('#')) { Jump(Uri.UnescapeDataString(to[1..])); return; }
        if (Address(to, _base) is not { } uri) return;
        if (Reader?.Invoke(uri) != null || uri.Scheme is "http" or "https" or "file" && Reader == null && window is null or "" or "_self" or "_top" or "_parent") Go(uri);
        // Never anything that would run here.
        else if (uri.Scheme is "http" or "https" or "mailto" or "tel") Portable.Windows.Host.Current.Open(uri.AbsoluteUri);
    }

    private static Uri? Address(string text, Uri? at) => at != null && Uri.TryCreate(at, text, out var uri) || Uri.TryCreate(text, UriKind.Absolute, out uri) ? uri : null;

    /// <summary>The words of a page, to look for some in them.</summary>
    public static string TextOf(byte[] page, string? charset = null)
    {
        var text = Parcel.Read(page) is { } parcel ? Node.Decode(parcel.Page, parcel.Charset) : Node.Decode(page, null, charset);
        return string.Join(' ', Node.Read(text).All.Where(n => n.IsText && n.Parent is not { Name: "script" or "style" or "title" }).Select(n => n.Text.Trim()).Where(t => t.Length > 0));
    }

    // ------------------------------------------------------------ where things come from

    private Content Open(byte[] page, Uri? at, string? charset = null) =>
        Parcel.Read(page) is { } parcel ? new(Node.Decode(parcel.Page, parcel.Charset), parcel.At ?? at, parcel) : new(Node.Decode(page, charset, Charset), at);

    private async Task<Content> Read(Uri uri)
    {
        try
        {
            if (Reader?.Invoke(uri) is { } own) return Open(own.Content, own.At);
            switch (uri.Scheme)
            {
                case "about": return new("", null);
                case "file": return Open(await File.ReadAllBytesAsync(uri.LocalPath), uri);
                case "http" or "https":
                    using (var answer = await Web.GetAsync(uri))
                    {
                        var type = answer.Content.Headers.ContentType;
                        var all = await answer.Content.ReadAsByteArrayAsync();
                        var at = answer.RequestMessage?.RequestUri ?? uri;
                        if (type?.MediaType is null or "text/html" or "application/xhtml+xml" or "multipart/related" or "message/rfc822") return Open(all, at, type?.CharSet?.Trim('"'));
                        // What is no page is shown as it is.
                        return new(type.MediaType.StartsWith("text/", StringComparison.Ordinal) ? $"<pre>{WebUtility.HtmlEncode(Node.Decode(all, type.CharSet?.Trim('"')))}</pre>"
                            : $"<p>{WebUtility.HtmlEncode(uri.AbsoluteUri)}: {type.MediaType}</p>", at);
                    }
                default: return new($"<p>{WebUtility.HtmlEncode(uri.ToString())}</p>", null);
            }
        }
        catch (Exception e) when (e is IOException or HttpRequestException or UnauthorizedAccessException or TaskCanceledException)
        {
            return new($"<h3>This page cannot be shown</h3><p>{WebUtility.HtmlEncode(uri.ToString())}</p><p>{WebUtility.HtmlEncode(e.Message)}</p>", uri);
        }
    }

    /// <summary>Something that a page needs. It is better without than not at all, so nothing is said when it is not there.</summary>
    private async Task<byte[]?> Find(string source, Uri? at, Parcel? parcel)
    {
        try
        {
            if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return source.IndexOf(',') is > 0 and var comma && source[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase) ? Convert.FromBase64String(Uri.UnescapeDataString(source[(comma + 1)..])) : null;
            if (parcel?.Find(source) is { } packed) return packed;
            if (Address(source, at) is not { } uri) return null;
            if ((parcel?.Find(uri) ?? Reader?.Invoke(uri)?.Content) is { } own) return own;
            return uri.Scheme switch { "file" => await File.ReadAllBytesAsync(uri.LocalPath), "http" or "https" => await Web.GetByteArrayAsync(uri), _ => null };
        }
        catch (Exception e) when (e is IOException or HttpRequestException or UnauthorizedAccessException or TaskCanceledException or FormatException) { return null; }
    }

    private async void Picture(string source, Image image)
    {
        if (await Find(source, _base, _parcel) is not { } all) return;
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.StreamSource = new MemoryStream(all);
            picture.EndInit();
            image.Source = picture;
        }
        // Of a kind that is not known.
        catch (Exception e) when (e is IOException or NotSupportedException or COMException or ArgumentException) { }
    }
}
