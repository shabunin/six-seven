// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Changed for SixSeven: see THIRD-PARTY-NOTICES.txt.

using System.Reflection;

namespace System.Windows;

/// <summary>The picture that is shown while an app starts. Apps start inside of a running tool here, so there is nothing to wait for.</summary>
public class SplashScreen
{
    private readonly string _resourceName;

    public SplashScreen(string resourceName) : this(Assembly.GetEntryAssembly(), resourceName) { }

    public SplashScreen(Assembly resourceAssembly, string resourceName)
    {
        ArgumentNullException.ThrowIfNull(resourceAssembly);
        if (string.IsNullOrEmpty(resourceName)) throw new ArgumentNullException(nameof(resourceName));
        _resourceName = resourceName;
    }

    public void Show(bool autoClose) => Show(autoClose, false);
    public void Show(bool autoClose, bool topMost) { }
    public void Close(TimeSpan fadeoutDuration) { }
}
