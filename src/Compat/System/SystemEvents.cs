extern alias real;

using System;
using Real = real::Microsoft.Win32.SystemEvents;

namespace Microsoft.Win32;

/// <summary>What Windows tells every program. Anywhere else nobody says anything, where .NET throws.</summary>
public sealed class SystemEvents
{
    private SystemEvents() { }

    public static event EventHandler DisplaySettingsChanged { add { if (Is) Real.DisplaySettingsChanged += value; } remove { if (Is) Real.DisplaySettingsChanged -= value; } }
    public static event EventHandler DisplaySettingsChanging { add { if (Is) Real.DisplaySettingsChanging += value; } remove { if (Is) Real.DisplaySettingsChanging -= value; } }
    public static event EventHandler EventsThreadShutdown { add { if (Is) Real.EventsThreadShutdown += value; } remove { if (Is) Real.EventsThreadShutdown -= value; } }
    public static event EventHandler InstalledFontsChanged { add { if (Is) Real.InstalledFontsChanged += value; } remove { if (Is) Real.InstalledFontsChanged -= value; } }
    public static event EventHandler LowMemory { add { if (Is) Real.LowMemory += value; } remove { if (Is) Real.LowMemory -= value; } }
    public static event EventHandler PaletteChanged { add { if (Is) Real.PaletteChanged += value; } remove { if (Is) Real.PaletteChanged -= value; } }
    public static event PowerModeChangedEventHandler PowerModeChanged { add { if (Is) Real.PowerModeChanged += value; } remove { if (Is) Real.PowerModeChanged -= value; } }
    public static event SessionEndedEventHandler SessionEnded { add { if (Is) Real.SessionEnded += value; } remove { if (Is) Real.SessionEnded -= value; } }
    public static event SessionEndingEventHandler SessionEnding { add { if (Is) Real.SessionEnding += value; } remove { if (Is) Real.SessionEnding -= value; } }
    public static event SessionSwitchEventHandler SessionSwitch { add { if (Is) Real.SessionSwitch += value; } remove { if (Is) Real.SessionSwitch -= value; } }
    public static event EventHandler TimeChanged { add { if (Is) Real.TimeChanged += value; } remove { if (Is) Real.TimeChanged -= value; } }
    public static event TimerElapsedEventHandler TimerElapsed { add { if (Is) Real.TimerElapsed += value; } remove { if (Is) Real.TimerElapsed -= value; } }
    public static event UserPreferenceChangedEventHandler UserPreferenceChanged { add { if (Is) Real.UserPreferenceChanged += value; } remove { if (Is) Real.UserPreferenceChanged -= value; } }
    public static event UserPreferenceChangingEventHandler UserPreferenceChanging { add { if (Is) Real.UserPreferenceChanging += value; } remove { if (Is) Real.UserPreferenceChanging -= value; } }

    private static bool Is => OperatingSystem.IsWindows();

    public static IntPtr CreateTimer(int interval) => Is ? Real.CreateTimer(interval) : IntPtr.Zero;
    public static void KillTimer(IntPtr timerId) { if (Is) Real.KillTimer(timerId); }
    public static void InvokeOnEventsThread(Delegate method) { if (Is) Real.InvokeOnEventsThread(method); else method.DynamicInvoke(); }
}
