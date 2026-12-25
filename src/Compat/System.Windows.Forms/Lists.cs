using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Media;

namespace System.Windows.Forms;

using Color = System.Drawing.Color;
using Size = System.Drawing.Size;
using W = System.Windows.Controls;

public abstract class ListControl : Control
{
    private object? _source;
    private protected ListControl() { }
    internal override bool HearsRight => false;
    private protected abstract ItemList Own { get; }
    public string DisplayMember { get; set { field = value; Fill(); } } = "";
    public string ValueMember { get; set { field = value; if (DisplayMember == "") DisplayMember = value; } } = "";
    public bool FormattingEnabled { get; set; }
    public string FormatString { get; set; } = "";
    public abstract int SelectedIndex { get; set; }
    public object? DataSource
    {
        get => _source;
        set
        {
            if (_source is IBindingList was) was.ListChanged -= Again;
            _source = value;
            if (value is IBindingList b) b.ListChanged += Again;
            Fill();
            DataSourceChanged?.Invoke(this, EventArgs.Empty);
        }
    }
    private void Again(object? sender, ListChangedEventArgs e) => Fill();
    private void Fill()
    {
        var all = (_source as IListSource)?.GetList() ?? _source as IEnumerable;
        if (all == null) { Put(); return; }
        var at = SelectedIndex;
        Own.Take(all.Cast<object>());
        SelectedIndex = Math.Min(Math.Max(at, 0), Own.Count - 1);
    }
    internal static object? Member(object? of, string name) => of == null || name == "" ? of : TypeDescriptor.GetProperties(of)[name] is { } p ? p.GetValue(of) : of;
    public object? SelectedValue
    {
        get => SelectedIndex < 0 ? null : Member(Own[SelectedIndex], ValueMember);
        set => SelectedIndex = Own.Cast<object>().ToList().FindIndex(i => Equals(Member(i, ValueMember), value));
    }
    public string GetItemText(object? item) => Member(item, DisplayMember)?.ToString() ?? "";
    public event EventHandler? SelectedIndexChanged, SelectedValueChanged, DataSourceChanged;
    protected virtual void OnSelectedIndexChanged(EventArgs e) { SelectedIndexChanged?.Invoke(this, e); OnSelectedValueChanged(e); }
    protected virtual void OnSelectedValueChanged(EventArgs e) => SelectedValueChanged?.Invoke(this, e);
    public void BeginUpdate() { }
    public void EndUpdate() { }
    internal IEnumerable<string> Texts => Own.Cast<object>().Select(GetItemText);

    // Some draw the things in it themselves. In a terminal their texts are shown: a picture could not be read there.
    private protected static bool Draws(DrawMode mode) => mode != DrawMode.Normal && !Portable.Windows.Cells.On;
    private protected Color OwnFore => GivenFore is { IsEmpty: false } c ? c : System.Drawing.SystemColors.WindowText;
    private protected Color OwnBack => GivenBack is { IsEmpty: false } c ? c : System.Drawing.SystemColors.Window;
    private protected static int Measured(int index, int height, Action<MeasureItemEventArgs> ask)
    {
        using var on = new Bitmap(1, 1);
        using var g = Graphics.FromImage(on);
        var e = new MeasureItemEventArgs(g, index, height);
        ask(e);
        return e.ItemHeight;
    }
    internal override void Again() { if (HasFace) DrawnItem.Again(Face); }

    /// <summary>The things in a list. Each change is told to who shows them.</summary>
    public abstract class ItemList : IList
    {
        private readonly List<object> _all = [];
        internal Action Changed = () => { };
        internal bool IsSorted;
        internal Func<object, string> Text = o => o.ToString() ?? "";
        private void Say() { if (IsSorted) _all.Sort((a, b) => string.Compare(Text(a), Text(b), StringComparison.CurrentCulture)); Changed(); }
        internal void Take(IEnumerable<object> all) { _all.Clear(); _all.AddRange(all); Say(); }
        public int Count => _all.Count;
        public bool IsReadOnly => false;
        public virtual object this[int index] { get => _all[index]; set { _all[index] = value; Say(); } }
        public int Add(object item) { _all.Add(item); Say(); return _all.IndexOf(item); }
        public void AddRange(params object[] items) { _all.AddRange(items); Say(); }
        public void Insert(int index, object item) { _all.Insert(index, item); Say(); }
        public void Remove(object value) { if (_all.Remove(value)) Say(); }
        public void RemoveAt(int index) { _all.RemoveAt(index); Say(); }
        public virtual void Clear() { _all.Clear(); Say(); }
        public bool Contains(object value) => _all.Contains(value);
        public int IndexOf(object value) => _all.IndexOf(value);
        public void CopyTo(object[] destination, int arrayIndex) => _all.CopyTo(destination, arrayIndex);
        public IEnumerator GetEnumerator() => _all.GetEnumerator();
        bool IList.IsFixedSize => false;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        object? IList.this[int index] { get => this[index]; set => this[index] = value!; }
        int IList.Add(object? value) => Add(value!);
        bool IList.Contains(object? value) => value != null && Contains(value);
        int IList.IndexOf(object? value) => value == null ? -1 : IndexOf(value);
        void IList.Insert(int index, object? value) => Insert(index, value!);
        void IList.Remove(object? value) => Remove(value!);
        void ICollection.CopyTo(Array array, int index) => ((ICollection)_all).CopyTo(array, index);
    }
}

