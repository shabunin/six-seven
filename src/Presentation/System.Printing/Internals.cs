using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// What ReachFramework knows of this assembly and nobody else does.
[assembly: InternalsVisibleTo(Microsoft.Internal.BuildInfo.ReachFramework)]
[assembly: InternalsVisibleTo(Microsoft.Internal.BuildInfo.PresentationFramework)]

namespace MS.Internal.PrintWin32Thunk
{
    /// <summary>Memory with a size that nobody forgets to give back.</summary>
    internal class SafeMemoryHandle : SafeHandle
    {
        public SafeMemoryHandle(nint Win32Pointer) : base(0, true) => SetHandle(Win32Pointer);

        private bool _isOwn = true;
        public static SafeMemoryHandle Null => new(0);
        public override bool IsInvalid => handle == 0;
        public virtual int Size { get; private init; }

        public static SafeMemoryHandle Create(int byteCount) => new(Marshal.AllocHGlobal(byteCount)) { Size = byteCount };
        public static SafeMemoryHandle Wrap(nint Win32Pointer) => new(Win32Pointer) { _isOwn = false };
        public static bool TryCreate(int byteCount, ref SafeMemoryHandle result)
        {
            try { result = Create(byteCount); }
            catch (OutOfMemoryException) { return false; }
            return true;
        }

        public void CopyFromArray(byte[] source, int startIndex, int length) => Marshal.Copy(source, startIndex, handle, length);
        public void CopyToArray(byte[] destination, int startIndex, int length) => Marshal.Copy(handle, destination, startIndex, length);
        protected override bool ReleaseHandle()
        {
            if (_isOwn) Marshal.FreeHGlobal(handle);
            return true;
        }
    }

    internal class XpsPrintStream : MemoryStream
    {
        public static XpsPrintStream CreateXpsPrintStream() => new();
        public IStream GetManagedIStream() => throw new NotSupportedException();
    }
}

namespace System.Printing
{
    internal interface ILegacyDevice
    {
        int StartDocument(string printerName, string jobName, string filename, byte[] deviceMode);
        void StartDocumentWithoutCreatingDC(string printerName, string jobName, string filename);
        void EndDocument();
        void CreateDeviceContext(string printerName, string jobName, byte[] deviceMode);
        void DeleteDeviceContext();
        string ExtEscGetName();
        bool ExtEscMXDWPassThru();
        void StartPage(byte[] deviceMode, int rasterizationDPI);
        void EndPage();
        void PopTransform();
        void PopClip();
        void PushClip(Geometry clipGeometry);
        void PushTransform(Matrix transform);
        void DrawGeometry(Brush brush, Pen pen, Brush strokeBrush, Geometry geometry);
        void DrawImage(BitmapSource source, byte[] buffer, Rect rect);
        void DrawGlyphRun(Brush brush, GlyphRun glyphRun);
        void Comment(string message);
    }

    internal class PrintSystemDispatcherObject : DispatcherObject
    {
        public void VerifyThreadLocality() => VerifyAccess();
    }
}
