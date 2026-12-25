#nullable enable
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Provider;
using Portable.Windows;

namespace Portable.Automation;

/// <summary>
/// The elements of this program meet here with those who ask for them (UIAutomationClient). Nobody from outside asks:
/// on Windows that would go through a library of its own, and the other systems have other ways.
/// </summary>
public static class Bridge
{
    private const int GetObject = 0x3D, RootObject = -25;
    private static readonly ConcurrentDictionary<nint, IRawElementProviderSimple> Given = new();
    private static int _listeners;

    public static bool IsListening => _listeners > 0;
    public static event Action<IRawElementProviderSimple, AutomationEventArgs>? Raised;

    public static void Listen(Action<IRawElementProviderSimple, AutomationEventArgs> to) { Interlocked.Increment(ref _listeners); Raised += to; }
    public static void Forget(Action<IRawElementProviderSimple, AutomationEventArgs> to) { Interlocked.Decrement(ref _listeners); Raised -= to; }

    /// <summary>The element that a window has at its top, if it has any.</summary>
    public static IRawElementProviderSimple? Top(nint window)
    {
        if (Window.Find(window) is not { IsDestroyed: false } w) return null;
        w.Send(GetObject, 0, RootObject);
        return Given.TryRemove(window, out var top) ? top : null;
    }

    internal static nint Give(nint window, nint l, IRawElementProviderSimple? top)
    {
        if (l != RootObject || top == null) return 0;
        Given[window] = top;
        return 1;
    }

    internal static int Raise(IRawElementProviderSimple? from, AutomationEventArgs what)
    {
        if (from != null) Raised?.Invoke(from, what);
        return 0;
    }
}

/// <summary>A window, for an element that lies in it.</summary>
public sealed class HostProvider(nint window) : IRawElementProviderSimple
{
    public nint Window => window;
    public ProviderOptions ProviderOptions => ProviderOptions.ServerSideProvider;
    public IRawElementProviderSimple? HostRawElementProvider => null;
    public object? GetPatternProvider(int pattern) => null;
    public object? GetPropertyValue(int property) => null;
}

internal static class Uiautomationcore
{
    public static bool UiaClientsAreListening() => Bridge.IsListening;
    public static int UiaHostProviderFromHwnd(IntPtr window, out IRawElementProviderSimple? provider) { provider = new HostProvider(window); return 0; }
    public static IntPtr UiaReturnRawElementProvider(IntPtr window, IntPtr w, IntPtr l, IRawElementProviderSimple? provider) => Bridge.Give(window, l, provider);
    public static int UiaRaiseAutomationEvent(IRawElementProviderSimple provider, int id) =>
        AutomationEvent.LookupById(id) is { } e ? Bridge.Raise(provider, new AutomationEventArgs(e)) : 0;
    public static int UiaRaiseAutomationPropertyChangedEvent(IRawElementProviderSimple provider, int id, object before, object after) =>
        AutomationProperty.LookupById(id) is { } p ? Bridge.Raise(provider, new AutomationPropertyChangedEventArgs(p, before, after)) : 0;
    public static int UiaRaiseStructureChangedEvent(IRawElementProviderSimple provider, StructureChangeType type, int[] id, int length) =>
        Bridge.Raise(provider, new StructureChangedEventArgs(type, id ?? []));
    public static int UiaRaiseAsyncContentLoadedEvent(IRawElementProviderSimple provider, AsyncContentLoadedState state, double done) =>
        Bridge.Raise(provider, new AsyncContentLoadedEventArgs(state, done));
    public static int UiaRaiseNotificationEvent(IRawElementProviderSimple provider, AutomationNotificationKind kind, AutomationNotificationProcessing how, string text, string activity) =>
        Bridge.Raise(provider, new NotificationEventArgs(kind, how, text, activity));
    public static int UiaRaiseActiveTextPositionChangedEvent(IRawElementProviderSimple provider, ITextRangeProvider range) =>
        Bridge.Raise(provider, new ActiveTextPositionChangedEventArgs(range));
}