public class ListBox : ListControl, IDrawsItems
{
    private readonly SortedSet<int> _selected = [];
    private bool _putting;
    public ListBox() { Items = CreateItemCollection(); Items.Text = GetItemText; Items.Changed = () => { _selected.RemoveWhere(i => i >= Items.Count); Put(); }; }
    public virtual DrawMode DrawMode { get; set { field = value; Put(); } }
    public event DrawItemEventHandler? DrawItem;
    public event MeasureItemEventHandler? MeasureItem;
    protected virtual void OnDrawItem(DrawItemEventArgs e) => DrawItem?.Invoke(this, e);
    protected virtual void OnMeasureItem(MeasureItemEventArgs e) => MeasureItem?.Invoke(this, e);
    int IDrawsItems.HeightOf(int index) => DrawMode == DrawMode.OwnerDrawVariable ? Measured(index, ItemHeight, OnMeasureItem) : ItemHeight;
    void IDrawsItems.Draw(Graphics g, Rectangle bounds, int index, DrawItemState state) { if (index < Items.Count) OnDrawItem(new(g, Font, bounds, index, state & ~DrawItemState.ComboBoxEdit, OwnFore, OwnBack)); }
    protected override Size DefaultSize => new(120, 96);
    protected virtual ObjectCollection CreateItemCollection() => new(this);
    private protected override ItemList Own => Items;
    public ObjectCollection Items { get; }
    public bool Sorted { get => Items.IsSorted; set { Items.IsSorted = value; Items.Changed(); } }
    public int ItemHeight { get; set; } = 13;
    public bool IntegralHeight { get; set; } = true;
    public bool HorizontalScrollbar { get; set; }
    public BorderStyle BorderStyle { get; set; } = BorderStyle.Fixed3D;
    public virtual SelectionMode SelectionMode { get; set { field = value; Put(); } } = SelectionMode.One;
    public override int SelectedIndex { get => _selected.Count == 0 ? -1 : _selected.Min; set => Choose(value < 0 ? [] : [value]); }
    public object? SelectedItem { get => SelectedIndex < 0 ? null : Items[SelectedIndex]; set => SelectedIndex = value == null ? -1 : Items.IndexOf(value); }
    public SelectedIndexCollection SelectedIndices => field ??= new(this);
    public SelectedObjectCollection SelectedItems => field ??= new(this);
    public void SetSelected(int index, bool value) => Choose(value ? SelectionMode == SelectionMode.One ? [index] : [.. _selected, index] : [.. _selected.Where(i => i != index)]);
    public bool GetSelected(int index) => _selected.Contains(index);
    public void ClearSelected() => Choose([]);
    public int FindString(string s) => Texts.ToList().FindIndex(t => t.StartsWith(s, StringComparison.CurrentCultureIgnoreCase));
    public int FindStringExact(string s) => Texts.ToList().FindIndex(t => string.Equals(t, s, StringComparison.CurrentCultureIgnoreCase));
    private void Choose(ICollection<int> to)
    {
        if (_selected.SetEquals(to)) return;
        _selected.Clear();
        _selected.UnionWith(to);
        Put();
        OnSelectedIndexChanged(EventArgs.Empty);
    }

    internal override FrameworkElement Make()
    {
        var l = new W.ListBox();
        l.SelectionChanged += (_, _) => { if (!_putting) Choose([.. l.Items.Cast<W.ListBoxItem>().Select((c, i) => (c, i)).Where(p => p.c.IsSelected).Select(p => p.i)]); };
        return l;
    }
    internal virtual object Show(int index, string text) => Draws(DrawMode) ? new DrawnItem { DataContext = new ItemToDraw(this, index, text) } : text;
    internal override void Put()
    {
        base.Put();
        if (!HasFace || _putting) return;
        _putting = true;
        try
        {
            var l = (W.ListBox)Face.Inner!;
            l.SelectionMode = SelectionMode switch { SelectionMode.MultiSimple => W.SelectionMode.Multiple, SelectionMode.MultiExtended => W.SelectionMode.Extended, _ => W.SelectionMode.Single };
            var at = 0;
            foreach (var t in Texts)
            {
                if (at == l.Items.Count) l.Items.Add(new W.ListBoxItem { Padding = new(2, 0, 2, 0) });
                var c = (W.ListBoxItem)l.Items[at]!;
                if (c.Tag as string != t) (c.Tag, c.Content) = (t, Show(at, t));
                if (c.IsSelected != _selected.Contains(at)) c.IsSelected = !c.IsSelected;
                at++;
            }
            while (l.Items.Count > at) l.Items.RemoveAt(at);
        }
        finally { _putting = false; }
    }

    public class ObjectCollection(ListBox owner) : ItemList
    {
        private protected ListBox Owner => owner;
        public void AddRange(ObjectCollection value) => AddRange([.. value.Cast<object>()]);
    }
    public class SelectedIndexCollection(ListBox owner) : ChosenItems<int>(() => [.. owner._selected]), IList
    {
        public int this[int index] => Now[index];
        public void Add(int index) => owner.SetSelected(index, true);
        public void Remove(int index) => owner.SetSelected(index, false);
        public void Clear() => owner.ClearSelected();
        public bool Contains(int selectedIndex) => Has(selectedIndex);
        public int IndexOf(int selectedIndex) => At(selectedIndex);
    }
    public class SelectedObjectCollection(ListBox owner) : ChosenItems<object>(() => [.. owner._selected.Select(i => owner.Items[i])]), IList
    {
        public object this[int index] => Now[index];
        public void Add(object value) { if (owner.Items.IndexOf(value) is var i and >= 0) owner.SetSelected(i, true); }
        public void Remove(object? value) { if (value != null && owner.Items.IndexOf(value) is var i and >= 0) owner.SetSelected(i, false); }
        public void Clear() => owner.ClearSelected();
        public bool Contains(object? selectedObject) => Has(selectedObject);
        public int IndexOf(object? selectedObject) => At(selectedObject);
    }
}

