#nullable enable
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media.Composition;
using SkiaSharp;
using D = System.Windows.Media.Composition.DUCE;

namespace Portable.Composition;

/// <summary>A window into a scene of solid bodies. The scene is kept, but not drawn yet.</summary>
internal sealed unsafe class Viewport3D : Visual2D
{
    private Part3D? _camera;
    private Visual3DNode? _scene;
    private Rect _viewport;

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        switch (kind)
        {
            case MILCMD.MilCmdViewport3DVisualSetCamera: Use(ref _camera, ch.Find<Part3D>(((uint*)command)[2])); break;
            case MILCMD.MilCmdViewport3DVisualSetViewport: _viewport = ((D.MILCMD_VIEWPORT3DVISUAL_SETVIEWPORT*)command)->Viewport; break;
            case MILCMD.MilCmdViewport3DVisualSet3DChild: Use(ref _scene, ch.Find<Visual3DNode>(((uint*)command)[2])); break;
            default: base.Take(kind, command, size, ch, with); return;
        }
        Changed();
    }

    protected override void DrawContent(Surface s)
    {
        if (_camera != null && _scene != null && !_viewport.IsEmpty) s.Scene(this, _viewport);
    }

    public void Draw(SKCanvas canvas, Rect to) { }
}

internal sealed unsafe class Visual3DNode : Resource
{
    private Part3D? _content, _transform;
    private readonly List<Visual3DNode> _children = [];

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        var first = size >= 12 ? ((uint*)command)[2] : 0;
        switch (kind)
        {
            case MILCMD.MilCmdVisual3DSetContent: Use(ref _content, ch.Find<Part3D>(first)); break;
            case MILCMD.MilCmdVisual3DSetTransform: Use(ref _transform, ch.Find<Part3D>(first)); break;
            case MILCMD.MilCmdVisual3DInsertChildAt:
                if (ch.Find<Visual3DNode>(first) is { } child)
                {
                    Visual3DNode? no = null;
                    Use(ref no, child);
                    _children.Insert(System.Math.Min((int)((uint*)command)[3], _children.Count), child);
                }
                break;
            case MILCMD.MilCmdVisual3DRemoveChild:
                if (ch.Find<Visual3DNode>(first) is { } gone && _children.Remove(gone)) Use(ref gone!, null);
                break;
            case MILCMD.MilCmdVisual3DRemoveAllChildren:
                foreach (var c in _children)
                {
                    var one = c;
                    Use(ref one!, null);
                }
                _children.Clear();
                break;
        }
        Changed();
    }
}

/// <summary>A camera, a light, a body, a material or a transform of a scene.</summary>
internal sealed unsafe class Part3D(D.ResourceType kind) : Resource
{
    public D.ResourceType Kind { get; } = kind;
    public override void Take(MILCMD command, byte* data, int size, Channel ch, object? with) => Changed();
}
