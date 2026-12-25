using System.ComponentModel;

namespace Knx.Ets.Common.Types;

/// <summary>What the generated types throw where nothing has been written yet. No part of the SDK.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SdkGap
{
    private static readonly HashSet<string> Seen = [];

    /// <summary>Raised once for each member that an app has missed.</summary>
    public static event Action<string>? Missed;

    public static Exception Missing(string member)
    {
        bool isNew;
        lock (Seen) isNew = Seen.Add(member);
        if (isNew) Missed?.Invoke(member);
        return new NotImplementedException($"{member} of the ETS SDK is not implemented yet.");
    }
}
