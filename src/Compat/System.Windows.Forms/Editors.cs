using System.ComponentModel;

namespace System.Drawing.Design;

public enum UITypeEditorEditStyle { None = 1, Modal = 2, DropDown = 3 }

public class PaintValueEventArgs(ITypeDescriptorContext? context, object? value, Graphics graphics, Rectangle bounds) : EventArgs
{
    public ITypeDescriptorContext? Context => context;
    public object? Value => value;
    public Graphics Graphics => graphics;
    public Rectangle Bounds => bounds;
}

/// <summary>Edits a value in a list of properties. There is no such list here, so nobody calls it. It is there so that an app can be loaded that has one.</summary>
public class UITypeEditor
{
    public virtual bool IsDropDownResizable => false;
    public object? EditValue(IServiceProvider provider, object? value) => EditValue(null, provider, value);
    public virtual object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value) => value;
    public UITypeEditorEditStyle GetEditStyle() => GetEditStyle(null);
    public virtual UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.None;
    public bool GetPaintValueSupported() => GetPaintValueSupported(null);
    public virtual bool GetPaintValueSupported(ITypeDescriptorContext? context) => false;
    public void PaintValue(object? value, Graphics canvas, Rectangle rectangle) => PaintValue(new(null, value, canvas, rectangle));
    public virtual void PaintValue(PaintValueEventArgs e) { }
}
