using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SixSeven.Core;
using SixSeven.Scripting;
using SixSeven.Scripting.Binding;

namespace ScriptStudio;

/// <summary>The scripts that are kept: in the project, in a folder of the user, and the samples.</summary>
public partial class StudioView
{
    /// <summary>One of the places, as a heading in the list.</summary>
    /// <param name="about">What is kept there.</param>
    /// <param name="none">Says the same while there is nothing yet.</param>
    /// <param name="adds">What its button does, null where nobody can add anything.</param>
    private sealed class Shelf(ScriptPlace place, string text, string about, string none = "", string? adds = null) : Observable
    {
        private bool _isSearched;
        public ScriptPlace Place => place;
        public string Text => text;
        public string About => about;
        public string None => none;
        public string? Adds => adds;
        public ImageSource Icon => IconOf(place);
        /// <summary>A place without anything says nothing while somebody looks for a script.</summary>
        public bool IsSearched { get => _isSearched; set => Set(ref _isSearched, value); }
    }

    /// <summary>A script in the list, under the heading of its place.</summary>
    private sealed class Listed(Shelf shelf, SavedScript script) : Observable
    {
        private bool _isNaming;
        private string _newName = "";
        public Shelf Shelf => shelf;
        public SavedScript Script => script;
        public string Title => script.Title;
        public ScriptHeader Header => script.Header;
        /// <summary>One line, so that all rows have the same height.</summary>
        public string About => Header.Description.ReplaceLineEndings(" ");
        public string Whole => $"{Header.Description}\n\nOther scripts import it from \"{script.Key}\".".Trim();
        /// <summary>Its name is being written anew, in the list itself.</summary>
        public bool IsNaming { get => _isNaming; set => Set(ref _isNaming, value); }
        public string NewName { get => _newName; set => Set(ref _newName, value); }
    }

    internal static ImageSource IconOf(ScriptPlace place) => place switch { ScriptPlace.Project => Icons.Project, ScriptPlace.Global => Icons.Globe, _ => Icons.Script };
    private static string GroupOf(ScriptPlace place) => place switch { ScriptPlace.Project => "Project Scripts", ScriptPlace.Global => "Global Scripts", _ => "Samples" };
    private static ScriptPlace Other(ScriptPlace place) => place == ScriptPlace.Project ? ScriptPlace.Global : ScriptPlace.Project;

    private readonly Shelf[] _shelves;
    private readonly IDisposable _watch;
    private List<Listed> _listed = [];
    private Listed? _naming;
    /// <summary>The list shows what the editor has, and nobody has chosen anything.</summary>
    private bool _isMarking;
    /// <summary>It will be looked again in a moment; and it could not be looked, as something was in the way.</summary>
    private bool _isAsked, _isStale;

    private static Shelf[] Shelves(string folder) =>
    [
        new(ScriptPlace.Project, GroupOf(ScriptPlace.Project), "They are kept in this project. They go with its file, and everybody who works on it has them.", "None yet. They go with the project, and everybody who works on it has them.", "A new script in this project"),
        new(ScriptPlace.Global, GroupOf(ScriptPlace.Global), $"Your own ones, for all projects. They are files in {folder}.", "None yet. They are your own, for all projects.", "A new global script"),
        new(ScriptPlace.Sample, GroupOf(ScriptPlace.Sample), "They come with the program. When you save one, it is a script of your own."),
    ];

    // ------------------------------------------------------------ what there is