public class CheckedListBox : ListBox
{
    private readonly HashSet<object> _checked = [];
    public bool CheckOnClick { get; set; }
    public new ObjectCollection Items => (ObjectCollection)base.Items;
    protected override ListBox.ObjectCollection CreateItemCollection() => new ObjectCollection(this);
    public event ItemCheckEventHandler? ItemCheck;
    protected virtual void OnItemCheck(ItemCheckEventArgs ice) => ItemCheck?.Invoke(this, ice);
    public bool GetItemChecked(int index) => _checked.Contains(Items[index]);
    public CheckState GetItemCheckState(int index) => GetItemChecked(index) ? CheckState.Checked : CheckState.Unchecked;
    public void SetItemCheckState(int index, CheckState value) => SetItemChecked(index, value != CheckState.Unchecked);
    public void SetItemChecked(int index, bool value)
    {
        if (GetItemChecked(index) != value)
        {
            var e = new ItemCheckEventArgs(index, value ? CheckState.Checked : CheckState.Unchecked, GetItemCheckState(index));
            OnItemCheck(e);
            if (e.NewValue != CheckState.Unchecked) _checked.Add(Items[index]); else _checked.Remove(Items[index]);
        }
        if (HasFace && ((W.ListBox)Face.Inner!).Items[index] is W.ListBoxItem { Content: W.CheckBox c }) c.IsChecked = GetItemChecked(index);
    }
    public CheckedItemCollection CheckedItems => field ??= new(this);
    public CheckedIndexCollection CheckedIndices => field ??= new(this);
    internal override object Show(int index, string text)
    {
        var c = new W.CheckBox { Content = text, IsChecked = GetItemChecked(index), Focusable = false };
        c.Click += (_, _) => SetItemChecked(((W.ListBox)Face.Inner!).Items.Cast<W.ListBoxItem>().ToList().FindIndex(i => i.Content == c), c.IsChecked == true);
        return c;
    }
    public new class ObjectCollection(CheckedListBox owner) : ListBox.ObjectCollection(owner)
    {
        public int Add(object item, bool isChecked) { var i = Add(item); ((CheckedListBox)Owner).SetItemChecked(i, isChecked); return i; }
        public int Add(object item, CheckState check) => Add(item, check != CheckState.Unchecked);
    }
    public class CheckedItemCollection : ChosenItems<object>, IList
    {
        internal CheckedItemCollection(CheckedListBox owner) : base(() => [.. owner.Items.Cast<object>().Where(owner._checked.Contains)]) { }
        public object? this[int index] => Now[index];
        public bool Contains(object? item) => Has(item);
        public int IndexOf(object? item) => At(item);
    }
    public class CheckedIndexCollection : ChosenItems<int>, IList
    {
        internal CheckedIndexCollection(CheckedListBox owner) : base(() => [.. Enumerable.Range(0, owner.Items.Count).Where(owner.GetItemChecked)]) { }
        public int this[int index] => Now[index];
        public bool Contains(int index) => Has(index);
        public int IndexOf(int index) => At(index);
    }
}

public class ComboBox : ListControl, IDrawsItems
{
    private int _selected = -1;
    private bool _putting;
    public ComboBox() { Items = new(); Items.Text = GetItemText; Items.Changed = () => { if (_selected >= Items.Count) _selected = -1; Put(); }; }
    protected override Size DefaultSize => new(121, 21);
    private protected override ItemList Own => Items;
    public ObjectCollection Items { get; }
    public bool Sorted { get => Items.IsSorted; set { Items.IsSorted = value; Items.Changed(); } }
    public ComboBoxStyle DropDownStyle { get; set { field = value; Put(); } } = ComboBoxStyle.DropDown;
    public FlatStyle FlatStyle { get; set; } = FlatStyle.Standard;
    public int MaxDropDownItems { get; set; } = 8;
    public int DropDownWidth { get; set; } = 121;
    public int DropDownHeight { get; set; } = 106;
    private int? _itemHeight;
    /// <summary>Who draws the things themselves has two dots more for each.</summary>
    public int ItemHeight { get => _itemHeight ?? (DrawMode == DrawMode.Normal ? 13 : 15); set { ArgumentOutOfRangeException.ThrowIfLessThan(value, 1); _itemHeight = value; Put(); } }
    public DrawMode DrawMode { get; set { field = value; Put(); } }
    public event DrawItemEventHandler? DrawItem;
    public event MeasureItemEventHandler? MeasureItem;
    protected virtual void OnDrawItem(DrawItemEventArgs e) => DrawItem?.Invoke(this, e);
    protected virtual void OnMeasureItem(MeasureItemEventArgs e) => MeasureItem?.Invoke(this, e);
    int IDrawsItems.HeightOf(int index) => DrawMode == DrawMode.OwnerDrawVariable ? Measured(index, ItemHeight, OnMeasureItem) : ItemHeight;
    void IDrawsItems.Draw(Graphics g, Rectangle bounds, int index, DrawItemState state) { if (index < Items.Count) OnDrawItem(new(g, Font, bounds, index, state, OwnFore, OwnBack)); }
    public int MaxLength { get; set; }
    public bool IntegralHeight { get; set; } = true;
    public bool DroppedDown { get => HasFace && ((W.ComboBox)Face.Inner!).IsDropDownOpen; set { if (HasFace) ((W.ComboBox)Face.Inner!).IsDropDownOpen = value; } }
    public override int SelectedIndex
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            if (value < -1 || value >= Items.Count) throw new ArgumentOutOfRangeException(nameof(value));
            _selected = value;
            base.Text = value < 0 ? "" : GetItemText(Items[value]);
            Put();
            OnSelectedIndexChanged(EventArgs.Empty);
        }
    }
    public object? SelectedItem { get => _selected < 0 ? null : Items[_selected]; set => SelectedIndex = value == null ? -1 : Items.IndexOf(value); }
    public override string Text
    {
        get => base.Text;
        set { var at = FindStringExact(value ?? ""); if (at >= 0) SelectedIndex = at; if (at >= 0 || DropDownStyle != ComboBoxStyle.DropDownList) base.Text = value ?? ""; }
    }
    public int FindString(string s) => Texts.ToList().FindIndex(t => t.StartsWith(s, StringComparison.CurrentCultureIgnoreCase));
    public int FindStringExact(string s) => Texts.ToList().FindIndex(t => string.Equals(t, s, StringComparison.CurrentCultureIgnoreCase));
    public void SelectAll() { }
    public event EventHandler? SelectionChangeCommitted, DropDown, DropDownClosed;
    protected virtual void OnSelectionChangeCommitted(EventArgs e) => SelectionChangeCommitted?.Invoke(this, e);
    protected virtual void OnDropDown(EventArgs e) => DropDown?.Invoke(this, e);
    protected virtual void OnDropDownClosed(EventArgs e) => DropDownClosed?.Invoke(this, e);

    internal override FrameworkElement Make()
    {
        var b = new W.ComboBox { IsEditable = DropDownStyle != ComboBoxStyle.DropDownList, VerticalContentAlignment = VerticalAlignment.Center };
        b.SelectionChanged += (_, _) => { if (_putting || b.SelectedIndex < 0 || b.SelectedIndex == _selected) return; SelectedIndex = b.SelectedIndex; OnSelectionChangeCommitted(EventArgs.Empty); };
        b.AddHandler(W.Primitives.TextBoxBase.TextChangedEvent, new W.TextChangedEventHandler((_, _) =>
        {
            if (_putting || !b.IsEditable || b.Text == Text) return;
            if (b.SelectedIndex < 0) _selected = -1;
            base.Text = b.Text;
        }));
        b.DropDownOpened += (_, _) => OnDropDown(EventArgs.Empty);
        b.DropDownClosed += (_, _) => OnDropDownClosed(EventArgs.Empty);
        return b;
    }
    internal override void Put()
    {
        base.Put();
        if (!HasFace || _putting) return;
        _putting = true;
        try
        {
            var (b, texts) = ((W.ComboBox)Face.Inner!, Texts.ToList());
            b.IsEditable = DropDownStyle != ComboBoxStyle.DropDownList;
            b.ItemTemplate = Draws(DrawMode) ? DrawnItem.Template : null;
            object[] all = Draws(DrawMode) ? [.. texts.Select((t, i) => new ItemToDraw(this, i, t))] : [.. texts];
            if (!b.Items.Cast<object>().SequenceEqual(all)) { b.Items.Clear(); foreach (var t in all) b.Items.Add(t); }
            if (b.SelectedIndex != _selected) b.SelectedIndex = _selected;
            if (b.IsEditable && b.Text != Text) b.Text = Text;
        }
        finally { _putting = false; }
    }
    public class ObjectCollection : ItemList { internal ObjectCollection() { } }
}

