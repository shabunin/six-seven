#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Provider;
using System.Windows.Automation.Text;
using MS.Internal.Automation;
using Request = MS.Internal.Automation.UiaCoreApi.UiaMiniCacheRequest;

namespace Portable.Automation;

/// <summary>The functions by which UIAutomationClient asks. What goes wrong is thrown, and needs no numbers.</summary>
internal static class Uiautomationcore
{
    private static T Handle<T>(object? to) where T : SafeHandle
    {
        var h = (T)Activator.CreateInstance(typeof(T), nonPublic: true)!;
        if (to != null) Marshal.InitHandle(h, GCHandle.ToIntPtr(GCHandle.Alloc(to)));
        return h;
    }
    private static T The<T>(SafeHandle h) where T : class => (h.IsInvalid ? null : GCHandle.FromIntPtr(h.DangerousGetHandle()).Target as T) ?? throw new ElementNotAvailableException();
    private static Node N(SafeHandle h) => The<Node>(h);
    private static Condition C(nint h) => (Condition)GCHandle.FromIntPtr(h).Target!;
    private static bool Free(nint h) { if (h != 0) GCHandle.FromIntPtr(h).Free(); return true; }

    public static bool UiaGetErrorDescription(out string? text) { text = null; return false; }
    public static void UiaRegisterProviderCallback(Delegate call) { } // Windows of others, which would need somebody who speaks for them.
    public static bool UiaHasServerSideProvider(IntPtr window) => Node.Of(window)?.Provider != null;
    public static bool UiaNodeRelease(IntPtr h) => Free(h);
    public static bool UiaPatternRelease(IntPtr h) => Free(h);
    public static bool UiaTextRangeRelease(IntPtr h) => Free(h);

    public static int UiaNodeFromHandle(IntPtr window, out SafeNodeHandle node) { node = Handle<SafeNodeHandle>(Node.Of(window)); return 0; }
    public static int UiaNodeFromProvider(IRawElementProviderSimple provider, out SafeNodeHandle node) { node = Handle<SafeNodeHandle>(Node.Of(provider)); return 0; }
    public static int UiaGetRootNode(out SafeNodeHandle node) { node = Handle<SafeNodeHandle>(Node.Screen); return 0; }
    public static int UiaHUiaNodeFromVariant(ref object from, out SafeNodeHandle node) { node = Handle<SafeNodeHandle>(from is IRawElementProviderSimple p ? Node.Of(p) : from as Node); return 0; }
    public static int UiaHPatternObjectFromVariant(ref object from, out SafePatternHandle pattern) { pattern = Handle<SafePatternHandle>(from); return 0; }
    public static int UiaHTextRangeFromVariant(ref object from, out SafeTextRangeHandle range) { range = Handle<SafeTextRangeHandle>(from); return 0; }

    public static int UiaGetPropertyValue(SafeNodeHandle node, int id, out object value) { value = N(node).Property(id); return 0; }
    public static int UiaGetPatternProvider(SafeNodeHandle node, int id, out SafePatternHandle pattern) { pattern = Handle<SafePatternHandle>(N(node).Pattern(id)); return 0; }
    public static int UiaGetRuntimeId(SafeNodeHandle node, out int[] id) { id = N(node).Id; return 0; }
    public static int UiaSetFocus(SafeNodeHandle node) { N(node).Focus(); return 0; }

    private static int Answer(Node? node, Request request, out object?[,]? data, out string? tree)
    {
        (data, tree) = node == null ? (null, null) : Cache.Of(node, request.Whole);
        return 0;
    }
    public static int UiaNavigate(SafeNodeHandle node, NavigateDirection direction, SafeConditionMemoryHandle condition, Request request, out object?[,]? data, out string? tree) =>
        Answer(N(node).Go(direction, C(condition.DangerousGetHandle())), request, out data, out tree);
    public static int UiaNodeFromPoint(double x, double y, Request request, out object?[,]? data, out string? tree) => Answer(Node.At(x, y)?.Nearest(request.Whole._condition), request, out data, out tree);
    public static int UiaNodeFromFocus(Request request, out object?[,]? data, out string? tree) => Answer(Node.Focused()?.Nearest(request.Whole._condition), request, out data, out tree);
    public static int UiaGetUpdatedCache(SafeNodeHandle node, Request request, UiaCoreApi.NormalizeState how, SafeConditionMemoryHandle condition, out object?[,]? data, out string? tree)
    {
        var n = N(node);
        return Answer(how == UiaCoreApi.NormalizeState.None ? n : n.Nearest(how == UiaCoreApi.NormalizeState.View ? request.Whole._condition : C(condition.DangerousGetHandle())), request, out data, out tree);
    }

