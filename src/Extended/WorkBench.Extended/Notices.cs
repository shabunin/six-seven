using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WorkBench.Extended;

/// <summary>What a notice is about. The theme has a ground and a colour of text for each.</summary>
public enum NoticeKind { News, Good, Warning, Error }

/// <summary>Something that the user can do about a notice. It is a button at its end.</summary>
public sealed class NoticeAction
{
    public NoticeAction(string name, Action act) => (Name, Act) = (name, act);
    public string Name { get; }
    public Action Act { get; }
    /// <summary>What it does, in more words.</summary>
    public string? Details { get; set; }
    /// <summary>The notice stays after it was pressed. Usually it goes, for the user has answered it.</summary>
    public bool Stays { get; set; }
}

/// <summary>Something that the user should know, and that does not stop them in what they do. It may change while it is seen.</summary>
public sealed class Notice : INotifyPropertyChanged
{
    private string _text;
    private NoticeKind _kind;
    private ImageSource? _icon;
    private IReadOnlyList<NoticeAction> _actions;
    private bool _canClose = true;

    public Notice(string text, params NoticeAction[] actions) => (_text, _actions) = (text, actions);

    public string Text { get => _text; set => Set(ref _text, value); }
    public NoticeKind Kind { get => _kind; set { Set(ref _kind, value); Tell(nameof(Icon)); } }
    /// <summary>Another icon than the one of its kind.</summary>
    public ImageSource? Icon { get => _icon ?? (_kind switch { NoticeKind.Good => Icons.Check, NoticeKind.Warning or NoticeKind.Error => Icons.Warning, _ => Icons.Info }); set => Set(ref _icon, value); }
    public IReadOnlyList<NoticeAction> Actions { get => _actions; set => Set(ref _actions, value); }
    /// <summary>There is a cross to close it with.</summary>
    public bool CanClose { get => _canClose; set => Set(ref _canClose, value); }
    /// <summary>It waits for an answer, so newer ones without that come after it.</summary>
    public bool IsPinned { get; set; }
    /// <summary>It goes by itself after that. It waits while the mouse or the keyboard is on the notices.</summary>
    public TimeSpan? Time { get; set; }
    /// <summary>There is one notice at most with the same topic: a new one comes in place of the one before.</summary>
    public string? Topic { get; set; }

    /// <summary>The user has closed it with the cross.</summary>
    public event Action? Closed;
    public event PropertyChangedEventHandler? PropertyChanged;

    internal TimeSpan Left;
    internal void Close() => Closed?.Invoke();

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Tell(name);
    }

    private void Tell(string name) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>The notices of a window, or of several windows that show the same. The newest is the first.</summary>
public class NoticeList : ObservableCollection<Notice>
{
    /// <summary>Nobody reads more of them. The oldest go then.</summary>
    private const int Most = 100;

    private readonly HashSet<object> _holders = new();
    private DispatcherTimer? _timer;

    /// <summary>Shows a notice. When the same is shown already, that one stays, and its time begins anew.</summary>
    public void Tell(Notice notice)
    {
        notice.Left = notice.Time ?? TimeSpan.Zero;
        var at = notice.Topic == null ? IndexOf(notice) : IndexOf(this.FirstOrDefault(n => n.Topic == notice.Topic)!);
        if (at >= 0) { if (this[at] != notice) this[at] = notice; }
        else if (this.FirstOrDefault(n => !n.IsPinned) is { } last && last.Topic == notice.Topic && last.Text == notice.Text && last.Kind == notice.Kind && last.Actions.Count == 0 && notice.Actions.Count == 0) last.Left = notice.Left;
        else
        {
            Insert(notice.IsPinned ? 0 : this.TakeWhile(n => n.IsPinned).Count(), notice);
            for (var i = Count - 1; i > 0 && Count > Most; i--) if (this[i].CanClose) RemoveAt(i);
        }
        if (notice.Time == null) return;
        if (_timer == null)
        {
            _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
            _timer.Tick += (_, _) => Tick();
        }
        _timer.Start();
    }

