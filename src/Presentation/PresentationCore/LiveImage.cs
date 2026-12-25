#nullable enable
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using System.Windows.Media.Imaging;
using Portable.Imaging;

namespace Portable;

/// <summary>Brings a picture that changes by itself into a page: each time it changes, what shows it is drawn anew.</summary>
internal sealed class LiveImage(LivePicture picture) : ImageSource
{
    private DUCE.MultiChannelResource _resource = new();

    public LivePicture Picture { get; } = picture;
    public override double Width => Picture.Width;
    public override double Height => Picture.Height;
    public override ImageMetadata? Metadata => null;

    protected override Freezable CreateInstanceCore() => new LiveImage(Picture);
    protected override bool FreezeCore(bool isChecking) => false;

    internal override void UpdateResource(DUCE.Channel channel, bool skipOnChannelCheck)
    {
        if (!skipOnChannelCheck && !_resource.IsOnChannel(channel)) return;
        base.UpdateResource(channel, skipOnChannelCheck);
        // The number is only for the way down: the renderer keeps the picture itself.
        using var number = new BitmapSourceSafeMILHandle(Handles.Add(Picture));
        channel.SendCommandBitmapSource(_resource.GetHandle(channel), number);
    }

    internal override DUCE.ResourceHandle AddRefOnChannelCore(DUCE.Channel channel)
    {
        if (_resource.CreateOrAddRefOnChannel(this, channel, DUCE.ResourceType.TYPE_BITMAPSOURCE)) UpdateResource(channel, true);
        return _resource.GetHandle(channel);
    }
    internal override void ReleaseOnChannelCore(DUCE.Channel channel) => _resource.ReleaseOnChannel(channel);
    internal override DUCE.ResourceHandle GetHandleCore(DUCE.Channel channel) => _resource.GetHandle(channel);
    internal override int GetChannelCountCore() => _resource.GetChannelCount();
    internal override DUCE.Channel GetChannelCore(int index) => _resource.GetChannel(index);
}