    public static int UiaFind(SafeNodeHandle node, ref UiaCoreApi.UiaFindParams how, Request request, out object?[,]? data, out int[]? offsets, out string[]? trees)
    {
        var (at, condition, view) = (N(node), C(how.pFindCondition), request.Whole._condition);
        var all = at.Below(view, how.MaxDepth).Select(b => b.Node);
        if (!how.ExcludeRoot) all = all.Prepend(at);
        all = all.Where(n => n.Meets(condition));
        var found = (how.FindFirst ? all.Take(1) : all).ToList();
        (data, offsets, trees) = (null, null, null);
        if (found.Count == 0) return 0;
        var (rows, starts, texts) = (new List<object?[]>(), new List<int>(), new List<string>());
        foreach (var n in found)
        {
            starts.Add(rows.Count);
            var tree = new StringBuilder();
            Cache.Add(n, request.Whole, (request.Whole.TreeScope & TreeScope.Element) != 0, (request.Whole.TreeScope & (TreeScope.Children | TreeScope.Descendants)) != 0, rows, tree);
            texts.Add(tree.ToString());
        }
        (data, offsets, trees) = (Cache.Table(rows, request.Whole), [.. starts], [.. texts]);
        return 0;
    }

    public static int UiaAddEvent(SafeNodeHandle node, int id, UiaCoreApi.UiaEventCallback tell, TreeScope scope, int[]? properties, int count, Request request, out SafeEventHandle listener)
    {
        listener = Handle<SafeEventHandle>(new Listener(N(node), id, tell, scope, properties, request.Whole));
        return 0;
    }
    public static int UiaRemoveEvent(IntPtr listener)
    {
        if (listener == 0) return 0;
        (GCHandle.FromIntPtr(listener).Target as Listener)?.End();
        Free(listener);
        return 0;
    }
    public static int UiaEventAddWindow(SafeEventHandle listener, IntPtr window) => 0; // It hears of all windows anyway.
    public static int UiaEventRemoveWindow(SafeEventHandle listener, IntPtr window) => 0;

    // What can be done with an element.

