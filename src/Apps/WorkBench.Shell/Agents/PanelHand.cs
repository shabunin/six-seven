using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SixSeven.Core;
using Portable.Windows;
using Readable = Portable.Readable;

namespace SixSeven.Host;

/// <summary>
/// Works in the windows of an app with the mouse and the keyboard of its stage, as a person does. So the app does the same as with a
/// person, and the user sees what is done. All of it runs on the thread of the app.
/// </summary>
/// <param name="look">Reads the windows that can be used now, the uppermost first.</param>
internal sealed partial class PanelHand(Stage stage, PanelIds ids, Func<IReadOnlyList<PanelPage>> look)
{
    /// <summary>So long the pointer is on its way to something, so that the user can follow it.</summary>
    internal static TimeSpan Way { get; set; } = TimeSpan.FromMilliseconds(200);
    /// <summary>A longer text is pasted, and not typed letter by letter.</summary>
    private const int MostTyped = 60;
    /// <summary>So many rows of a list are looked through for one of them when the list cannot say their words.</summary>
    private const int MostSearched = 500, MostTold = 30;

    // ------------------------------------------------------------ what is meant

    /// <exception cref="ValueException">It is not there, cannot be reached, or several are meant.</exception>
    public PanelThing Find(PanelTarget what)
    {
        var pages = look();
        var found = what.Id > 0 ? ById(what.Id, pages) : ByName(what.Name, pages);
        return what.Part.Length > 0 ? ItsThread.On(found.Element, () => PartOf(found, what.Part)) ?? throw NotNow(what) : found;
    }

    private static ValueException NotNow(PanelTarget what) => new($"{what} cannot be seen now.");

    private PanelThing ById(int id, IReadOnlyList<PanelPage> pages)
    {
        if (pages.SelectMany(p => p.Things).FirstOrDefault(t => t.Id == id) is { } here) return here;
        if (ids.Find(id) is not { } element) throw new ValueException(ids.WasThere(id) ? $"{id} is not there any more. Read it again." : $"There is no {id}. Read it again.");
        if (pages is [{ } first, ..] && WindowOf(element) is var its && pages.All(p => p.Source != its)) throw new ValueException($"{first} has to be answered first.");
        // It has just been scrolled into view.
        return look().SelectMany(p => p.Things).Concat(ItsThread.On(element, () => PanelReader.Whole(element, ids)) ?? []).FirstOrDefault(t => t.Id == id) ?? throw NotNow(new(id, "", ""));
    }

    private static PanelThing ByName(string name, IReadOnlyList<PanelPage> pages)
    {
        foreach (var page in pages)
        {
            var all = page.Things.Where(t => !t.IsText && t.Is(name)).ToList();
            // The same letter by letter comes before nearly the same, what stands by itself before what is in a row, and what can be used before what cannot.
            foreach (var same in new[] { all.Where(t => t.Name == name).ToList(), all })
                foreach (var some in new[] { same, same.Where(t => t.Row == null).ToList(), same.Where(t => t.IsEnabled).ToList(), same.Where(t => t is { IsEnabled: true, Row: null }).ToList() })
                    if (some.Count == 1) return some[0];
            if (all.Count > 1) throw new ValueException($"\"{name}\" is there {all.Count} times: {string.Join(", ", all.Take(MostTold).Select(t => t.Id))}. Say by its number which one.");
        }
        // A row has no name. A few words are enough when only one has them.
        var rows = pages.Take(1).SelectMany(p => p.Things).Where(t => t.IsLine && t.Said.Contains(name, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (rows.Count == 1) return rows[0];
        if (rows.Count > 1) throw new ValueException($"\"{name}\" is in {rows.Count} rows: {string.Join(", ", rows.Take(MostTold).Select(t => t.Id))}. Say by its number which one.");
        if (pages.SelectMany(p => p.Things).Any(t => t.IsText && (t.Is(name) || PanelThing.IsSame(t.Value ?? "", name)))) throw new ValueException($"\"{name}\" is only a text here. There is nothing to do with it.");
        var names = pages.Take(1).SelectMany(p => p.Things).Where(t => t is { IsText: false, IsInner: false, Row: null, Name.Length: > 0, Kind: not "list" }).Select(t => $"\"{t.Name}\"").Distinct().Take(MostTold).ToList();
        throw new ValueException($"There is no \"{name}\" here.{(names.Count > 0 ? $" There is {string.Join(", ", names)}." : "")}");
    }

    /// <summary>What stands in a row under a name or a column. For a list it is the head of the column.</summary>
    private static PanelThing PartOf(PanelThing whole, string part)
    {
        var heads = (whole.Kind == "list" ? whole : whole.List)?.Heads ?? [];
        var column = heads.ToList().FindIndex(h => PanelThing.IsSame(h, part));
        if (column < 0 && int.TryParse(part, out var n) && n > 0 && n <= heads.Count) column = n - 1;
        ValueException Not(string where) => new($"There is no \"{part}\" in {where} {whole.Id}.{(heads.Count > 0 ? $" Its columns: {string.Join(", ", heads)}." : "")}");
        if (whole is { Kind: "list", Element: ItemsControl list })
        {
            var columns = PanelReader.ColumnsOf(list);
            if (column < 0 || PanelReader.HeadsOf(list).FirstOrDefault(h => (h as DataGridColumnHeader)?.Column == columns[column].Column || h is GridViewColumnHeader { Column: { } c } && c == columns[column].Column) is not { } head) throw Not("list");
            return new() { Element = head, Kind = "column", Id = whole.Id, Name = heads[column], IsEnabled = head.IsEnabled };
        }
        if (!whole.IsLine) throw new ValueException($"{Called(whole)} is no row, so there is no \"{part}\" in it.");
        var inner = whole.Parts.Where(p => !p.IsText && p.Is(part)).ToList();
        if (inner.Count == 0) inner = [.. whole.Parts.Where(p => !p.IsText && column >= 0 && p.Column == column)];
        if (inner.Count > 1) throw new ValueException($"\"{part}\" is in row {whole.Id} {inner.Count} times: {string.Join(", ", inner.Select(t => t.Id))}. Say by its number which one.");
        if (inner.Count == 1) return inner[0];
        if (column < 0 || PanelReader.CellsOf((FrameworkElement)whole.Element)?[column] is not { } cell) throw Not("row");
        return new() { Element = cell, Kind = "cell", Id = whole.Id, Name = heads[column], Row = whole, Column = column, IsEnabled = cell.IsEnabled, Value = PanelReader.TextOf(cell), IsForUser = PanelReader.IsSecret(heads[column]) };
    }

    /// <summary>What gets a new value. In a tree the line often has the name, and the only field stands in it.</summary>
    private static PanelThing Settable(PanelThing t) => t.IsLine && t.Parts.Where(p => p.Kind is "field" or "choice" or "check" or "toggle" or "slider" or "date" or "calendar" or "password").ToList() is [var only] ? only : t;

    internal static string Called(PanelThing t) => $"{(t.Kind is "cell" or "column" ? $"{t.Id}/{t.Name}" : t.Name.Length > 0 && !t.IsInner ? $"{t.Id} \"{t.Name}\"" : $"{t.Id}")}";

