#if NETFRAMEWORK
namespace System.Runtime.CompilerServices
{
    /// <summary>The compiler asks for it when something can only be set while it is made. .NET Framework does not have it.</summary>
    internal static class IsExternalInit;
}
#endif