    /// <summary>The notice with a topic, or null when there is none now.</summary>
    public Notice? Find(string topic) => this.FirstOrDefault(n => n.Topic == topic);

    /// <summary>Takes away the notice with a topic, if there is one.</summary>
    public void Close(string topic)
    {
        if (Find(topic) is { } notice) Remove(notice);
    }

    /// <summary>Takes away all that the user may close.</summary>
    public void CloseAll()
    {
        foreach (var n in this.Where(n => n.CanClose).ToList())
        {
            Remove(n);
            n.Close();
        }
    }

    /// <summary>No notice goes by itself while somebody looks at them.</summary>
    internal void Hold(object who, bool isHeld) { if (isHeld) _holders.Add(who); else _holders.Remove(who); }

    private void Tick()
    {
        if (_holders.Count > 0) return;
        foreach (var n in this.Where(n => n.Time != null).ToList()) if ((n.Left -= _timer!.Interval) <= TimeSpan.Zero) Remove(n);
        if (this.All(n => n.Time == null)) _timer!.Stop();
    }
}

/// <summary>
/// Shows notices one below the other. It belongs to the bottom of a window or a panel: nothing that the user works with moves away from
/// the mouse there when a notice comes or goes. When there are many it shows the newest ones, and tells how many more there are.
/// </summary>
[TemplatePart(Name = "PART_Lines", Type = typeof(ItemsControl))]
[TemplatePart(Name = "PART_More", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_CloseAll", Type = typeof(ButtonBase))]
public class NoticeBar : Control
{
    static NoticeBar() => DefaultStyleKeyProperty.OverrideMetadata(typeof(NoticeBar), new FrameworkPropertyMetadata(typeof(NoticeBar)));

    private readonly ObservableCollection<Notice> _shown = new();
    private ButtonBase? _more, _closeAll;
    private ItemsControl? _lines;
    private UIElement? _before;
    private bool _isOpen;

    public NoticeBar()
    {
        if (Looks.InCells) DefaultStyleKey = Looks.Key("NoticeBarInCells");
        SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(Press));
        MouseEnter += (_, _) => Hold();
        MouseLeave += (_, _) => Hold();
        Unloaded += (_, _) => Notices?.Hold(this, false);
    }

    public static readonly DependencyProperty NoticesProperty = DependencyProperty.Register(nameof(Notices), typeof(NoticeList), typeof(NoticeBar), new PropertyMetadata(null, (o, e) =>
    {
        var bar = (NoticeBar)o;
        if (e.OldValue is NoticeList old) { old.CollectionChanged -= bar.Renew; old.Hold(bar, false); }
        if (e.NewValue is NoticeList now) now.CollectionChanged += bar.Renew;
        bar.Renew();
    }));
    public NoticeList? Notices { get => (NoticeList?)GetValue(NoticesProperty); set => SetValue(NoticesProperty, value); }

    public static readonly DependencyProperty MostProperty = DependencyProperty.Register(nameof(Most), typeof(int), typeof(NoticeBar), new PropertyMetadata(3, (o, _) => ((NoticeBar)o).Renew()));
    /// <summary>So many are seen as long as the user does not want to see all.</summary>
    public int Most { get => (int)GetValue(MostProperty); set => SetValue(MostProperty, value); }

    /// <summary>Those that are seen now.</summary>
    internal IReadOnlyList<Notice> Shown => _shown;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        (_lines, _more, _closeAll) = (GetTemplateChild("PART_Lines") as ItemsControl, GetTemplateChild("PART_More") as ButtonBase, GetTemplateChild("PART_CloseAll") as ButtonBase);
        if (_lines != null) _lines.ItemsSource = _shown;
        ShowRest();
    }

    private void Renew(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Renew();
        // Who does not see it is told of it by the program that reads the window aloud.
        if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Replace && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged) && e.NewItems![0] is Notice notice)
        {
            AutomationProperties.SetName(this, notice.Text);
            (UIElementAutomationPeer.FromElement(this) ?? UIElementAutomationPeer.CreatePeerForElement(this))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private void Renew()
    {
        var all = (IList<Notice>?)Notices ?? Array.Empty<Notice>();
        if (all.Count <= Most) _isOpen = false;
        // The line that tells of one more would take the same room as that one.
        var count = _isOpen || all.Count <= Most + 1 ? all.Count : Most;
        for (var i = _shown.Count - 1; i >= 0; i--)
        {
            if (all.IndexOf(_shown[i]) is >= 0 and var at && at < count) continue;
            if (Keyboard.FocusedElement is FrameworkElement { DataContext: var on } e && IsAncestorOf(e) && (on == _shown[i] || on is NoticeAction a && _shown[i].Actions.Contains(a))) GiveBack();
            _shown.RemoveAt(i);
        }
        for (var i = 0; i < count; i++) if (i >= _shown.Count || _shown[i] != all[i]) _shown.Insert(i, all[i]);
        ShowRest();
        if (all.Count == 0) Notices?.Hold(this, false);
        SetCurrentValue(VisibilityProperty, all.Count > 0 ? Visibility.Visible : Visibility.Collapsed);
    }

    /// <summary>Tells how many there are that are not seen.</summary>
    private void ShowRest()
    {
        if (_more == null) return;
        var rest = (Notices?.Count ?? 0) - _shown.Count;
        _more.Content = _isOpen ? "Show Less" : $"{rest} More";
        _more.Visibility = _isOpen || rest > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_closeAll != null) _closeAll.Visibility = _more.Visibility;
    }

    // ------------------------------------------------------------ the user

    private void Press(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not ButtonBase button) return;
        e.Handled = true;
        if (button == _more) { _isOpen = !_isOpen; Renew(); return; }
        GiveBack();
        if (button == _closeAll) Notices?.CloseAll();
        else if (button.DataContext is NoticeAction act && _shown.FirstOrDefault(n => n.Actions.Contains(act)) is { } of)
        {
            if (!act.Stays) Notices?.Remove(of);
            act.Act();
        }
        else if (button.DataContext is Notice notice) Close(notice);
    }

    private void Close(Notice notice)
    {
        Notices?.Remove(notice);
        notice.Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || !IsKeyboardFocusWithin) return;
        e.Handled = true;
        GiveBack();
    }

    /// <summary>Gives the keyboard to the first button of the newest notice.</summary>
    /// <returns>False when there is none.</returns>
    public bool Reach()
    {
        if (!IsVisible) return false;
        UpdateLayout();
        return MoveFocus(new(FocusNavigationDirection.First)) && IsKeyboardFocusWithin;
    }

    // ------------------------------------------------------------ the keyboard

    protected override void OnPreviewGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnPreviewGotKeyboardFocus(e);
        // The notices only borrow the keyboard. The user goes on where they were.
        if (e.OldFocus is UIElement from and not Window && from != this && !IsAncestorOf(from)) _before = from;
    }

    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        Hold();
    }

    private void GiveBack()
    {
        var to = _before;
        _before = null;
        if (IsKeyboardFocusWithin && !(to is { IsVisible: true, IsEnabled: true } && Keyboard.Focus(to) == to)) Keyboard.Focus(Window.GetWindow(this));
    }

    private void Hold() => Notices?.Hold(this, IsMouseOver || IsKeyboardFocusWithin);
}

