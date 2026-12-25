using System;
using System.Runtime.InteropServices.ComTypes;

namespace Portable.Native.Core;

internal static class Urlmon
{
    /// <summary>The kind of a file by the end of its name: for those that WPF does not know by itself.</summary>
    public static int FindMimeFromData(IBindCtx context, string url, IntPtr data, int size, string proposed, int flags, out string mime, int reserved)
    {
        mime = System.IO.Path.GetExtension(url?.Split('?', '#')[0] ?? "").ToLowerInvariant() switch
        {
            ".txt" or ".log" or ".ini" or ".cs" => "text/plain",
            ".htm" or ".html" => "text/html",
            ".xml" or ".xsd" or ".xsl" => "text/xml",
            ".css" => "text/css",
            ".rtf" => "application/rtf",
            ".pdf" => "application/pdf",
            ".zip" => "application/x-zip-compressed",
            ".bmp" => "image/bmp",
            ".gif" => "image/gif",
            ".tif" or ".tiff" => "image/tiff",
            _ => proposed,
        };
        // "There is nothing known of it", as Windows says it.
        return mime != null ? 0 : unchecked((int)0x80070490);
    }
}
