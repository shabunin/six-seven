using System.Runtime.InteropServices;

namespace Accessibility;

/// <summary>What a program says about its windows to those who cannot see them, as Windows 95 had it.</summary>
[ComImport, Guid("618736E0-3C3D-11CF-810C-00AA00389B71"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IAccessible
{
    [DispId(-5000)] object accParent { [return: MarshalAs(UnmanagedType.IDispatch)] get; }
    [DispId(-5001)] int accChildCount { get; }
    [DispId(-5002)] object this[[In, MarshalAs(UnmanagedType.Struct)] object varChild] { [return: MarshalAs(UnmanagedType.IDispatch)] get; }
    [DispId(-5003)] string get_accName([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5004)] string get_accValue([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5005)] string get_accDescription([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5006)] object get_accRole([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5007)] object get_accState([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5008)] string get_accHelp([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5009)] int get_accHelpTopic(out string pszHelpFile, [In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5010)] string get_accKeyboardShortcut([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5011)] object accFocus { [return: MarshalAs(UnmanagedType.Struct)] get; }
    [DispId(-5012)] object accSelection { [return: MarshalAs(UnmanagedType.Struct)] get; }
    [DispId(-5013)] string get_accDefaultAction([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5014)] void accSelect([In] int flagsSelect, [In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5015)] void accLocation(out int pxLeft, out int pyTop, out int pcxWidth, out int pcyHeight, [In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5016)] object accNavigate([In] int navDir, [In, Optional, MarshalAs(UnmanagedType.Struct)] object varStart);
    [DispId(-5017)] object accHitTest([In] int xLeft, [In] int yTop);
    [DispId(-5018)] void accDoDefaultAction([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    [DispId(-5003)] void set_accName([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild, [In, MarshalAs(UnmanagedType.BStr)] string pszName);
    [DispId(-5004)] void set_accValue([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild, [In, MarshalAs(UnmanagedType.BStr)] string pszValue);
}
