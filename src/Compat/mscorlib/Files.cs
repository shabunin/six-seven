extern alias real;

using System.Security.AccessControl;

namespace System.IO
{
    // Who may do what with a file: in .NET these are methods of FileInfo and DirectoryInfo.
    public static partial class Directory
    {
        public static DirectorySecurity GetAccessControl(string path) => new DirectoryInfo(path).GetAccessControl();
        public static DirectorySecurity GetAccessControl(string path, AccessControlSections includeSections) => new DirectoryInfo(path).GetAccessControl(includeSections);
        public static void SetAccessControl(string path, DirectorySecurity directorySecurity) => new DirectoryInfo(path).SetAccessControl(directorySecurity);
        public static DirectoryInfo CreateDirectory(string path, DirectorySecurity directorySecurity) => directorySecurity.CreateDirectory(path);
    }

    public static partial class File
    {
        public static FileSecurity GetAccessControl(string path) => new FileInfo(path).GetAccessControl();
        public static FileSecurity GetAccessControl(string path, AccessControlSections includeSections) => new FileInfo(path).GetAccessControl(includeSections);
        public static void SetAccessControl(string path, FileSecurity fileSecurity) => new FileInfo(path).SetAccessControl(fileSecurity);
    }
}

namespace System.Runtime.InteropServices
{
    public static partial class Marshal
    {
        /// <summary>The description of a type for COM, which .NET no longer makes.</summary>
        public static IntPtr GetITypeInfoForType(Type t) => throw new PlatformNotSupportedException("Marshal.GetITypeInfoForType: .NET makes no type libraries any more.");

        /// <summary>
        /// Where the image of a library begins in memory. .NET says it only on Windows; elsewhere it is there when .NET has laid the library out by
        /// its sections.
        /// </summary>
        public static IntPtr GetHINSTANCE(System.Reflection.Module m) => global::Portable.Memory.ImageOf(m);
    }
}
