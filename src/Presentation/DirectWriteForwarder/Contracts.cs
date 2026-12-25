using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: InternalsVisibleTo("PresentationCore, PublicKey=0024000004800000940000000602000000240000525341310004000001000100b5fc90e7027f67871e773a8fde8938c81dd402ba65b9201d60593e96c492651e889cc13f1415ebb53fac1131ae0bd333c5ee6021672d9718ea31a8aebd0da0072f25d87dba6fc90ffd598ed4da35e44c398c454307e8e33b8426143daec9f596836f97c8f74750e5975c64e2189f45def46b2a2b1247adc3652bf5c308055da9")]

namespace MS.Internal
{
    internal sealed class Span(object? element, int length)
    {
        public object? element = element;
        public int length = length;
    }

    internal sealed class NativeWPFDLLLoader
    {
        public static void LoadDwrite() { }
    }
}

namespace MS.Internal.Text.TextInterface
{
    internal interface IClassification
    {
        void GetCharAttribute(int unicodeScalar, out bool isCombining, out bool needsCaretInfo, out bool isIndic, out bool isDigit, out bool isLatin, out bool isStrong);
    }

    internal interface IFontSource
    {
        void TestFileOpenable();
        UnmanagedMemoryStream GetUnmanagedStream();
        DateTime GetLastWriteTimeUtc();
        Uri Uri { get; }
        bool IsComposite { get; }
    }

    internal interface IFontSourceFactory
    {
        IFontSource Create(string uriString);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DWriteFontFeature(DWriteFontFeatureTag dwriteNameTag, uint dwriteParameter)
    {
        public DWriteFontFeatureTag nameTag = dwriteNameTag;
        public uint parameter = dwriteParameter;
    }

    internal struct DWriteMatrix
    {
        public float M11, M12, M21, M22, Dx, Dy;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GlyphMetrics
    {
        public int LeftSideBearing;
        public uint AdvanceWidth;
        public int RightSideBearing;
        public int TopSideBearing;
        public uint AdvanceHeight;
        public int BottomSideBearing;
        public int VerticalOriginY;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GlyphOffset
    {
        public int du, dv;
    }

    internal sealed class FontMetrics
    {
        public ushort DesignUnitsPerEm, Ascent, Descent;
        public short LineGap;
        public ushort CapHeight, XHeight;
        public short UnderlinePosition;
        public ushort UnderlineThickness;
        public short StrikethroughPosition;
        public ushort StrikethroughThickness;

        public double Baseline => (Ascent + LineGap * 0.5) / DesignUnitsPerEm;
        public double LineSpacing => (double)(Ascent + Descent + LineGap) / DesignUnitsPerEm;
    }

    internal sealed class LocalizedErrorMsgs
    {
        internal static string EnumeratorNotStarted { get; set; } = "";
        internal static string EnumeratorReachedEnd { get; set; } = "";
    }
}