    /// <summary>The scripts of the project are others now, or will be in a moment. Many changes at once are looked at once.</summary>
    private void Ask()
    {
        if (_isAsked) return;
        _isAsked = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _isAsked = false; Refresh(); });
    }

    /// <summary>Looks at what is kept now. Others may have changed something: somebody in the session, undo, or an agent.</summary>
    private void Refresh()
    {
        _isStale = _running != null || _naming != null;
        if (_isStale) return;
        var all = _scripts.All();
        foreach (var s in _open)
            if (s.Follow(all.FirstOrDefault(s.IsIn))) Tell(RowKind.Warning, $"“{s.Title}” was changed where it is kept, and you have changes of your own in it. When you save yours, you are asked which one stays.");
        _listed = [.. all.Select(s => new Listed(_shelves.First(p => p.Place == s.Place), s))];
        var view = new ListCollectionView(_listed);
        var by = new PropertyGroupDescription(nameof(Listed.Shelf));
        // Also a place without scripts is there, or nobody would know of it.
        foreach (var shelf in _shelves) by.GroupNames.Add(shelf);
        view.GroupDescriptions.Add(by);
        LibraryList.ItemsSource = view;
        FilterLibrary(this, null);
        ShowWhere();
        UndoButton.IsEnabled = IsLastStep;
    }

    private void FilterLibrary(object sender, TextChangedEventArgs? e)
    {
        var text = LibraryFilter.Text.Trim();
        foreach (var shelf in _shelves) shelf.IsSearched = text.Length > 0;
        if (LibraryList.ItemsSource is ICollectionView v) v.Filter = o => o is Listed l && (l.Title.Contains(text, StringComparison.OrdinalIgnoreCase) || l.Header.Description.Contains(text, StringComparison.OrdinalIgnoreCase));
        Mark();
    }

    /// <summary>Chooses the script in the list that is in the editor.</summary>
    private void Mark()
    {
        _isMarking = true;
        LibraryList.SelectedItem = Current is { } s ? _listed.FirstOrDefault(l => s.IsIn(l.Script)) : null;
        _isMarking = false;
    }

    /// <summary>Tells where the script in the editor is kept.</summary>
    private void ShowWhere()
    {
        Mark();
        if (Current is not { } s) return;
        PlaceButton.Icon = s.Icon;
        PlaceButton.Content = ActualWidth < 760 ? null : s.Place switch { ScriptPlace.Project => "Project script", ScriptPlace.Global => "Global script", _ => "Sample" };
        PlaceButton.ToolTip = s.Where;
        SaveButton.ToolTip = $"Saves the script {(s.Place == ScriptPlace.Project ? "in the project" : "among your global ones")} (Ctrl+S), or all of them (Ctrl+Shift+S)";
    }

    // ------------------------------------------------------------ open and new

    private void OpenChosen(object sender, SelectionChangedEventArgs e)
    {
        // The right button is for the menu. That may be to delete it, and it need not be opened for that.
        if (!_isMarking && Mouse.RightButton == MouseButtonState.Released && LibraryList.SelectedItem is Listed l) Open(l.Script);
    }

    public void Open(SavedScript? script) => Open(script, ScriptPlace.Global);

    /// <param name="place">Where a new one will be kept.</param>
    private void Open(SavedScript? script, ScriptPlace place)
    {
        var known = script == null ? _open.FirstOrDefault(o => o.IsUntouched) : _open.FirstOrDefault(o => o.IsIn(script));
        if (known == null) _open.Add(known = new(script, place)); else if (script == null) known.Place = place;
        Tabs.SelectedItem = known;
        // The new script that was only there for the beginning makes room.
        foreach (var empty in _open.Where(o => o != known && o.IsUntouched).ToList()) _open.Remove(empty);
        ShowWhere();
    }

    /// <summary>A new one is kept where the one is that was seen before.</summary>
    private void New(object sender, RoutedEventArgs e) => New(Current?.Place == ScriptPlace.Project ? ScriptPlace.Project : ScriptPlace.Global);
    private void NewThere(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is CollectionViewGroup { Name: Shelf s }) New(s.Place); }

    private void New(ScriptPlace place)
    {
        Open(null, place);
        Editor.CaretOffset = Editor.Text.Length - 3;
        Editor.Focus();
    }

    // ------------------------------------------------------------ saving

    private void Save(object sender, RoutedEventArgs e) { if (Current is { } s) Save(s); }

    private void SaveAll() { foreach (var s in _open.Where(s => s.IsChanged).ToList()) if (!Save(s)) return; }

    /// <param name="to">Where it goes when it is not kept anywhere yet.</param>
    private bool Save(OpenScript s, ScriptPlace? to = null)
    {
        s.ReadHeader();
        var place = to ?? (s.Place == ScriptPlace.Project ? ScriptPlace.Project : ScriptPlace.Global);
        return Change(place, "Save", () =>
        {
            var (text, now) = (s.Document.Text, _scripts.All().FirstOrDefault(s.IsIn));
            if (now is { IsSample: true }) now = null;
            if (now != null && now.Code != text && !s.Knows(now) && !IsYes("Save", $"“{s.Title}” was changed where it is kept since you have opened it. Put yours in its place?")) return false;
            s.Saved(_scripts.Save(place, NameFor(s, place, now), text, false, now));
            return true;
        });
    }

    /// <summary>The name that a script gets. It is made from the one in its header, and goes with that when somebody changes it there.</summary>
    private string NameFor(OpenScript s, ScriptPlace place, SavedScript? now)
    {
        var wanted = ScriptLibrary.NameFor(s.Title);
        if (now == null) return Free(s.LastName ?? wanted);
        var before = ScriptLibrary.NameFor(now.Title);
        return wanted != before && Regex.IsMatch(now.Name, $@"^{Regex.Escape(before)}( \d+)?$", RegexOptions.IgnoreCase) ? Free(wanted) : now.Name;

        string Free(string name)
        {
            for (var (n, i) = (name, 2); ; n = $"{name} {i++}") if (_scripts.At(place, n) is not { IsSample: false } there || now != null && there.Is(now)) return n;
        }
    }

    /// <summary>Changes something that is kept. In the project that is a step, and there can be none in the middle of that of a script.</summary>
    /// <returns>Whether it was done.</returns>
    private bool Change(ScriptPlace place, string title, Func<bool> work)
    {
        if (place == ScriptPlace.Project && _running != null)
        {
            Tell(RowKind.Warning, "A script is at work. The scripts of the project can be changed when it has come to its end.");
            return false;
        }
        try { return work(); }
        catch (Exception x) when (x is ScriptMistake or ValueException or IOException or UnauthorizedAccessException) { MessageBox.Show(x.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { Refresh(); }
        return false;
    }

    private static bool IsYes(string title, string question) => MessageBox.Show(question, title, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    // ------------------------------------------------------------ copy and delete

    private OpenScript? OpenOne(SavedScript s) => _open.FirstOrDefault(o => o.IsIn(s));

    /// <summary>Puts a script also at the other place, as it is in the editor now when it is open there.</summary>
    private void Copy(SavedScript s, ScriptPlace to) => Change(to, "Copy", () =>
    {
        var code = OpenOne(s)?.Document.Text ?? s.Code;
        if (_scripts.At(to, s.Name) is { IsSample: false } there && there.Code != code && !IsYes("Copy", $"There is a script “{there.Title}” in {GroupOf(to)} already. Put this one in its place?")) return false;
        Open(_scripts.Save(to, s.Name, code, true));
        return true;
    });

    private void Delete(SavedScript s)
    {
        // What goes out of the project comes back with undo.
        if (s.Place == ScriptPlace.Global && !IsYes("Delete", $"Delete the global script “{s.Title}”? Its last versions stay in the folder .history beside it.")) return;
        Change(s.Place, "Delete", () =>
        {
            var open = OpenOne(s);
            _scripts.Delete(s);
            // With changes that are nowhere else it stays, and can be saved again.
            if (open is { IsChanged: false }) Remove(open);
            return true;
        });
    }

    // ------------------------------------------------------------ another name

    /// <summary>Lets somebody write the name in the list.</summary>
    private void BeginNaming(SavedScript s)
    {
        if (LibraryColumn.Width.Value == 0) SwitchLibrary(this, new());
        if (_listed.FirstOrDefault(l => l.Script.Is(s)) is not { } row) return;
        if (!LibraryList.Items.Contains(row)) LibraryFilter.Text = "";
        LibraryList.ScrollIntoView(row);
        (row.NewName, row.IsNaming, _naming) = (row.Title, true, row);
    }

    private void NameShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox { IsVisible: true } box) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { box.Focus(); box.SelectAll(); });
    }

    private void NameKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        EndNaming(e.Key == Key.Enter);
        LibraryList.Focus();
    }

    private void NameLeft(object sender, KeyboardFocusChangedEventArgs e) => EndNaming(true);

    private void EndNaming(bool isMeant)
    {
        if (_naming is not { } row) return;
        // The field goes, and with it the keyboard. That comes by here again.
        (_naming, row.IsNaming) = (null, false);
        var to = row.NewName.Trim();
        if (isMeant && to.Length > 0 && to != row.Title) Change(row.Script.Place, "Rename", () =>
        {
            var open = OpenOne(row.Script);
            var now = _scripts.Rename(row.Script, to);
            open?.Renamed(row.Script, now);
            return true;
        });
        else if (_isStale) Refresh();
    }

    // ------------------------------------------------------------ menus and keys

    private void LibraryKey(object sender, KeyEventArgs e)
    {
        if (_naming != null || LibraryList.SelectedItem is not Listed { Script: var s } || Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Enter: Open(s); Editor.Focus(); break;
            case Key.F2 when !s.IsSample: BeginNaming(s); break;
            case Key.Delete when !s.IsSample: Delete(s); break;
            default: return;
        }
        e.Handled = true;
    }

    private void FillLibraryMenu(object sender, ContextMenuEventArgs e)
    {
        // With the key for menus it is for the one that is chosen.
        if ((e.CursorLeft < 0 ? LibraryList.SelectedItem : RowAt(e.OriginalSource)) is not Listed l) { e.Handled = true; return; }
        Fill(LibraryList.ContextMenu!, [new("_Open", () => Open(l.Script)), .. Lines(l.Script)]);
    }

    private static object? RowAt(object what)
    {
        // The mouse may be over letters, and these are no visual.
        for (var at = what as DependencyObject; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at)) if (at is ListBoxItem row) return row.Content;
        return null;
    }

    private void LibraryMenuClosed(object sender, RoutedEventArgs e) => Mark();

    private void ShowPlaceMenu(object sender, RoutedEventArgs e)
    {
        if (Current is not { } s) return;
        var menu = new ContextMenu { PlacementTarget = PlaceButton, Placement = PlacementMode.Bottom };
        Fill(menu, s.Kept is { } kept ? Lines(kept) : [new($"Save to _{GroupOf(ScriptPlace.Project)}", () => Save(s, ScriptPlace.Project)), new($"Save to _{GroupOf(ScriptPlace.Global)}", () => Save(s, ScriptPlace.Global))]);
        menu.IsOpen = true;
    }

    private sealed record Line(string Header, Action Do, string Key = "");

    /// <summary>What can be done with a script that is kept.</summary>
    private IEnumerable<Line?> Lines(SavedScript s)
    {
        foreach (var place in s.IsSample ? [ScriptPlace.Project, ScriptPlace.Global] : new[] { Other(s.Place) }) yield return new($"Copy to _{GroupOf(place)}", () => Copy(s, place));
        if (s.IsSample) yield break;
        yield return new("_Rename…", () => BeginNaming(s), "F2");
        yield return null;
        yield return new("_Delete", () => Delete(s), "Del");
    }

    private static void Fill(ContextMenu menu, IEnumerable<Line?> all)
    {
        menu.Items.Clear();
        foreach (var line in all)
        {
            if (line == null) { menu.Items.Add(new Separator()); continue; }
            var item = new MenuItem { Header = line.Header, InputGestureText = line.Key };
            item.Click += (_, _) => line.Do();
            menu.Items.Add(item);
        }
    }
}
