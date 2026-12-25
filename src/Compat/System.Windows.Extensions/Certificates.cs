namespace System.Security.Cryptography.X509Certificates;

public enum X509SelectionFlag { SingleSelection = 0, MultiSelection = 1 }

/// <summary>The windows in which Windows shows certificates. There is nothing like them elsewhere.</summary>
public sealed class X509Certificate2UI
{
    public static void DisplayCertificate(X509Certificate2 certificate) => throw new PlatformNotSupportedException();
    public static void DisplayCertificate(X509Certificate2 certificate, nint hwndParent) => throw new PlatformNotSupportedException();
    public static X509Certificate2Collection SelectFromCollection(X509Certificate2Collection certificates, string? title, string? message, X509SelectionFlag selectionFlag) => throw new PlatformNotSupportedException();
    public static X509Certificate2Collection SelectFromCollection(X509Certificate2Collection certificates, string? title, string? message, X509SelectionFlag selectionFlag, nint hwndParent) => throw new PlatformNotSupportedException();
}
