using Portable.Windows;
using SkiaSharp;

namespace SixSeven.Presentation.Tests;

/// <summary>Where a window with transparent places takes the mouse.</summary>
public class Solids
{
    private static SKPicture Draw(Action<SKCanvas> what)
    {
        using var r = new SKPictureRecorder();
        what(r.BeginRecording(new(0, 0, 100, 60)));
        return r.EndRecording();
    }

    [Fact]
    public void OnlyWhereSomethingIsDrawn()
    {
        using var paint = new SKPaint { Color = SKColors.Red };
        using var picture = Draw(c => { c.DrawRect(0, 0, 100, 8, paint); c.DrawRect(40, 20, 20, 20, paint); });
        var s = new Solid(picture, 100, 60);
        Assert.True(s.At(99, 3));
        Assert.True(s.At(50, 30));
        Assert.False(s.At(20, 30));
        Assert.False(s.At(50, 50));
        Assert.False(s.At(-1, 0));
        Assert.False(s.At(200, 0));
        Assert.Equal([(0, 0, 100, 8), (40, 20, 20, 20)], s.Rectangles());
        Assert.True(s.IsSameAs(new(picture, 100, 60)));
    }

    [Fact]
    public void NowhereWhenThereIsNothing()
    {
        using var picture = Draw(_ => { });
        Assert.Empty(new Solid(picture, 100, 60).Rectangles());
    }

    [Fact]
    public void AWindowThatNobodySeesHasANumberThatWindowsKnows()
    {
        var one = Stub.Make();
        Assert.Equal(OperatingSystem.IsWindows(), one != 0);
        Stub.Drop(one);
    }
}