// Trees.

public class TreeNode
{
    internal TreeNodeCollection? In;
    internal W.TreeViewItem? Item;
    public TreeNode() => Nodes = new(this, null);
    public TreeNode(string? text) : this() => Text = text ?? "";
    public TreeNode(string? text, TreeNode[] children) : this(text) => Nodes.AddRange(children);
    public TreeNodeCollection Nodes { get; }
    public string Text { get; set { field = value ?? ""; Put(); } } = "";
    public string Name { get; set; } = "";
    public object? Tag { get; set; }
    public string ToolTipText { get; set { field = value; Put(); } } = "";
    public int ImageIndex { get; set { field = value; Put(); } } = -1;
    public int SelectedImageIndex { get; set { field = value; Put(); } } = -1;
    public string ImageKey { get; set { field = value ?? ""; Put(); } } = "";
    public string SelectedImageKey { get; set { field = value ?? ""; Put(); } } = "";
    /// <summary>One without a picture of its own has that of the tree.</summary>
    private ImageList.Picture? Picture => TreeView is not { ImageList: { } all } t ? null
        : IsSelected ? all.Find(SelectedImageIndex, SelectedImageKey) ?? all.Find(t.SelectedImageIndex, t.SelectedImageKey) ?? all.Find(t.ImageIndex, t.ImageKey)
        : all.Find(ImageIndex, ImageKey) ?? all.Find(t.ImageIndex, t.ImageKey);
    public Color ForeColor { get; set { field = value; Put(); } }
    public Color BackColor { get; set { field = value; Put(); } }
    public Font? NodeFont { get; set { field = value; Put(); } }
    public bool Checked { get; set { if (field == value) return; field = value; Put(); TreeView?.Check(this); } }
    public TreeNode? Parent => In?.Node;
    public TreeView? TreeView => In?.View ?? Parent?.TreeView;
    public int Index => In?.IndexOf(this) ?? 0;
    public int Level => Parent == null ? 0 : Parent.Level + 1;
    public string FullPath => Parent == null ? Text : Parent.FullPath + (TreeView?.PathSeparator ?? "\\") + Text;
    public TreeNode? NextNode => In != null && Index + 1 < In.Count ? In[Index + 1] : null;
    public TreeNode? PrevNode => Index > 0 ? In![Index - 1] : null;
    public TreeNode? FirstNode => Nodes.Count > 0 ? Nodes[0] : null;
    public TreeNode? LastNode => Nodes.Count > 0 ? Nodes[^1] : null;
    public bool IsExpanded { get; private set; }
    public bool IsSelected => TreeView?.SelectedNode == this;
    public void Expand() => Open(true);
    public void Collapse() => Open(false);
    public void Toggle() => Open(!IsExpanded);
    public void ExpandAll() { Expand(); foreach (TreeNode n in Nodes) n.ExpandAll(); }
    public void EnsureVisible() { for (var p = Parent; p != null; p = p.Parent) p.Expand(); Item?.BringIntoView(); }
    public void Remove() => In?.Remove(this);
    public object Clone() { var c = new TreeNode(Text) { Name = Name, Tag = Tag, Checked = Checked }; foreach (TreeNode n in Nodes) c.Nodes.Add((TreeNode)n.Clone()); return c; }
    public override string ToString() => "TreeNode: " + Text;

    private void Open(bool open)
    {
        if (IsExpanded == open) return;
        if (TreeView?.Opens(this, open) == false) { if (Item != null) Item.IsExpanded = IsExpanded; return; }
        IsExpanded = open;
        if (Item != null && Item.IsExpanded != open) Item.IsExpanded = open;
        TreeView?.Opened(this, open);
    }