    private static int Do<T>(SafePatternHandle h, Action<T> what) where T : class { what(The<T>(h)); return 0; }
    public static int DockPattern_SetDockPosition(SafePatternHandle h, DockPosition to) => Do<IDockProvider>(h, p => p.SetDockPosition(to));
    public static int ExpandCollapsePattern_Collapse(SafePatternHandle h) => Do<IExpandCollapseProvider>(h, p => p.Collapse());
    public static int ExpandCollapsePattern_Expand(SafePatternHandle h) => Do<IExpandCollapseProvider>(h, p => p.Expand());
    public static int GridPattern_GetItem(SafePatternHandle h, int row, int column, out SafeNodeHandle cell) { cell = Handle<SafeNodeHandle>(The<IGridProvider>(h).GetItem(row, column) is { } c ? Node.Of(c) : null); return 0; }
    public static int InvokePattern_Invoke(SafePatternHandle h) => Do<IInvokeProvider>(h, p => p.Invoke());
    public static int MultipleViewPattern_GetViewName(SafePatternHandle h, int view, out string name) { name = The<IMultipleViewProvider>(h).GetViewName(view); return 0; }
    public static int MultipleViewPattern_SetCurrentView(SafePatternHandle h, int view) => Do<IMultipleViewProvider>(h, p => p.SetCurrentView(view));
    public static int RangeValuePattern_SetValue(SafePatternHandle h, double to) => Do<IRangeValueProvider>(h, p => p.SetValue(to));
    public static int ScrollItemPattern_ScrollIntoView(SafePatternHandle h) => Do<IScrollItemProvider>(h, p => p.ScrollIntoView());
    public static int ScrollPattern_Scroll(SafePatternHandle h, ScrollAmount x, ScrollAmount y) => Do<IScrollProvider>(h, p => p.Scroll(x, y));
    public static int ScrollPattern_SetScrollPercent(SafePatternHandle h, double x, double y) => Do<IScrollProvider>(h, p => p.SetScrollPercent(x, y));
    public static int SelectionItemPattern_AddToSelection(SafePatternHandle h) => Do<ISelectionItemProvider>(h, p => p.AddToSelection());
    public static int SelectionItemPattern_RemoveFromSelection(SafePatternHandle h) => Do<ISelectionItemProvider>(h, p => p.RemoveFromSelection());
    public static int SelectionItemPattern_Select(SafePatternHandle h) => Do<ISelectionItemProvider>(h, p => p.Select());
    public static int TogglePattern_Toggle(SafePatternHandle h) => Do<IToggleProvider>(h, p => p.Toggle());
    public static int TransformPattern_Move(SafePatternHandle h, double x, double y) => Do<ITransformProvider>(h, p => p.Move(x, y));
    public static int TransformPattern_Resize(SafePatternHandle h, double width, double height) => Do<ITransformProvider>(h, p => p.Resize(width, height));
    public static int TransformPattern_Rotate(SafePatternHandle h, double angle) => Do<ITransformProvider>(h, p => p.Rotate(angle));
    public static int ValuePattern_SetValue(SafePatternHandle h, string to) => Do<IValueProvider>(h, p => p.SetValue(to));
    public static int WindowPattern_Close(SafePatternHandle h) => Do<IWindowProvider>(h, p => p.Close());
    public static int WindowPattern_SetWindowVisualState(SafePatternHandle h, WindowVisualState to) => Do<IWindowProvider>(h, p => p.SetVisualState(to));
    public static int WindowPattern_WaitForInputIdle(SafePatternHandle h, int milliseconds, out bool idle) { idle = The<IWindowProvider>(h).WaitForInputIdle(milliseconds); return 0; }
    public static int SynchronizedInputPattern_StartListening(SafePatternHandle h, SynchronizedInputType to) => Do<ISynchronizedInputProvider>(h, p => p.StartListening(to));
    public static int SynchronizedInputPattern_Cancel(SafePatternHandle h) => Do<ISynchronizedInputProvider>(h, p => p.Cancel());
    public static int VirtualizedItemPattern_Realize(SafePatternHandle h) => Do<IVirtualizedItemProvider>(h, p => p.Realize());
    public static int ItemContainerPattern_FindItemByProperty(SafePatternHandle h, SafeNodeHandle after, int property, object value, out SafeNodeHandle item)
    {
        item = Handle<SafeNodeHandle>(The<IItemContainerProvider>(h).FindItemByProperty(after.IsInvalid ? null : N(after).Provider, property, value) is { } i ? Node.Of(i) : null);
        return 0;
    }

    // Text.