/// <summary>
/// The place of the parts of one notice: an icon, the text, the buttons and the cross, in this order. Where there is little room the buttons
/// go below the text. A long text is cut after some lines, and all of it is there when the mouse stays on it.
/// </summary>
public sealed class NoticeRow : Panel
{
    private const int MostLines = 3;

    private bool _isBelow;
    private double _line;

    private static double Gap => Looks.InCells ? 8 : 8;

    protected override Size MeasureOverride(Size room)
    {
        if (InternalChildren.Count != 4) return default;
        var (icon, text, acts, cross) = (InternalChildren[0], (TextBlock)InternalChildren[1], InternalChildren[2], InternalChildren[3]);
        var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
        icon.Measure(free);
        cross.Measure(free);
        text.Measure(free);
        var wanted = text.DesiredSize.Width;
        _line = text.DesiredSize.Height;
        var beside = icon.DesiredSize.Width + Gap + (cross.DesiredSize.Width > 0 ? cross.DesiredSize.Width + Gap : 0);
        acts.Measure(new(Math.Max(0, room.Width - beside), double.PositiveInfinity));
        var buttons = acts.DesiredSize.Width;
        // A text of a few words has to stay in one line, and a long one should have more room than its buttons.
        _isBelow = buttons > 0 && room.Width - beside - buttons - Gap < Math.Min(wanted, Looks.InCells ? 320 : Looks.Grow(300));
        var width = Math.Max(0, room.Width - beside - (_isBelow || buttons == 0 ? 0 : buttons + Gap));
        if (width < wanted)
        {
            text.Measure(new(width, double.PositiveInfinity));
            var isCut = text.DesiredSize.Height > _line * MostLines + 1;
            if (isCut) text.Measure(new(width, _line * MostLines));
            text.ToolTip = isCut ? text.Text : null;
        }
        else text.ToolTip = null;
        var high = Math.Max(Math.Max(icon.DesiredSize.Height, text.DesiredSize.Height), cross.DesiredSize.Height);
        high = _isBelow ? high + Below + acts.DesiredSize.Height : Math.Max(high, acts.DesiredSize.Height);
        return new(double.IsInfinity(room.Width) ? beside + wanted + (buttons > 0 ? Gap + buttons : 0) : room.Width, high);
    }

