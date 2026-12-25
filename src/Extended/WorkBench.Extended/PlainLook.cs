using System.ComponentModel;
using System.Windows;

namespace WorkBench.Extended;

/// <summary>All names with plain and light looks, for where no program has a theme. Themes/generic.xaml takes them from here.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class PlainLook : ResourceDictionary
{
    public PlainLook()
    {
        Palette.Put(this, Palette.Of(false));
        Letters.Put(this, by: Looks.Key);
        Looks.Complete(this);
    }
}