    /// <summary>What the user gets to read while something is done.</summary>
    public string WordsFor(PanelAction a)
    {
        PanelThing? Meant(PanelTarget what)
        {
            try { return Find(what); }
            // Why not is told when it is to be done.
            catch (ValueException) { return null; }
        }
        static string Named(PanelThing? t, PanelTarget what) => t switch
        {
            null => $"{what}",
            { Kind: "cell", Row: { } row } => $"“{t.Name}” in {Named(row, what)}",
            { Name.Length: > 0, IsInner: false } => $"“{Short(t.Name)}”",
            { IsLine: true, Said: { Length: > 0 } words } => $"“{Short(words)}”",
            { Row: { } row } => $"the {t.Kind} in {Named(row, what)}",
            _ => $"the {t.Kind}",
        };
        static string Short(string text) => text.Length > 40 ? $"{text[..40].TrimEnd()}…" : text;
        var its = a.Verb is PanelVerb.Press or PanelVerb.Double or PanelVerb.Menu or PanelVerb.Set or PanelVerb.Open or PanelVerb.Close or PanelVerb.Drag ? Meant(a.Target) : null;
        var name = Named(its, a.Target);
        return a.Verb switch
        {
            PanelVerb.Press => $"presses {name}",
            PanelVerb.Double => $"presses {name} twice",
            PanelVerb.Menu => $"opens the menu of {name}",
            // What belongs into a field for a password is shown to nobody, even when somebody tries to put it there.
            PanelVerb.Set => its != null && !Settable(its).IsForUser ? $"sets {name} to “{Short(a.Value)}”" : $"sets {name}",
            PanelVerb.Open => $"opens {name}",
            PanelVerb.Close => $"closes {name}",
            PanelVerb.Drag => $"drags {name} to {Named(Meant(a.To), a.To)}",
            PanelVerb.Key => $"presses the key {a.Value}",
            PanelVerb.Wait => $"waits {a.Time.TotalSeconds:0.#} seconds",
            PanelVerb.WaitFor => $"waits for “{Short(a.Value)}”",
            PanelVerb.WaitUntilGone => $"waits until “{Short(a.Value)}” is gone",
            PanelVerb.Select => a.Value.Length > 0 ? $"selects {Short(a.Value)}" : "selects nothing",
            _ => a.Text,
        };
    }

    // ------------------------------------------------------------ what is done

    private static HwndSource? WindowOf(DependencyObject element) => ItsThread.On(element, () => PresentationSource.FromDependencyObject(element) as HwndSource);

    /// <summary>A window that is called by what stands over it.</summary>
    private PanelPage? Titled(PanelTarget what) => what is { Id: 0, Part: "" } ? look().FirstOrDefault(p => !p.IsPanel && !p.IsPopup && PanelThing.IsSame(p.Title, what.Name)) : null;