    private static double Below => Looks.InCells ? 0 : 5;

    protected override Size ArrangeOverride(Size size)
    {
        if (InternalChildren.Count != 4) return size;
        var (icon, text, acts, cross) = (InternalChildren[0], InternalChildren[1], InternalChildren[2], InternalChildren[3]);
        var top = _isBelow ? size.Height - Below - acts.DesiredSize.Height : size.Height;
        // What stands beside a text of several lines stands beside the first of them.
        var first = Math.Max(Math.Max(_line, icon.DesiredSize.Height), Math.Max(cross.DesiredSize.Height, _isBelow ? 0 : acts.DesiredSize.Height));
        var isOne = text.DesiredSize.Height <= first;
        double At(double high) => Math.Max(0, Math.Round(((isOne ? top : first) - high) / 2));
        var (x, right) = (icon.DesiredSize.Width + Gap, size.Width);
        icon.Arrange(new(0, At(icon.DesiredSize.Height), icon.DesiredSize.Width, icon.DesiredSize.Height));
        if (cross.DesiredSize.Width > 0)
        {
            right -= cross.DesiredSize.Width;
            cross.Arrange(new(right, At(cross.DesiredSize.Height), cross.DesiredSize.Width, cross.DesiredSize.Height));
            right -= Gap;
        }
        else cross.Arrange(default);
        if (_isBelow) acts.Arrange(new(x, top + Below, acts.DesiredSize.Width, acts.DesiredSize.Height));
        else if (acts.DesiredSize.Width > 0)
        {
            right -= acts.DesiredSize.Width;
            acts.Arrange(new(right, At(acts.DesiredSize.Height), acts.DesiredSize.Width, acts.DesiredSize.Height));
            right -= Gap;
        }
        else acts.Arrange(default);
        text.Arrange(new(x, isOne ? At(text.DesiredSize.Height) : Math.Max(0, Math.Round((first - _line) / 2)), Math.Max(0, right - x), text.DesiredSize.Height));
        return size;
    }
}