    internal W.TreeViewItem Make()
    {
        if (Item != null) return Item;
        Item = new() { Tag = this, IsExpanded = IsExpanded };
        Item.Expanded += (_, e) => { if (e.OriginalSource == Item) Open(true); };
        Item.Collapsed += (_, e) => { if (e.OriginalSource == Item) Open(false); };
        Item.Selected += (_, e) => { if (e.OriginalSource == Item) TreeView?.Choose(this); };
        Put();
        foreach (TreeNode n in Nodes) Item.Items.Add(n.Make());
        return Item;
    }
    internal void Put()
    {
        if (Item == null) return;
        var text = Looks.With(Picture, Text);
        if (TreeView?.CheckBoxes == true)
        {
            var c = new W.CheckBox { Content = text, IsChecked = Checked, Focusable = false };
            c.Click += (_, _) => Checked = c.IsChecked == true;
            Item.Header = c;
        }
        else Item.Header = text;
        if (!ForeColor.IsEmpty) Item.Foreground = Looks.Of(ForeColor);
        if (!BackColor.IsEmpty) Item.Background = Looks.Of(BackColor);
        if (NodeFont != null) Looks.Put(Item, NodeFont);
        Item.ToolTip = ToolTipText == "" ? null : ToolTipText;
    }
}

public class TreeNodeCollection : IList
{
    private readonly List<TreeNode> _all = [];
    internal readonly TreeNode? Node;
    internal readonly TreeView? View;
    internal TreeNodeCollection(TreeNode? node, TreeView? view) => (Node, View) = (node, view);
    private W.ItemCollection? Shown => Node != null ? Node.Item?.Items : View is { HasFace: true } ? ((W.TreeView)View.Face.Inner!).Items : null;

    public int Count => _all.Count;
    public bool IsReadOnly => false;
    public virtual TreeNode this[int index] { get => _all[index]; set { RemoveAt(index); Insert(index, value); } }
    public virtual TreeNode? this[string? key] => _all.Find(n => string.Equals(n.Name, key, StringComparison.OrdinalIgnoreCase));
    public virtual TreeNode Add(string? text) { var n = new TreeNode(text); Add(n); return n; }
    public virtual TreeNode Add(string? key, string? text) { var n = new TreeNode(text) { Name = key ?? "" }; Add(n); return n; }
    public virtual TreeNode Add(string? key, string? text, int imageIndex) => Add(key, text, imageIndex, -1);
    public virtual TreeNode Add(string? key, string? text, string? imageKey) => Add(key, text, imageKey, null);
    public virtual TreeNode Add(string? key, string? text, int imageIndex, int selectedImageIndex) { var n = Add(key, text); (n.ImageIndex, n.SelectedImageIndex) = (imageIndex, selectedImageIndex); return n; }
    public virtual TreeNode Add(string? key, string? text, string? imageKey, string? selectedImageKey) { var n = Add(key, text); (n.ImageKey, n.SelectedImageKey) = (imageKey ?? "", selectedImageKey ?? ""); return n; }
    public virtual int Add(TreeNode node) { Insert(_all.Count, node); return _all.Count - 1; }
    public virtual void AddRange(params TreeNode[] nodes) { foreach (var n in nodes) Add(n); }
    public virtual TreeNode Insert(int index, string? text) { var n = new TreeNode(text); Insert(index, n); return n; }
    public virtual void Insert(int index, TreeNode node)
    {
        node.Remove();
        node.In = this;
        _all.Insert(index, node);
        Shown?.Insert(index, node.Make());
    }
    public void Remove(TreeNode node) { var i = _all.IndexOf(node); if (i >= 0) RemoveAt(i); }
    public virtual void RemoveAt(int index) { var n = _all[index]; _all.RemoveAt(index); Shown?.RemoveAt(index); n.In = null; n.Item = null; }
    public virtual void Clear() { while (_all.Count > 0) RemoveAt(_all.Count - 1); }
    public bool Contains(TreeNode node) => _all.Contains(node);
    public virtual bool ContainsKey(string? key) => this[key] != null;
    public int IndexOf(TreeNode node) => _all.IndexOf(node);
    public TreeNode[] Find(string key, bool searchAllChildren) => [.. _all.Where(n => string.Equals(n.Name, key, StringComparison.OrdinalIgnoreCase)), .. searchAllChildren ? _all.SelectMany(n => n.Nodes.Find(key, true)) : []];
    public IEnumerator GetEnumerator() => _all.GetEnumerator();
    public void CopyTo(Array dest, int index) => ((ICollection)_all).CopyTo(dest, index);
    bool IList.IsFixedSize => false;
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;
    object? IList.this[int index] { get => this[index]; set => this[index] = (TreeNode)value!; }
    int IList.Add(object? value) => Add((TreeNode)value!);
    bool IList.Contains(object? value) => value is TreeNode n && Contains(n);
    int IList.IndexOf(object? value) => value is TreeNode n ? IndexOf(n) : -1;
    void IList.Insert(int index, object? value) => Insert(index, (TreeNode)value!);
    void IList.Remove(object? value) { if (value is TreeNode n) Remove(n); }
}

public class TreeView : Control
{
    private TreeNode? _selected;
    public TreeView() => Nodes = new(null, this);
    protected override Size DefaultSize => new(121, 97);
    public TreeNodeCollection Nodes { get; }
    public string PathSeparator { get; set; } = "\\";
    public ImageList? ImageList { get; set { field = value; Put(); } }
    public int ImageIndex { get; set { field = value; Put(); } }
    public int SelectedImageIndex { get; set { field = value; Put(); } }
    public string ImageKey { get; set { field = value ?? ""; Put(); } } = "";
    public string SelectedImageKey { get; set { field = value ?? ""; Put(); } } = "";
    public bool CheckBoxes { get; set { field = value; Put(); } }
    public bool ShowLines { get; set; } = true;
    public bool ShowPlusMinus { get; set; } = true;
    public bool ShowRootLines { get; set; } = true;
    public bool ShowNodeToolTips { get; set; }
    public bool FullRowSelect { get; set; }
    public bool HideSelection { get; set; } = true;
    public bool HotTracking { get; set; }
    public bool LabelEdit { get; set; }
    public bool Scrollable { get; set; } = true;
    public int Indent { get; set; } = 19;
    public int ItemHeight { get; set; } = 16;
    public BorderStyle BorderStyle { get; set; } = BorderStyle.Fixed3D;
    public TreeNode? SelectedNode { get => _selected; set { if (value != null) value.EnsureVisible(); Choose(value); } }
    public event TreeViewEventHandler? AfterSelect, AfterExpand, AfterCollapse, AfterCheck;
    public event TreeViewCancelEventHandler? BeforeSelect, BeforeExpand, BeforeCollapse;
    protected virtual void OnAfterSelect(TreeViewEventArgs e) => AfterSelect?.Invoke(this, e);
    protected virtual void OnAfterExpand(TreeViewEventArgs e) => AfterExpand?.Invoke(this, e);
    protected virtual void OnAfterCollapse(TreeViewEventArgs e) => AfterCollapse?.Invoke(this, e);
    protected virtual void OnAfterCheck(TreeViewEventArgs e) => AfterCheck?.Invoke(this, e);
    protected virtual void OnBeforeSelect(TreeViewCancelEventArgs e) => BeforeSelect?.Invoke(this, e);
    protected virtual void OnBeforeExpand(TreeViewCancelEventArgs e) => BeforeExpand?.Invoke(this, e);
    protected virtual void OnBeforeCollapse(TreeViewCancelEventArgs e) => BeforeCollapse?.Invoke(this, e);
    public void ExpandAll() { foreach (TreeNode n in Nodes) n.ExpandAll(); }
    public void CollapseAll() { foreach (TreeNode n in Nodes) n.Collapse(); }
    public void BeginUpdate() { }
    public void EndUpdate() { }
    public int GetNodeCount(bool includeSubTrees) { static int All(TreeNodeCollection of) => of.Count + of.Cast<TreeNode>().Sum(n => All(n.Nodes)); return includeSubTrees ? All(Nodes) : Nodes.Count; }

