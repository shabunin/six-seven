#nullable enable
using System;
using System.Windows;
using System.Windows.Media;
using SkiaSharp;

namespace Portable.Printing;

/// <summary>What a visual shows, drawn for paper: as letters and shapes, and not as points.</summary>
public sealed class Drawn
{
    private readonly SKRect _size;
    private SKPicture? _picture;

    private Drawn(Size size) => _size = new(0, 0, (float)Math.Max(1, size.Width), (float)Math.Max(1, size.Height));

    internal void Take(Action<SKCanvas> draw)
    {
        using var r = new SKPictureRecorder();
        draw(r.BeginRecording(_size));
        _picture?.Dispose();
        _picture = r.EndRecording();
    }

    /// <param name="visual">It is drawn where it stands in what it belongs to, as WPF prints it.</param>
    /// <param name="size">What is outside of this is cut off.</param>
    public static SKPicture Of(Visual visual, Size size)
    {
        ArgumentNullException.ThrowIfNull(visual);
        var d = new Drawn(size);
        var handle = Handles.Add(d);
        try
        {
            var context = MediaContext.CurrentMediaContext;
            var channel = context.AllocateSyncChannel();
            Renderer.Render(handle, channel, visual, (int)Math.Ceiling(d._size.Width), (int)Math.Ceiling(d._size.Height), 96, 96, Matrix.Identity, Rect.Empty);
            context.ReleaseSyncChannel(channel);
        }
        finally { Handles.Release(handle); }
        if (d._picture == null) d.Take(static _ => { });
        return d._picture!;
    }
}
