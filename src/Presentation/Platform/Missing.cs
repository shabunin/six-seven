using System.Runtime.InteropServices;
using System.Collections.Concurrent;

namespace Portable;

/// <summary>A function of Windows was called that nobody has written here yet.</summary>
public sealed class Missing(string function) : EntryPointNotFoundException($"{function} is a function of Windows that is not there on this layer.")
{
    public string Function { get; } = function;

    /// <summary>All that were called since the start, with how often.</summary>
    public static ConcurrentDictionary<string, int> Called { get; } = [];

    public static Exception Call(string library, string function)
    {
        var name = library + "." + function;
        Called.AddOrUpdate(name, 1, (_, n) => n + 1);
        return new Missing(name);
    }

    /// <summary>For functions that leave an error behind in Windows: here they do not, and nor does what they called.</summary>
    [ThreadStatic] private static int _error;
    /// <summary>The call that is going on now fails with this error of Windows.</summary>
    public static T Fail<T>(int error, T result)
    {
        _error = error;
        return result;
    }

    public static T NoError<T>(T result)
    {
        Marshal.SetLastPInvokeError(_error);
        _error = 0;
        return result;
    }
}
