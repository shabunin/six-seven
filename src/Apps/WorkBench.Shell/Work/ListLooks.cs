using System.Windows;
using System.Windows.Controls;

namespace SixSeven.Host;

/// <summary>Looks that windows made in code share with the rest.</summary>
internal static class ListLooks
{
    /// <summary>Flat lists, as in the tables of a project.</summary>
    internal static ResourceDictionary Lists => new() { Source = new Uri("/WorkBench.Shell;component/Work/Lists.xaml", UriKind.Relative) };

    /// <summary>The same for a window that asks something. Nothing else tells there where a list ends, so it has a frame.</summary>
    internal static ResourceDictionary Framed
    {
        get
        {
            var all = Lists;
            if (Looks.InCells) return all;
            all[typeof(ListView)] = new Style(typeof(ListView), (Style)all[typeof(ListView)]) { Setters = { new Setter(Control.BorderThicknessProperty, new Thickness(1)) } };
            return all;
        }
    }

    /// <summary>The last column has all the room that the others leave, and never less than it has now.</summary>
    internal static void FillLast(ListView list, GridView view)
    {
        var least = view.Columns[^1].Width;
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.ViewportWidthChange == 0 || e.OriginalSource is not ScrollViewer { TemplatedParent: ListView }) return;
            view.Columns[^1].Width = Math.Max(least, e.ViewportWidth - view.Columns.SkipLast(1).Sum(c => c.Width) - Looks.Grow(8));
        }));
    }
}