    internal void Choose(TreeNode? to)
    {
        if (_selected == to) return;
        var e = new TreeViewCancelEventArgs(to, false, TreeViewAction.Unknown);
        OnBeforeSelect(e);
        if (e.Cancel) { if (to?.Item != null) to.Item.IsSelected = false; return; }
        var was = _selected;
        _selected = to;
        if (was?.Item != null) was.Item.IsSelected = false;
        if (to?.Item != null) to.Item.IsSelected = true;
        if (ImageList != null) { was?.Put(); to?.Put(); }
        OnAfterSelect(new(to, TreeViewAction.Unknown));
    }
    internal bool Opens(TreeNode n, bool open) { var e = new TreeViewCancelEventArgs(n, false, open ? TreeViewAction.Expand : TreeViewAction.Collapse); if (open) OnBeforeExpand(e); else OnBeforeCollapse(e); return !e.Cancel; }
    internal void Opened(TreeNode n, bool open) { if (open) OnAfterExpand(new(n, TreeViewAction.Expand)); else OnAfterCollapse(new(n, TreeViewAction.Collapse)); }
    internal void Check(TreeNode n) => OnAfterCheck(new(n, TreeViewAction.Unknown));

    internal override FrameworkElement Make()
    {
        var t = new W.TreeView();
        foreach (TreeNode n in Nodes) t.Items.Add(n.Make());
        if (_selected?.Item != null) _selected.Item.IsSelected = true;
        return t;
    }
    internal override void Put() { base.Put(); static void All(TreeNodeCollection of) { foreach (TreeNode n in of) { n.Put(); All(n.Nodes); } } if (HasFace) All(Nodes); }
}

// Rows with columns.

public class ColumnHeader
{
    internal ListView? Of;
    public ColumnHeader() { }
    public string Text { get; set { field = value ?? ""; Of?.Put(); } } = "ColumnHeader";
    public string Name { get; set; } = "";
    public object? Tag { get; set; }
    public int Width { get; set { field = value; Of?.Put(); } } = 60;
    public HorizontalAlignment TextAlign { get; set; }
    public int Index => Of?.Columns.IndexOf(this) ?? -1;
}

public class ListViewItem
{
    internal ListView? Of;
    public ListViewItem() : this("") { }
    public ListViewItem(string? text) : this([text ?? ""]) { }
    public ListViewItem(string?[] items) { SubItems = new(this); foreach (var i in items) SubItems.Add(i); }
    public string Text { get => SubItems[0].Text; set => SubItems[0].Text = value; }
    public ListViewItem(string? text, int imageIndex) : this(text) => ImageIndex = imageIndex;
    public ListViewItem(string? text, string? imageKey) : this(text) => ImageKey = imageKey ?? "";
    public string Name { get; set; } = "";
    public object? Tag { get; set; }
    public int ImageIndex { get; set { field = value; Of?.Put(); } } = -1;
    public string ImageKey { get; set { field = value ?? ""; Of?.Put(); } } = "";
    public Color ForeColor { get; set { field = value; Of?.Put(); } }
    public Color BackColor { get; set { field = value; Of?.Put(); } }
    public Font? Font { get; set { field = value; Of?.Put(); } }
    public string ToolTipText { get; set { field = value ?? ""; Of?.Put(); } } = "";
    public bool Checked { get; set { if (field == value) return; field = value; Of?.Put(); } }
    public bool Selected { get => Of?.IsSelected(this) == true; set => Of?.Choose(this, value); }
    public int Index => Of?.Items.IndexOf(this) ?? -1;
    public ListView? ListView => Of;
    public ListViewSubItemCollection SubItems { get; }
    public void Remove() => Of?.Items.Remove(this);
    public void EnsureVisible() => Of?.EnsureVisible(Index);

    public class ListViewSubItem
    {
        internal ListViewItem? In;
        public ListViewSubItem() { }
        public ListViewSubItem(ListViewItem? owner, string? text) => (In, Text) = (owner, text ?? "");
        public string Text { get; set { field = value ?? ""; In?.Of?.Put(); } } = "";
        public string Name { get; set; } = "";
        public object? Tag { get; set; }
    }
    public class ListViewSubItemCollection(ListViewItem owner) : ShownItems<ListViewSubItem>, IList
    {
        public ListViewSubItem this[int index] { get => All[index]; set => Change(index, value); }
        public virtual ListViewSubItem? this[string key] => All.Find(s => string.Equals(s.Name, key, StringComparison.OrdinalIgnoreCase));
        public ListViewSubItem Add(ListViewSubItem item) { Put(Count, item); return item; }
        public ListViewSubItem Add(string? text) => Add(new ListViewSubItem(owner, text));
        public void AddRange(params ListViewSubItem[] items) { foreach (var i in items) Add(i); }
        public void AddRange(params string[] items) { foreach (var i in items) Add(i); }
        public void Insert(int index, ListViewSubItem item) => Put(index, item);
        public void Remove(ListViewSubItem? item) { if (item != null) TakeOut(item); }
        public bool Contains(ListViewSubItem? subItem) => subItem != null && All.Contains(subItem);
        public int IndexOf(ListViewSubItem? subItem) => subItem == null ? -1 : All.IndexOf(subItem);
        private protected override void Comes(ListViewSubItem item) => item.In = owner;
        private protected override void Changed() => owner.Of?.Put();
    }
}