    private static int Do(SafeTextRangeHandle h, Action<ITextRangeProvider> what) { what(The<ITextRangeProvider>(h)); return 0; }
    private static SafeTextRangeHandle R(ITextRangeProvider? r) => Handle<SafeTextRangeHandle>(r);
    public static int TextPattern_GetSelection(SafePatternHandle h, out object[] ranges) { ranges = The<ITextProvider>(h).GetSelection(); return 0; }
    public static int TextPattern_GetVisibleRanges(SafePatternHandle h, out object[] ranges) { ranges = The<ITextProvider>(h).GetVisibleRanges(); return 0; }
    public static int TextPattern_RangeFromChild(SafePatternHandle h, SafeNodeHandle child, out SafeTextRangeHandle range) { range = R(The<ITextProvider>(h).RangeFromChild(N(child).Provider)); return 0; }
    public static int TextPattern_RangeFromPoint(SafePatternHandle h, Point at, out SafeTextRangeHandle range) { range = R(The<ITextProvider>(h).RangeFromPoint(at)); return 0; }
    public static int TextPattern_get_DocumentRange(SafePatternHandle h, out SafeTextRangeHandle range) { range = R(The<ITextProvider>(h).DocumentRange); return 0; }
    public static int TextPattern_get_SupportedTextSelection(SafePatternHandle h, out SupportedTextSelection what) { what = The<ITextProvider>(h).SupportedTextSelection; return 0; }
    public static int TextRange_Clone(SafeTextRangeHandle h, out SafeTextRangeHandle range) { range = R(The<ITextRangeProvider>(h).Clone()); return 0; }
    public static int TextRange_Compare(SafeTextRangeHandle h, SafeTextRangeHandle with, out bool same) { same = The<ITextRangeProvider>(h).Compare(The<ITextRangeProvider>(with)); return 0; }
    public static int TextRange_CompareEndpoints(SafeTextRangeHandle h, TextPatternRangeEndpoint end, SafeTextRangeHandle with, TextPatternRangeEndpoint its, out int difference) { difference = The<ITextRangeProvider>(h).CompareEndpoints(end, The<ITextRangeProvider>(with), its); return 0; }
    public static int TextRange_ExpandToEnclosingUnit(SafeTextRangeHandle h, TextUnit unit) => Do(h, r => r.ExpandToEnclosingUnit(unit));
    public static int TextRange_FindAttribute(SafeTextRangeHandle h, int id, object value, bool backward, out SafeTextRangeHandle range) { range = R(The<ITextRangeProvider>(h).FindAttribute(id, value, backward)); return 0; }
    public static int TextRange_FindText(SafeTextRangeHandle h, string text, bool backward, bool ignoreCase, out SafeTextRangeHandle range) { range = R(The<ITextRangeProvider>(h).FindText(text, backward, ignoreCase)); return 0; }
    public static int TextRange_GetAttributeValue(SafeTextRangeHandle h, int id, out object value) { value = The<ITextRangeProvider>(h).GetAttributeValue(id); return 0; }
    public static int TextRange_GetBoundingRectangles(SafeTextRangeHandle h, out double[] boxes) { boxes = The<ITextRangeProvider>(h).GetBoundingRectangles(); return 0; }
    public static int TextRange_GetEnclosingElement(SafeTextRangeHandle h, out SafeNodeHandle node) { node = Handle<SafeNodeHandle>(The<ITextRangeProvider>(h).GetEnclosingElement() is { } e ? Node.Of(e) : null); return 0; }
    public static int TextRange_GetText(SafeTextRangeHandle h, int most, out string text) { text = The<ITextRangeProvider>(h).GetText(most); return 0; }
    public static int TextRange_Move(SafeTextRangeHandle h, TextUnit unit, int count, out int moved) { moved = The<ITextRangeProvider>(h).Move(unit, count); return 0; }
    public static int TextRange_MoveEndpointByUnit(SafeTextRangeHandle h, TextPatternRangeEndpoint end, TextUnit unit, int count, out int moved) { moved = The<ITextRangeProvider>(h).MoveEndpointByUnit(end, unit, count); return 0; }
    public static int TextRange_MoveEndpointByRange(SafeTextRangeHandle h, TextPatternRangeEndpoint end, SafeTextRangeHandle to, TextPatternRangeEndpoint its) => Do(h, r => r.MoveEndpointByRange(end, The<ITextRangeProvider>(to), its));
    public static int TextRange_Select(SafeTextRangeHandle h) => Do(h, r => r.Select());
    public static int TextRange_AddToSelection(SafeTextRangeHandle h) => Do(h, r => r.AddToSelection());
    public static int TextRange_RemoveFromSelection(SafeTextRangeHandle h) => Do(h, r => r.RemoveFromSelection());
    public static int TextRange_ScrollIntoView(SafeTextRangeHandle h, bool toTop) => Do(h, r => r.ScrollIntoView(toTop));
    public static int TextRange_GetChildren(SafeTextRangeHandle h, out object[] children) { children = The<ITextRangeProvider>(h).GetChildren(); return 0; }
}

/// <summary>The few functions about windows that are still asked for.</summary>
internal static class User32
{
    public static bool IsWindow(MS.Win32.NativeMethods.HWND h) => Portable.Windows.Window.Find(h.h) != null;
    public static bool IsWindowVisible(MS.Win32.NativeMethods.HWND h) => Portable.Windows.Window.Find(h.h)?.IsVisible == true;
    public static bool IsWindowEnabled(MS.Win32.NativeMethods.HWND h) => Portable.Windows.Window.Find(h.h)?.IsEnabled == true;
    public static int GetWindowThreadProcessId(MS.Win32.NativeMethods.HWND h, out int process) { process = Environment.ProcessId; return 1; }
    public static int GetClassName(MS.Win32.NativeMethods.HWND h, StringBuilder to, int most) { to.Append(Portable.Windows.Window.Find(h.h)?.Class.Name); return to.Length; }
}

internal static class Kernel32
{
    public static uint GetTickCount() => (uint)Environment.TickCount;
}
