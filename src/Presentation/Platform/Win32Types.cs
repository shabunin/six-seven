// A few handles of Windows that the sources of WPF name. Here each is a number and no more.

namespace Windows.Win32.Graphics.Gdi
{
    public readonly record struct HBITMAP(nint Value)
    {
        public static HBITMAP Null => default;
        public bool IsNull => Value == 0;
        public static implicit operator nint(HBITMAP h) => h.Value;
        public static explicit operator HBITMAP(nint h) => new(h);
    }

    public readonly record struct HENHMETAFILE(nint Value)
    {
        public bool IsNull => Value == 0;
        public static implicit operator nint(HENHMETAFILE h) => h.Value;
        public static explicit operator HENHMETAFILE(nint h) => new(h);
    }
}

