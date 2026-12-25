using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SixSeven.Bus;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>
/// Shows all that an agent wants to do on the bus: each device or group address, and what it gets. Whoever is asked says yes or no here,
/// and can tell the agent why not. It closes by itself when nobody has to answer any more.
/// </summary>
internal sealed class QuestionWindow : DialogWindow
{
    private readonly SessionClient _session;
    // Half a row is not possible in a terminal: one part would lie over the other.
    private readonly Thickness _gap = new(0, Looks.InCells ? 0 : 8, 0, 0);
    private readonly TextBlock _who = new() { TextWrapping = TextWrapping.Wrap, Ink = Palette.TextSoft };
    private readonly DockPanel _reason = new();

    /// <param name="wish">What the agent wants, in one sentence.</param>
    /// <param name="answer">Gives the answer: whether it may, whether that is for all downloads from now on, and why not.</param>
    public QuestionWindow(Window? owner, SessionClient session, SessionQuestion question, string wish, Action<bool, bool, string> answer)
    {
        (_session, Question) = (session, question);
        Resources.MergedDictionaries.Add(ListLooks.Framed);
        (Title, Owner, Width, MinWidth, WindowStartupLocation, ShowInTaskbar) = ("An Agent Asks", owner, Looks.Grow(760), Looks.Grow(560), WindowStartupLocation.CenterOwner, false);
        var hasParts = question.Parts.Count > 0;
        if (hasParts) (Height, MinHeight) = (Looks.Grow(480), Looks.Grow(340)); else SizeToContent = SizeToContent.Height;

        var head = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = wish };
        var note = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Looks.Grow(110), Margin = _gap, Visibility = question.Note == null ? Visibility.Collapsed : Visibility.Visible,
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Ink = Palette.Warning, Text = question.Note ?? "" },
        };
        var view = new GridView();
        foreach (var (name, width) in new[] { ("Address", 90.0), ("Name", 230), ("What It Gets", 330) }) view.Columns.Add(new() { Header = name, Width = Looks.Grow(width), CellTemplate = Whole($"[{view.Columns.Count}]") });
        (List.View, List.ItemsSource, List.Margin) = (view, question.Parts.Select(p => new Pick(p, p.AddressText, p.Name, p.Text)).ToList(), _gap);
        ListLooks.FillLast(List, view);

        var label = new TextBlock { Text = "If not, why", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) };
        (_who.Margin, _reason.Margin) = (_gap, _gap);
        DockPanel.SetDock(label, Dock.Left);
        _reason.Children.Add(label);
        _reason.Children.Add(Why);

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 4, 0, 0) };
        foreach (var b in new[] { Allow, AllowAll, Forbid, Later }) { (b.MinWidth, b.Margin) = (90, new(8, 4, 0, 0)); buttons.Children.Add(b); }
        void Says(Button b, bool isYes, bool isForAll) => b.Click += (_, _) => { answer(isYes, isForAll, isYes ? "" : Why.Text.Trim()); Close(); };
        Says(Allow, true, false);
        Says(AllowAll, true, true);
        Says(Forbid, false, false);
        AllowAll.ToolTip = $"{question.By} does not ask before a download any more. The panel Session can change that again.";

        var all = new DockPanel { Margin = new(12) };
        foreach (var (e, dock) in new (UIElement, Dock)[] { (head, Dock.Top), (note, Dock.Top), (buttons, Dock.Bottom), (_reason, Dock.Bottom), (_who, Dock.Bottom) }) { DockPanel.SetDock(e, dock); all.Children.Add(e); }
        if (hasParts) all.Children.Add(List); else all.LastChildFill = false;
        Content = all;

        session.QuestionsChanged += Look;
        session.PeopleChanged += Look;
        session.Ended += Over;
        Closed += (_, _) => { session.QuestionsChanged -= Look; session.PeopleChanged -= Look; session.Ended -= Over; };
        Look();
        Loaded += (_, _) => { if (_reason.IsVisible) Why.Focus(); };
    }

    /// <summary>Nothing of a text is cut off here: it takes as many lines as it needs.</summary>
    private static DataTemplate Whole(string path)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(path));
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        return new() { VisualTree = text };
    }

    internal SessionQuestion Question { get; }
    internal ListView List { get; } = new() { SelectionMode = SelectionMode.Extended };
    /// <summary>Why not. The agent gets to read it.</summary>
    internal TextBox Why { get; } = new() { ToolTip = "The agent gets to read this" };
    // Neither Enter nor a letter says yes: nobody should load a device by a key that was meant for something else.
    internal Button Allow { get; } = new PushButton { Content = "Allow" };
    internal Button AllowAll { get; } = new PushButton { Content = "Allow All Downloads" };
    internal Button Forbid { get; } = new PushButton { Content = "Do _Not Allow" };
    internal Button Later { get; } = new PushButton { Content = "Decide Later", IsCancel = true, ToolTip = "The agent waits until then" };

    /// <summary>Somebody else may have answered, or the owner of the agent has come or left. Then others are asked.</summary>
    private void Look()
    {
        if (_session.Questions.All(q => q.Id != Question.Id)) { Close(); return; }
        var why = _session.WhyNotDecide(Question);
        (_who.Text, _who.Visibility) = (why ?? "", why == null ? Visibility.Collapsed : Visibility.Visible);
        foreach (var e in new UIElement[] { _reason, Allow, Forbid }) e.Visibility = why == null ? Visibility.Visible : Visibility.Collapsed;
        AllowAll.Visibility = why == null && MayAllowAll(_session, Question) ? Visibility.Visible : Visibility.Collapsed;
        Later.Content = why == null ? "Decide Later" : "Close";
    }

    private void Over(string why) => Close();

    /// <summary>That is more than one yes, so only the owner of the agent can give it.</summary>
    internal static bool MayAllowAll(SessionClient s, SessionQuestion q) => q.Deed == BusDeed.Load && q.Owner != null && s.Me?.Own == q.Owner;
}
