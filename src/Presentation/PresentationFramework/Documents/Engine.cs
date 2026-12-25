#nullable enable
using System;
using System.Collections.Generic;
using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

// The layout of flow documents: pages, columns, paragraphs, lines beside floaters, tables.
// WPF asks a native library for it (PTS), which is not among Microsoft's open sources. This one is written
// anew from what the open side of WPF says to it: the side knows the texts and measures the lines, this one
// puts them in their places.
namespace Portable.Documents;

/// <summary>A call of the document's side that failed; the code goes back to whoever asked.</summary>
internal sealed class Fault(int code) : Exception("The document refused: " + code)
{
    public int Code { get; } = code;
}

/// <summary>One document context: the callbacks of the document's side and the objects given to it by number.</summary>
internal sealed class Engine
{
    public const int Yes = 1, No = 0;
    /// <summary>"As much as you like" for a height.</summary>
    public const int Endless = dvBottomUndefined;

    // Far from the numbers the document's side gives to its own objects: it tries some of ours against them.
    private const long FirstNumber = 0x40000000;

    private readonly Dictionary<nint, object> _objects = [];
    private long _next = FirstNumber;

    public Engine(in FSCONTEXTINFO info, Installed installed)
    {
        Client = info.pfsclient;
        General = info.fscbk.cbkgen;
        Text = info.fscbk.cbktxt;
        Margins = info.fscbk.cbkobj;
        Figures = info.fscbk.cbkfig;
        Containers = installed.Containers;
        Subpages = installed.Subpages;
    }

    public nint Client { get; }
    public readonly FSCBKGEN General;
    public readonly FSCBKTXT Text;
    public readonly FSCBKOBJ Margins;
    public readonly FSCBKFIG Figures;
    public readonly FSIMETHODS Containers;
    public readonly FSIMETHODS Subpages;
    public FSFLOATERCBK Floaters;
    public FSTABLEOBJINIT Tables;
    public nint ContainerContext, SubpageContext;
    /// <summary>The page being made has to start again; the calls between it and the figure that said so pass on an error.</summary>
    public bool Again;

    // The kinds of paragraphs, as the document's side numbers the installed ones.
    public const int ContainerKind = 0, SubpageKind = 1, FloaterKind = 2, TableKind = 3;

    public static void Check(int code)
    {
        if (code != fserrNone) throw new Fault(code);
    }

    public nint Keep(object what)
    {
        var number = (nint)_next++;
        _objects[number] = what;
        return number;
    }

    public void Forget(nint number) => _objects.Remove(number);

    public T? Find<T>(nint number) where T : class => _objects.TryGetValue(number, out var o) ? o as T : null;

    public T Get<T>(nint number) where T : class => Find<T>(number) ?? throw new Fault(tserrInvalidParameter);

    // ---- margins between paragraphs: the document's side adds them up, here they are only carried

    public nint Copy(nint margin)
    {
        if (margin == 0) return 0;
        Check(Margins.pfnDuplicateMcsclient(Client, margin, out var copy));
        return copy;
    }

    public void Drop(ref nint margin)
    {
        if (margin == 0) return;
        var m = margin;
        margin = 0;
        Check(Margins.pfnDestroyMcsclient(Client, m));
    }

    public bool Same(nint a, nint b)
    {
        if (a == b) return true;
        if (a == 0 || b == 0) return false;
        Check(Margins.pfnFEqualMcsclient(Client, a, b, out var same));
        return same != No;
    }

    /// <summary>The place above a paragraph that its margin and the one before it leave free.</summary>
    public int Above(Para p, uint direction, nint margin, bool suppress)
    {
        Check(Margins.pfnConvertMcsclient(Client, p.Client, p.Name, direction, margin, suppress ? Yes : No, out var dv));
        return dv;
    }
}

/// <summary>What the document's side brings for the paragraphs that it lays out itself.</summary>
internal sealed class Installed(in FSIMETHODS containers, in FSIMETHODS subpages)
{
    public readonly FSIMETHODS Containers = containers, Subpages = subpages;
}