    /// <summary>The window that something is to be done in, when it is on another thread than this.</summary>
    private HwndSource? Elsewhere(PanelAction a)
    {
        if (stage.Windows.All(w => HwndSource.FromHwnd(w.Handle)?.CheckAccess() != false)) return null;
        var window = a.Verb == PanelVerb.Key ? stage.Active is { } active ? HwndSource.FromHwnd(active.Handle) : null
            : a.Verb == PanelVerb.Close && Titled(a.Target) is { } page ? page.Source : WindowOf(Find(a.Target).Element);
        return window?.CheckAccess() == false ? window : null;
    }

    /// <summary>Does it, and comes back when the app has heard of it. What the app makes of it may take longer.</summary>
    /// <exception cref="ValueException">It cannot be done, and why.</exception>
    public async Task Do(PanelAction a, CancellationToken cancel)
    {
        if (Elsewhere(a) is { } window)
        {
            await ItsThread.Do(window, () => Do(a, cancel), StagedApp.MostSilence);
            return;
        }
        (var written, _written) = (_written, null);
        switch (a.Verb)
        {
            case PanelVerb.Press: await Press(Find(a.Target), cancel); break;
            case PanelVerb.Double: await Press(Find(a.Target), cancel, times: 2); break;
            case PanelVerb.Menu: await Press(Find(a.Target), cancel, button: 1); break;
            case PanelVerb.Set: await Set(Find(a.Target), a.Value, cancel); break;
            case PanelVerb.Open: await Open(Find(a.Target), true, cancel); break;
            case PanelVerb.Close when Titled(a.Target) is { Source.RootVisual: System.Windows.Window w }:
                SystemCommands.CloseWindow(w);
                await Idle();
                break;
            case PanelVerb.Close: await Open(Find(a.Target), false, cancel); break;
            case PanelVerb.Drag: await Drag(Find(a.Target), a.To, cancel); break;
            case PanelVerb.Key:
                if (written?.CheckAccess() == true && written is { IsVisible: true, IsEnabled: true } && written.Focus()) await Idle();
                await Key(a.Value, cancel);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(a), a.Verb, null);
        }
    }

    /// <summary>The field that was written into just now. It was left after that, for many apps take the text only then. But a key that comes next, such as Enter, is meant for it.</summary>
    private Control? _written;

    private static void MayUse(PanelThing t)
    {
        if (t.IsForUser) throw new ValueException($"Only the user can do that with {Called(t)}. Ask them with: ask <what to do>.");
        if (!t.IsEnabled) throw new ValueException($"{Called(t)} is disabled now.");
        if (t.IsText) throw new ValueException($"{Called(t)} can only be read.");
    }

    private async Task Press(PanelThing t, CancellationToken cancel, int button = 0, int times = 1)
    {
        MayUse(t);
        // Some apps show a message below their own popup. With the keys a person gets there all the same.
        if (button == 0 && times == 1 && t.Element is ButtonBase { Focusable: true } b && PointOf(t) == null && Above(b) != null && b.Focus() && b.IsKeyboardFocused)
        {
            await Idle();
            Strike(0x20);
            await Idle();
            return;
        }
        var (x, y) = await Come(t, cancel);
        for (var i = 0; i < times; i++)
        {
            stage.PressMouse(button, true, x, y, i == 0);
            if (times == 1) await Pause(0.3, cancel);
            stage.PressMouse(button, false, x, y);
        }
        await Idle();
    }

    private async Task Set(PanelThing t, string value, CancellationToken cancel)
    {
        t = Settable(t);
        MayUse(t);
        switch (t.Element)
        {
            case ComboBox c: await Choose(c, t, value, cancel); break;
            case Slider s: await Slide(s, t, value, cancel); break;
            case DatePicker or System.Windows.Controls.Calendar: await SetDate(t, value, cancel); break;
            case ToggleButton b when t.Kind is "check" or "toggle" or "radio": await Turn(t, () => b.IsChecked, OnOff(value) ?? throw new ValueException($"{Called(t)} is only on or off, and not \"{value}\"."), cancel); break;
            case ToggleButton { TemplatedParent: Expander }: await Open(t, OnOff(value) ?? throw new ValueException($"{Called(t)} is only open or closed."), cancel); break;
            case UIElement cell when t.Kind == "cell": await SetCell(cell, t, value, cancel); break;
            case Control box when t.Kind == "field":
                await Press(t, cancel);
                if (!box.IsKeyboardFocusWithin && !box.Focus()) throw new ValueException($"{Called(t)} does not take the keyboard.");
                await Write(value, cancel);
                // Not with Enter: that may press a button of the window as well.
                if (box is TextBoxBase { AcceptsTab: true } || box is not TextBoxBase) box.MoveFocus(new(FocusNavigationDirection.Next)); else Strike(9);
                await Idle();
                _written = box;
                break;
            default: throw new ValueException($"{Called(t)} is a {t.Kind}. It has no value that can be set.");
        }
        if (t.Kind != "cell") HasTaken(t, OnOff(value) is { } isOn && t.Element is ToggleButton ? isOn ? "on" : "off" : value);
    }

    /// <summary>An app may refuse what was set, or put the old value back. Then nothing that comes after it makes sense.</summary>
    private void HasTaken(PanelThing t, string wanted)
    {
        // When it is gone, or a window lies before it, the app says itself what is the matter.
        if (look().SelectMany(p => p.Things).FirstOrDefault(x => x.Element == t.Element) is not { Value: { } now } its) return;
        if (its.Notes.Find(n => n.StartsWith("wrong: ", StringComparison.Ordinal)) is { } wrong) throw new ValueException($"{Called(t)} does not take \"{wanted}\": {wrong["wrong: ".Length..]}");
        // It may write the value in its own way: "5 %" for "5".
        if (now != t.Value || now.EndsWith('…') || (wanted.Trim().Length == 0 ? now.Length == 0 : now.Contains(wanted.Trim(), StringComparison.CurrentCultureIgnoreCase))) return;
        throw new ValueException($"{Called(t)} has not taken \"{wanted}\". It is still {(now.Length > 0 ? $"\"{now}\"" : "empty")}.");
    }

    private static bool? OnOff(string value) => value.Trim().ToLowerInvariant() switch { "on" or "yes" or "true" or "1" or "open" or "checked" => true, "off" or "no" or "false" or "0" or "closed" or "unchecked" => false, _ => null };

    private async Task Turn(PanelThing t, Func<bool?> now, bool wanted, CancellationToken cancel)
    {
        // One with three states is pressed twice at most. When the app asks something first, it has not changed yet.
        for (var i = 0; i < 2 && now() != wanted && (i == 0 || look().Any(p => p.Things.Any(x => x.Element == t.Element))); i++) await Press(t, cancel);
    }

    /// <summary>Opens or closes a branch, an expander or the choices of a box.</summary>
    private async Task Open(PanelThing t, bool wanted, CancellationToken cancel)
    {
        MayUse(t);
        switch (t.Element)
        {
            case ComboBox c when c.IsDropDownOpen != wanted:
                await Press(t, cancel);
                c.IsDropDownOpen = wanted;
                await Idle();
                break;
            case ComboBox: break;
            case ToggleButton { TemplatedParent: Expander e }: if (e.IsExpanded != wanted) await Press(t, cancel); break;
            case ToggleButton b when t.Kind == "toggle": await Turn(t, () => b.IsChecked, wanted, cancel); break;
            case HeaderedItemsControl branch when t.Kind == "branch":
                bool IsOpen() => branch is TreeViewItem i ? i.IsExpanded : PanelReader.Flag(branch, "IsExpanded");
                if (IsOpen() == wanted) break;
                if (!branch.HasItems) throw new ValueException($"There is nothing in {Called(t)}.");
                // Its arrow, as far as it has one.
                if (PanelReader.Below(branch).TakeWhile(x => x is not ItemsPresenter).OfType<ToggleButton>().FirstOrDefault(b => b.TemplatedParent == branch && b.IsVisible) is { } arrow)
                    await Press(new() { Element = arrow, Kind = "toggle", Id = t.Id, Name = t.Name, IsEnabled = arrow.IsEnabled }, cancel);
                if (IsOpen() != wanted) await Press(t, cancel, times: 2);
                if (IsOpen() != wanted) branch.GetType().GetProperty("IsExpanded")?.SetValue(branch, wanted);
                await Idle();
                break;
            default:
                if (!wanted) throw new ValueException($"{Called(t)} is a {t.Kind} and cannot be closed.");
                await Press(t, cancel, times: t.Kind == "row" ? 2 : 1);
                break;
        }
    }

    // ------------------------------------------------------------ boxes with choices, sliders, dates

    private async Task Choose(ComboBox c, PanelThing t, string value, CancellationToken cancel)
    {
        if (!c.IsDropDownOpen) { await Press(t, cancel); c.IsDropDownOpen = true; await Idle(); }
        c.UpdateLayout();
        var (index, words) = IndexOf(c, value);
        if (index < 0)
        {
            c.IsDropDownOpen = false;
            await Idle();
            if (!c.IsEditable) throw new ValueException($"{Called(t)} has no choice \"{value}\". It has: {string.Join(" | ", words.Take(MostTold))}{(words.Count > MostTold ? $" and {words.Count - MostTold} more, read \"{t.Id}\"" : "")}.");
            c.Focus();
            await Write(value, cancel);
            Strike(9);
            await Idle();
            return;
        }
        if (PanelReader.Bring(c, index) is not { } row) throw new ValueException($"\"{value}\" cannot be reached in {Called(t)}.");
        await Press(new() { Element = row, Kind = "row", Id = t.Id, Name = value, IsEnabled = row.IsEnabled }, cancel);
        if (c.IsDropDownOpen) { c.IsDropDownOpen = false; await Idle(); }
    }

    /// <summary>Which item of a list has these words, and the words of all as far as they were looked at.</summary>
    internal static (int Index, IReadOnlyList<string> Words) IndexOf(ItemsControl list, string value)
    {
        var said = list.Items.Cast<object>().Select(i => PanelReader.WordsOrSign(Readable.WordsOf(list, i))).ToList();
        int In(List<string> words) => words.IndexOf(value) is >= 0 and var i ? i : words.FindIndex(w => PanelThing.IsSame(w, value));
        if (In(said) is >= 0 and var index) return (index, said);
        // What is drawn for an item is what people see. The item itself may say something else, or nothing.
        var seen = Enumerable.Range(0, Math.Min(list.Items.Count, MostSearched)).Select(i => PanelReader.Bring(list, i) is { } row ? PanelReader.TextOf(row) : "").ToList();
        return (In(seen), seen.All(w => w.Length == 0) ? said : seen);
    }

    private async Task Slide(Slider s, PanelThing t, string text, CancellationToken cancel)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && !double.TryParse(text, out value) || value < s.Minimum || value > s.Maximum)
            throw new ValueException($"{Called(t)} goes from {s.Minimum.ToString("0.##", CultureInfo.InvariantCulture)} to {s.Maximum.ToString("0.##", CultureInfo.InvariantCulture)}, and not to \"{text}\".");
        bool IsThere() => Math.Abs(s.Value - value) < 1e-6 * Math.Max(1, s.Maximum - s.Minimum);
        if (IsThere()) return;
        await Come(t, cancel);
        // Some apps take the value only when the knob is let go.
        if (PanelReader.Below(s).OfType<Track>().FirstOrDefault() is { Thumb: { } knob } track && PointOf(knob, null) is { } from)
        {
            var isAcross = s.Orientation == Orientation.Horizontal;
            var each = isAcross ? track.ValueFromDistance(1, 0) : track.ValueFromDistance(0, 1);
            if (each != 0 && !double.IsNaN(each))
            {
                var way = (value - s.Value) / each * ScaleOf(s);
                var (x, y) = isAcross ? (from.X + (int)Math.Round(way), from.Y) : (from.X, from.Y + (int)Math.Round(way));
                await MoveTo(from.X, from.Y, cancel);
                stage.PressMouse(0, true, from.X, from.Y, true);
                await MoveTo(x, y, cancel);
                stage.PressMouse(0, false, x, y);
                await Idle();
            }
        }
        // It stops at whole points of the screen. The keys do the rest.
        for (var i = 0; i < 20 && !IsThere() && s.SmallChange > 0 && Math.Abs(s.Value - value) >= s.SmallChange * 0.99; i++)
        {
            s.Focus();
            Strike(s.Value < value ? 0x27 : 0x25);
            await Idle();
        }
        if (!IsThere()) s.SetCurrentValue(RangeBase.ValueProperty, value);
    }

    private async Task SetDate(PanelThing t, string value, CancellationToken cancel)
    {
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) throw new ValueException($"{Called(t)} takes a date like 2026-12-24, and not \"{value}\".");
        if (t.Element is DatePicker p)
        {
            if (PanelReader.Below(p).OfType<DatePickerTextBox>().FirstOrDefault() is not { } box) { p.SetCurrentValue(DatePicker.SelectedDateProperty, day); return; }
            await Press(new() { Element = box, Kind = "field", Id = t.Id, Name = t.Name, IsEnabled = box.IsEnabled }, cancel);
            await Write(day.ToString("d", CultureInfo.CurrentCulture), cancel);
            Strike(13);
            await Idle();
            return;
        }
        var all = (System.Windows.Controls.Calendar)t.Element;
        all.SetCurrentValue(System.Windows.Controls.Calendar.DisplayDateProperty, day);
        all.UpdateLayout();
        if (PanelReader.Below(all).OfType<CalendarDayButton>().FirstOrDefault(b => b.DataContext is DateTime d && d.Date == day) is not { } button) throw new ValueException($"{value} cannot be chosen in {Called(t)}.");
        await Press(new() { Element = button, Kind = "button", Id = t.Id, Name = value, IsEnabled = button.IsEnabled }, cancel);
    }

    /// <summary>Changes a cell of a table that has to be opened for that.</summary>
    private async Task SetCell(UIElement place, PanelThing t, string value, CancellationToken cancel)
    {
        if (place is not DataGridCell { Column: { } column } || ItemsControl.ItemsControlFromItemContainer(t.Row!.Element) is not DataGrid grid) throw new ValueException($"There is nothing in {Called(t)} that can be changed there. Perhaps \"double {t.Id}\" opens it.");
        if (grid.IsReadOnly || column.IsReadOnly) throw new ValueException($"{Called(t)} cannot be changed.");
        DataGridCell Cell() => PanelReader.CellsOf((FrameworkElement)t.Row.Element)?[t.Column] as DataGridCell ?? throw new ValueException($"{Called(t)} is not there any more.");
        await Press(t, cancel);
        if (column is DataGridCheckBoxColumn)
        {
            bool? Now() => PanelReader.Below(Cell()).OfType<CheckBox>().FirstOrDefault()?.IsChecked;
            var wanted = OnOff(value) ?? throw new ValueException($"{Called(t)} is only on or off, and not \"{value}\".");
            for (var i = 0; i < 2 && Now() != wanted; i++) { Strike(0x20, " "); await Idle(); }
            Strike(13);
            await Idle();
            return;
        }
        if (!Cell().IsEditing) { Strike(0x71); await Idle(); }
        if (!Cell().IsEditing) { grid.BeginEdit(); await Idle(); }
        Cell().UpdateLayout();
        var editor = PanelReader.Below(Cell()).FirstOrDefault(x => x is TextBox or ComboBox);
        if (!Cell().IsEditing || editor == null) throw new ValueException($"{Called(t)} cannot be changed there.");
        if (editor is ComboBox c) await Choose(c, new() { Element = c, Kind = "choice", Id = t.Id, Name = t.Name }, value, cancel);
        else { ((UIElement)editor).Focus(); await Write(value, cancel); }
        Strike(13);
        await Idle();
        // One that does not take the value stays open, and nothing else can be done in the table then.
        if (!Cell().IsEditing) return;
        var why = Validation.GetErrors(editor).FirstOrDefault()?.ErrorContent;
        for (var i = 0; i < 2; i++) { Strike(0x1B); await Idle(); }
        throw new ValueException($"{Called(t)} does not take \"{value}\"{(why != null ? $": {why}" : "")}.");
    }

    // ------------------------------------------------------------ dragging

    private async Task Drag(PanelThing from, PanelTarget target, CancellationToken cancel)
    {
        MayUse(from);
        var to = Find(target);
        if (to.IsForUser) MayUse(to);
        if (!to.Element.CheckAccess()) throw new ValueException($"{Called(from)} and {Called(to)} are in windows that know nothing of each other.");
        // Both have to be in view at once.
        var (bx, by) = await Come(to, cancel, isMoved: false);
        var (ax, ay) = await Come(from, cancel);
        if (PointOf(to) is not { } there) throw new ValueException($"{Called(from)} and {Called(to)} are too far from each other to be seen at once.");
        (bx, by) = there;
        stage.PressMouse(0, true, ax, ay, true);
        // It begins only when the mouse has gone a little way.
        for (var i = 1; i <= 8; i++) { stage.MoveMouse(ax + 2 * i, ay + (Cells.On ? 0 : i)); await Idle(); }
        await MoveTo(bx, by, cancel);
        for (var i = 0; i < 2; i++) { stage.MoveMouse(bx + (i + 1) % 2, by); await Idle(); }
        await Pause(0.3, cancel);
        var isRefused = stage.Desktop.MayDrop == false;
        if (isRefused) { Strike(0x1B); await Idle(); }
        stage.PressMouse(0, false, bx, by);
        await Idle();
        if (isRefused) throw new ValueException($"{Called(from)} cannot be let go on {Called(to)}.");
    }

    // ------------------------------------------------------------ the mouse

    /// <summary>Brings something into view and the pointer to it.</summary>
    private async Task<(int X, int Y)> Come(PanelThing t, CancellationToken cancel, bool isMoved = true)
    {
        // A press beside an open menu only closes the menu.
        for (var i = 0; i < 3 && look() is [{ IsPopup: true, Title: "Menu" or "Choices" }, ..] open && PresentationSource.FromDependencyObject(t.Element) is var its && open.All(p => !p.IsPopup || p.Source != its); i++)
        {
            Strike(0x1B);
            await Idle();
        }
        if (PointOf(t) is not { } at)
        {
            var shown = t.Kind == "branch" ? PanelReader.OwnParts(t.Element).OfType<FrameworkElement>().FirstOrDefault(e => e.IsVisible) ?? t.Element : t.Element;
            if (shown is FrameworkElement e) { e.BringIntoView(); e.UpdateLayout(); }
            else (shown as FrameworkContentElement)?.BringIntoView();
            await Idle();
            var there = PointOf(t);
            // It lies beyond the edge of the window, or is cut off, and nothing there can be scrolled.
            for (var i = 0; i < 3 && there == null && Enlarge(shown as UIElement); i++) { await Idle(); there = PointOf(t); }
            at = there ?? throw new ValueException($"The mouse does not get to {Called(t)}. {WhyNot(shown as UIElement)}");
        }
        if (isMoved) await MoveTo(at.X, at.Y, cancel);
        return at;
    }

    /// <summary>Gives the window as much room as it needs to show this. A person would do the same.</summary>
    private bool Enlarge(UIElement? e)
    {
        if (e == null || PresentationSource.FromVisual(e) is not HwndSource { RootVisual: UIElement root } source) return false;
        var end = e.TransformToAncestor(root).TransformBounds(new(e.RenderSize)).BottomRight;
        // What lies around it gets larger with the window.
        var room = PanelReader.RoomOf(e, root, out _);
        if (room.IsEmpty) room = new(root.RenderSize);
        var (more, below) = (Math.Max(end.X - room.Right, 0), Math.Max(end.Y - room.Bottom, 0));
        if (more == 0 && below == 0) return false;
        var (width, height) = (root.RenderSize.Width + more, root.RenderSize.Height + below);
        if (source.Handle == stage.First?.Handle)
        {
            var size = (Vector)root.PointToScreen(new(width, height)) - (Vector)root.PointToScreen(new());
            return stage.Enlarge((int)Math.Ceiling(size.X), (int)Math.Ceiling(size.Y));
        }
        if (root is not System.Windows.Window { ResizeMode: ResizeMode.CanResize or ResizeMode.CanResizeWithGrip } window) return false;
        (window.Width, window.Height) = (Math.Min(width, window.MaxWidth), Math.Min(height, window.MaxHeight));
        return true;
    }

    private static string WhyNot(UIElement? e) =>
        e == null || PresentationSource.FromVisual(e) == null ? "It is gone."
        : PanelReader.Reach(e) is "out of sight" or "squeezed" ? "It is out of sight, and nothing there can be scrolled."
        : Above(e) is not { } above ? "Something lies over it."
        : ItsThread.On(above, () => (above.RootVisual as System.Windows.Window)?.Title) is { } title ? $"The window \"{title}\" lies over it." : "A popup lies over it.";

    /// <summary>The other window that lies over something, if there is one.</summary>
    private static HwndSource? Above(UIElement e) => PresentationSource.FromVisual(e) is not HwndSource { RootVisual: UIElement root } source ? null : PanelReader.Points
        .Select(p => OnScreen(e, root, new(e.RenderSize.Width * p.X, e.RenderSize.Height * p.Y)))
        .Select(at => Portable.Windows.Window.At((int)at.X, (int)at.Y)?.Root?.Handle)
        .FirstOrDefault(h => h != null && h != source.Handle) is { } over ? HwndSource.FromHwnd(over) : null;

    private async Task MoveTo(int x, int y, CancellationToken cancel)
    {
        const int steps = 10;
        var (fromX, fromY) = stage.MouseAt;
        for (var i = 1; i < steps && Way > TimeSpan.Zero; i++)
        {
            stage.MoveMouse(fromX + (x - fromX) * i / steps, fromY + (y - fromY) * i / steps);
            await Task.Delay(Way / steps, cancel);
        }
        cancel.ThrowIfCancellationRequested();
        stage.MoveMouse(x, y);
        await Idle();
    }

    private static double ScaleOf(Visual e) => PresentationSource.FromVisual(e)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

    /// <summary>A point of the desktop where something can be pressed. Null when it is out of sight or covered.</summary>
    private static (int X, int Y)? PointOf(PanelThing t)
    {
        if (t.Element is ContentElement piece) return PointOf(piece);
        if (t.Element is not UIElement e) return null;
        if (t is not { Kind: "row" or "branch" }) return PointOf(e, null);
        // Not on something in the row that does something else. Its texts are the best places.
        var texts = t.Kind == "branch" ? PanelReader.OwnParts(e).Where(p => p is TextBlock) : t.Parts.Where(p => p.Kind == "text").Select(p => p.Element);
        foreach (var text in texts.OfType<UIElement>().Where(x => x.IsVisible)) if (PointOf(text, e) is { } at) return at;
        return t.Kind == "branch" && PanelReader.OwnParts(e).OfType<UIElement>().FirstOrDefault(p => p is { IsVisible: true } and not (ToggleButton or TextBoxBase or ComboBox)) is { } own ? PointOf(own, e) : PointOf(e, e);
    }

    private static (int X, int Y)? PointOf(ContentElement piece)
    {
        if (piece is not TextElement text) return null;
        DependencyObject? holder = text;
        while (holder is not (null or UIElement)) holder = ContentOperations.GetParent((ContentElement)holder) ?? LogicalTreeHelper.GetParent(holder);
        if (holder is not UIElement e || PresentationSource.FromVisual(e) is not HwndSource { RootVisual: UIElement root }) return null;
        var place = text.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        var at = OnScreen(e, root, new(place.X + 3, place.Y + place.Height / 2));
        return root.InputHitTest(root.PointFromScreen(at)) != null ? ((int)at.X, (int)at.Y) : null;
    }

    /// <summary>A point of the screen is a whole cell in a terminal. The middle of a line must not become the next one.</summary>
    private static Point OnScreen(UIElement e, UIElement root, Point p)
    {
        if (!Cells.On) return e.PointToScreen(p);
        var at = e == root ? p : e.TransformToAncestor(root).Transform(p);
        return root.PointToScreen(new(Math.Floor(at.X / 8) * 8, Math.Floor(at.Y / 16) * 16));
    }

    /// <param name="row">The row that is meant, when it is one: nothing else in it may be hit.</param>
    private static (int X, int Y)? PointOf(UIElement e, UIElement? row)
    {
        if (PresentationSource.FromVisual(e) is not HwndSource { RootVisual: UIElement root } source) return null;
        foreach (var (x, y) in PanelReader.Points)
        {
            var at = OnScreen(e, root, new(e.RenderSize.Width * x, e.RenderSize.Height * y));
            if (Portable.Windows.Window.At((int)at.X, (int)at.Y)?.Root?.Handle != source.Handle) continue;
            if (PanelReader.HitAt(root, root.PointFromScreen(at)) is not { } hit) continue;
            var its = row ?? e;
            if (hit != its && !its.IsAncestorOf(hit)) continue;
            if (row != null && IsOther(hit, row)) continue;
            return ((int)at.X, (int)at.Y);
        }
        return null;
    }

    private static bool IsOther(DependencyObject hit, UIElement row)
    {
        for (var e = hit; e != null && e != row; e = VisualTreeHelper.GetParent(e)) if (e is ButtonBase or TextBoxBase or PasswordBox or Selector or RangeBase or Thumb && e is not DataGridRowHeader) return true;
        return false;
    }

    // ------------------------------------------------------------ the keyboard

    private static readonly Dictionary<string, int> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Enter"] = 13, ["Return"] = 13, ["Escape"] = 27, ["Esc"] = 27, ["Tab"] = 9, ["Space"] = 32, ["Delete"] = 46, ["Del"] = 46, ["Backspace"] = 8, ["Insert"] = 45, ["Home"] = 36, ["End"] = 35,
        ["PageUp"] = 33, ["PageDown"] = 34, ["Left"] = 37, ["Up"] = 38, ["Right"] = 39, ["Down"] = 40, ["Ctrl"] = 0x11, ["Control"] = 0x11, ["Shift"] = 0x10, ["Alt"] = 0x12,
    };

    [GeneratedRegex(@"^(?<keys>\S+)(\s+(?<times>\d{1,2}))?$")] private static partial Regex Keys();

    private async Task Key(string text, CancellationToken cancel)
    {
        ValueException Wrong() => new($"There is no key \"{text}\". There is Enter, Escape, Tab, Space, Delete, Backspace, Up, Down, Left, Right, Home, End, PageUp, PageDown, F1 to F12, a letter or a digit, also Ctrl+A, or Down 3 for three times.");
        if (Keys().Match(text.Trim()) is not { Success: true } m) throw Wrong();
        var all = m.Groups["keys"].Value.Split('+', StringSplitOptions.RemoveEmptyEntries).Select(k => (Name: k, Number: Names.TryGetValue(k, out var n) ? n : k.Length == 1 && char.IsAsciiLetterOrDigit(k[0]) ? char.ToUpperInvariant(k[0]) : k[0] is 'F' or 'f' && int.TryParse(k[1..], out var f) && f is > 0 and <= 24 ? 0x6F + f : 0)).ToList();
        if (all.Count == 0 || all.Any(k => k.Number == 0)) throw Wrong();
        var (held, last) = (all[..^1], all[^1]);
        foreach (var t in look().SelectMany(p => p.Things).Where(t => t.IsForUser && t.Element is UIElement && t.Element.CheckAccess()))
        {
            // It may be left and confirmed, but nothing is written into it.
            if (t.Kind is "password" or "field" or "choice" ? t.Element is UIElement { IsKeyboardFocusWithin: true } && last.Number is not (9 or 13 or 27) : t.Element is UIElement { IsKeyboardFocusWithin: true } or Button { IsDefault: true } && last.Number is 13 or 32) MayUse(t);
        }
        for (var i = m.Groups["times"].Success ? int.Parse(m.Groups["times"].Value, CultureInfo.InvariantCulture) : 1; i > 0; i--)
        {
            cancel.ThrowIfCancellationRequested();
            foreach (var k in held) stage.PressKey(k.Number, true);
            Strike(last.Number, held.Count == 0 && last.Name.Length == 1 ? last.Name : last.Number == 32 && held.Count == 0 ? " " : "");
            foreach (var k in held.AsEnumerable().Reverse()) stage.PressKey(k.Number, false);
            await Idle();
        }
    }

    private void Strike(int key, string text = "")
    {
        if (key > 0) stage.PressKey(key, true);
        if (text.Length > 0) stage.Type(text);
        if (key > 0) stage.PressKey(key, false);
    }

    /// <summary>Writes into the field that has the keyboard, in place of what is there.</summary>
    private async Task Write(string text, CancellationToken cancel)
    {
        stage.PressKey(0x11, true);
        Strike('A');
        stage.PressKey(0x11, false);
        if (text.Length == 0) Strike(46);
        else if (text.Length > MostTyped || text.Contains('\n', StringComparison.Ordinal))
        {
            // The stage has a clipboard of its own, so that of the user stays as it is.
            Clipboard.SetText(text.ReplaceLineEndings());
            stage.PressKey(0x11, true);
            Strike('V');
            stage.PressKey(0x11, false);
        }
        else
            foreach (var c in text)
            {
                Strike(char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : c == ' ' ? 32 : 0, c.ToString());
                if (Way > TimeSpan.Zero) await Task.Delay(12, cancel);
            }
        await Idle();
    }

    // ------------------------------------------------------------ time

    private static Task Pause(double part, CancellationToken cancel) => Way > TimeSpan.Zero ? Task.Delay(Way * part, cancel) : Idle();

    /// <summary>Until the app has done what it had to do just now. One that is never done is not waited for.</summary>
    internal static async Task Idle()
    {
        for (var i = 0; i < 2; i++) await Task.WhenAny(Dispatcher.CurrentDispatcher.InvokeAsync(static () => { }, DispatcherPriority.ContextIdle).Task, Task.Delay(1000));
    }
}