public class ListView : Control
{
    private readonly HashSet<ListViewItem> _selected = [];
    private bool _putting;
    public ListView() { Columns = new(this); Items = new(this); }
    protected override Size DefaultSize => new(121, 97);
    public ColumnHeaderCollection Columns { get; }
    public ListViewItemCollection Items { get; }
    public View View { get; set { field = value; Put(); } }
    public bool FullRowSelect { get; set; }
    public bool GridLines { get; set; }
    public bool MultiSelect { get; set { field = value; Put(); } } = true;
    public bool CheckBoxes { get; set; }
    public bool HideSelection { get; set; } = true;
    public bool LabelEdit { get; set; }
    public SortOrder Sorting { get; set; }
    public ColumnHeaderStyle HeaderStyle { get; set; } = ColumnHeaderStyle.Clickable;
    public bool UseCompatibleStateImageBehavior { get; set; } = true;
    public ImageList? SmallImageList { get; set { field = value; Put(); } }
    public ImageList? LargeImageList { get; set { field = value; Put(); } }
    public SelectedListViewItemCollection SelectedItems => field ??= new(this);
    public SelectedIndexCollection SelectedIndices => field ??= new(this);
    public CheckedListViewItemCollection CheckedItems => field ??= new(this);
    public CheckedIndexCollection CheckedIndices => field ??= new(this);
    public event EventHandler? SelectedIndexChanged, ItemActivate;
    protected virtual void OnSelectedIndexChanged(EventArgs e) => SelectedIndexChanged?.Invoke(this, e);
    protected virtual void OnItemActivate(EventArgs e) => ItemActivate?.Invoke(this, e);
    protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); if (_selected.Count > 0) OnItemActivate(e); }
    public void BeginUpdate() { }
    public void EndUpdate() { }
    public void Clear() { Items.Clear(); Columns.Clear(); }
    public void EnsureVisible(int index) { if (HasFace && index >= 0) ((W.ListView)Face.Inner!).ScrollIntoView(((W.ListView)Face.Inner!).Items[index]!); }
    internal bool IsSelected(ListViewItem i) => _selected.Contains(i);
    internal void Choose(ListViewItem i, bool on) { if (on && !MultiSelect) _selected.Clear(); if (!(on ? _selected.Add(i) : _selected.Remove(i))) return; Put(); OnSelectedIndexChanged(EventArgs.Empty); }

    internal override FrameworkElement Make()
    {
        var l = new W.ListView();
        l.SelectionChanged += (_, _) =>
        {
            if (_putting) return;
            _selected.Clear();
            _selected.UnionWith(l.Items.Cast<W.ListViewItem>().Where(i => i.IsSelected).Select(i => (ListViewItem)i.Tag!));
            OnSelectedIndexChanged(EventArgs.Empty);
        };
        return l;
    }
    internal override void Put()
    {
        base.Put();
        if (!HasFace || _putting) return;
        _putting = true;
        try
        {
            var l = (W.ListView)Face.Inner!;
            l.SelectionMode = MultiSelect ? W.SelectionMode.Extended : W.SelectionMode.Single;
            if (View == View.Details)
            {
                var g = l.View as W.GridView ?? new W.GridView();
                while (g.Columns.Count > Columns.Count) g.Columns.RemoveAt(g.Columns.Count - 1);
                // The first one may have a picture in it.
                while (g.Columns.Count < Columns.Count) g.Columns.Add(g.Columns.Count == 0 ? new() { CellTemplate = InCell } : new() { DisplayMemberBinding = new System.Windows.Data.Binding($"[{g.Columns.Count}]") });
                for (var i = 0; i < Columns.Count; i++) (g.Columns[i].Header, g.Columns[i].Width) = (Columns[i].Text, Columns[i].Width < 0 ? double.NaN : Columns[i].Width);
                l.View = g;
            }
            else l.View = null;
            while (l.Items.Count > Items.Count) l.Items.RemoveAt(l.Items.Count - 1);
            while (l.Items.Count < Items.Count) l.Items.Add(new W.ListViewItem());
            for (var i = 0; i < Items.Count; i++)
            {
                var (c, of) = ((W.ListViewItem)l.Items[i]!, Items[i]);
                var pictures = View is View.LargeIcon or View.Tile ? LargeImageList ?? SmallImageList : SmallImageList ?? LargeImageList;
                var first = Looks.With(pictures?.Find(of.ImageIndex, of.ImageKey), of.Text);
                c.Tag = of;
                c.Content = View == View.Details ? Enumerable.Range(0, Math.Max(Columns.Count, of.SubItems.Count)).Select(n => n == 0 ? first : n < of.SubItems.Count ? of.SubItems[n].Text : "").ToArray() : first;
                c.IsSelected = _selected.Contains(of);
                c.ToolTip = of.ToolTipText == "" ? null : of.ToolTipText;
                if (!of.ForeColor.IsEmpty) c.Foreground = Looks.Of(of.ForeColor);
                if (!of.BackColor.IsEmpty) c.Background = Looks.Of(of.BackColor);
                if (of.Font != null) Looks.Put(c, of.Font);
            }
        }
        finally { _putting = false; }
    }
    /// <summary>Shows the first thing of a row, be it a text or a text with a picture.</summary>
    private static DataTemplate InCell
    {
        get
        {
            var shown = new FrameworkElementFactory(typeof(W.ContentPresenter));
            shown.SetBinding(W.ContentPresenter.ContentProperty, new System.Windows.Data.Binding("[0]"));
            return new() { VisualTree = shown };
        }
    }

    public class ColumnHeaderCollection(ListView owner) : ShownItems<ColumnHeader>, IList
    {
        public virtual ColumnHeader this[int index] => All[index];
        public virtual ColumnHeader? this[string? key] => All.Find(c => string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase));
        public virtual int Add(ColumnHeader value) { Put(Count, value); return Count - 1; }
        public virtual ColumnHeader Add(string? text) => Add(text, 60, HorizontalAlignment.Left);
        public virtual ColumnHeader Add(string? text, int width) => Add(text, width, HorizontalAlignment.Left);
        public virtual ColumnHeader Add(string? text, int width, HorizontalAlignment textAlign) { var c = new ColumnHeader { Text = text ?? "", Width = width, TextAlign = textAlign }; Add(c); return c; }
        public virtual ColumnHeader Add(string? key, string? text) => Add(key, text, 60);
        public virtual ColumnHeader Add(string? key, string? text, int width) { var c = new ColumnHeader { Name = key ?? "", Text = text ?? "", Width = width }; Add(c); return c; }
        public virtual void AddRange(params ColumnHeader[] values) { foreach (var v in values) Add(v); }
        public void Insert(int index, ColumnHeader value) => Put(index, value);
        public void Insert(int index, string? text) => Insert(index, new ColumnHeader { Text = text ?? "" });
        public virtual void Remove(ColumnHeader column) => TakeOut(column);
        public bool Contains(ColumnHeader? value) => value != null && All.Contains(value);
        public virtual bool ContainsKey(string? key) => this[key] != null;
        public int IndexOf(ColumnHeader? value) => value == null ? -1 : All.IndexOf(value);
        private protected override void Comes(ColumnHeader item) => item.Of = owner;
        private protected override void Goes(ColumnHeader item) => item.Of = null;
        private protected override void Changed() => owner.Put();
    }
    public class ListViewItemCollection(ListView owner) : ShownItems<ListViewItem>, IList
    {
        public virtual ListViewItem this[int index] { get => All[index]; set => Change(index, value); }
        public virtual ListViewItem? this[string key] => All.Find(i => string.Equals(i.Name, key, StringComparison.OrdinalIgnoreCase));
        public virtual ListViewItem Add(ListViewItem value) => Insert(Count, value);
        public virtual ListViewItem Add(string? text) => Add(new ListViewItem(text));
        public virtual ListViewItem Add(string? text, int imageIndex) => Add(new ListViewItem(text, imageIndex));
        public virtual ListViewItem Add(string? text, string? imageKey) => Add(new ListViewItem(text, imageKey));
        public virtual ListViewItem Add(string? key, string? text, int imageIndex) => Add(new ListViewItem(text, imageIndex) { Name = key ?? "" });
        public void AddRange(params ListViewItem[] items) { foreach (var i in items) Add(i); }
        public void AddRange(ListViewItemCollection items) { foreach (var i in items.All.ToArray()) Add(i); }
        public ListViewItem Insert(int index, ListViewItem item) { Put(index, item); return item; }
        public ListViewItem Insert(int index, string? text) => Insert(index, new ListViewItem(text));
        public virtual void Remove(ListViewItem item) => TakeOut(item);
        public virtual void RemoveByKey(string key) { if (this[key] is { } i) Remove(i); }
        public bool Contains(ListViewItem item) => All.Contains(item);
        public virtual bool ContainsKey(string? key) => key != null && this[key] != null;
        public int IndexOf(ListViewItem item) => All.IndexOf(item);
        public ListViewItem[] Find(string key, bool searchAllSubItems) => [.. All.Where(i => string.Equals(i.Name, key, StringComparison.OrdinalIgnoreCase) || searchAllSubItems && i.SubItems[key] != null)];
        internal IEnumerable<ListViewItem> Where(Func<ListViewItem, bool> which) => All.Where(which);
        private protected override void Comes(ListViewItem item)
        {
            if (item.Of != null) throw new ArgumentException($"Cannot add or insert the item '{item.Text}' in more than one place. You must first remove it from its current location or clone it.", nameof(item));
            item.Of = owner;
        }
        private protected override void Goes(ListViewItem item) { owner._selected.Remove(item); item.Of = null; }
        private protected override void Changed() => owner.Put();
    }

    public class SelectedListViewItemCollection(ListView owner) : ChosenItems<ListViewItem>(() => [.. owner.Items.Where(owner._selected.Contains)]), IList
    {
        public ListViewItem this[int index] => Now[index];
        public void Clear() { foreach (var i in Now) owner.Choose(i, false); }
        public bool Contains(ListViewItem? item) => Has(item);
        public int IndexOf(ListViewItem? item) => At(item);
    }
    public class SelectedIndexCollection(ListView owner) : ChosenItems<int>(() => [.. owner.Items.Where(owner._selected.Contains).Select(i => i.Index)]), IList
    {
        public int this[int index] => Now[index];
        public int Add(int itemIndex) { owner.Items[itemIndex].Selected = true; return Count; }
        public void Remove(int itemIndex) => owner.Items[itemIndex].Selected = false;
        public void Clear() => owner.SelectedItems.Clear();
        public bool Contains(int selectedIndex) => Has(selectedIndex);
        public int IndexOf(int selectedIndex) => At(selectedIndex);
    }
    public class CheckedListViewItemCollection(ListView owner) : ChosenItems<ListViewItem>(() => [.. owner.Items.Where(i => i.Checked)]), IList
    {
        public ListViewItem this[int index] => Now[index];
        public bool Contains(ListViewItem? item) => Has(item);
        public int IndexOf(ListViewItem? item) => At(item);
    }
    public class CheckedIndexCollection(ListView owner) : ChosenItems<int>(() => [.. owner.Items.Where(i => i.Checked).Select(i => i.Index)]), IList
    {
        public int this[int index] => Now[index];
        public bool Contains(int checkedIndex) => Has(checkedIndex);
        public int IndexOf(int checkedIndex) => At(checkedIndex);
    }
}
