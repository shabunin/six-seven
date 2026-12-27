using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.Project;

namespace Knx.Ets.Sdk;

public abstract partial class DomObject
{
    internal XElement Xml { get; set; } = null!;
    internal Model Model { get; set; } = null!;
    /// <summary>What it belongs to, where the element does not tell.</summary>
    internal DomObject? Owner { get; set; }
    /// <summary>Where the values come from that it does not have itself.</summary>
    internal virtual DomObject? Defaults => null;

    public string Id => (string?)Xml.Attribute("Id") ?? MadeId;
    /// <summary>For what the file tells by its place only, though apps sort it by its identifier.</summary>
    internal virtual string MadeId => "";
    public Root Root => Model.Root;
    public override string ToString() => new[] { "Name", "Text" }.Select(n => Read(n)).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? Id;

    // ------------------------------------------------------------ values

    /// <summary>An attribute of the element, or of another one: ../Memory/Offset.</summary>
    internal static string? Read(XElement? e, string path)
    {
        var steps = path.Split('/');
        for (var i = 0; i < steps.Length - 1 && e != null; i++)
            e = steps[i] == ".." ? e.Parent : e.Elements().FirstOrDefault(c => c.Name.LocalName == steps[i]);
        return (string?)e?.Attribute(steps[^1]);
    }

    /// <summary>An attribute as the file has it. Texts of products are in the language of the user.</summary>
    internal string? Read(string path) => path is "Text" or "FunctionText" or "VisibleDescription" or "Name" or "SuffixText" ? Model.File.Text(Xml, path) : Read(Xml, path);

    internal T Get<T>(string path, T absent = default!)
    {
        for (var d = this; d != null; d = d.Defaults) if (d.Read(path) is { } text) return XmlValue.Parse(text, absent);
        return absent is null && typeof(T) == typeof(string) ? (T)(object)"" : absent;
    }

    internal void Set(string path, object? value) => Model.Edit(GetType().Name + "." + path, () =>
    {
        Attach();
        var slash = path.LastIndexOf('/');
        var e = slash < 0 ? Xml : Model.Container(Xml, path[..slash]);
        var name = path[(slash + 1)..];
        var text = XmlValue.Format(value, name);
        if ((string?)e.Attribute(name) == text) return;
        e.SetAttributeValue(name, text);
        Touched(name);
    });

    /// <summary>A device has to be loaded anew after some changes.</summary>
    internal virtual void Touched(string attribute) { }

    /// <summary>Gives the element its place in the file, when it was only thought of before.</summary>
    internal virtual void Attach() { }

    internal T Ref<T>(string path) where T : DomObject
    {
        for (var d = this; d != null; d = d.Defaults) if (d.Read(path) is { } id) return (T)Model.Find(id)!;
        return null!;
    }

    internal void SetRef(string path, DomObject? value) => Set(path, value?.Id);

    internal void Edit(string description, Action work) => Model.Edit(description, work);
    internal T Edit<T>(string description, Func<T> work) => Model.Edit(description, work);

    // ------------------------------------------------------------ the place in the tree

    internal T Up<T>() where T : class
    {
        if (Owner != null) return Owner as T ?? Owner.Up<T>();
        if (typeof(T) == typeof(Root)) return (T)(object)Root;
        // The segment of a line of an older file is the line itself.
        for (var e = XmlNames.TypeOf(Xml) == GetType() ? Xml.Parent : Xml; e != null; e = e.Parent)
            if (XmlNames.TypeOf(e) is { } t && typeof(T).IsAssignableFrom(t)) return (T)(object)Model.Wrap(e)!;
        return null!;
    }

    internal T Within<T>() where T : DomCollectionBase
    {
        // Where the kind of the collection is not told, it is one of things like this.
        var things = typeof(IEnumerable<>).MakeGenericType(GetType());
        bool Fits(Type t) => typeof(T).IsAssignableFrom(t) && (t == typeof(T) || things.IsAssignableFrom(t));
        for (var owner = Up<DomObject>(); owner != null; owner = owner.Up<DomObject>())
        {
            if (XmlNames.PlaceOf(owner.GetType(), Fits) is { } place) return (T)owner.Items(place.Collection, place.Path);
            if (owner.GetType().GetProperties().FirstOrDefault(p => Fits(p.PropertyType) && p.GetIndexParameters().Length == 0 && !p.Name.StartsWith("Parent", StringComparison.Ordinal)) is { } property) return (T)property.GetValue(owner)!;
        }
        return null!;
    }

    /// <summary>The element of the installation that this is a part of.</summary>
    internal XElement InstallationXml => Xml.AncestorsAndSelf().FirstOrDefault(e => e.Name.LocalName == "Installation") ?? (Owner ?? Model.Project.DefaultInstallation).InstallationXml;

    // ------------------------------------------------------------ collections

    private Dictionary<(Type, string), DomCollectionBase>? _collections;

    internal T Items<T>(string path) where T : DomCollectionBase => (T)Items(typeof(T), path);

    private DomCollectionBase Items(Type type, string path)
    {
        var made = Make(type, path, () => XmlNames.Select(Xml, path).Select(e => Model.Wrap(e)!));
        made.Path = path;
        return made;
    }

    internal T Make<T>(string key, Func<IEnumerable<DomObject>> source) where T : DomCollectionBase => (T)Make(typeof(T), key, source);

    private DomCollectionBase Make(Type type, string key, Func<IEnumerable<DomObject>> source)
    {
        lock (this)
        {
            _collections ??= [];
            if (_collections.TryGetValue((type, key), out var known)) return known;
            var made = (DomCollectionBase)Model.Create(type, Xml, this);
            made.Source = source;
            _collections[(type, key)] = made;
            return made;
        }
    }

    // ------------------------------------------------------------ notifications

    internal void Raise(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    internal void RaiseFor(string attribute)
    {
        foreach (var p in XmlNames.PropertiesOf(GetType(), attribute)) Raise(p);
        foreach (var p in Dependents(attribute)) Raise(p);
    }

    /// <summary>Further properties that change with an attribute.</summary>
    internal virtual IEnumerable<string> Dependents(string attribute) => [];

    /// <summary>What an indexer of a collection compares with.</summary>
    internal virtual string? Key(string name) => Read(name switch
    {
        "version" => "MaskVersion",
        "applicationProgramChannelId" => "RefId",
        "datapointRoleId" => "Role",
        _ => char.ToUpperInvariant(name[0]) + name[1..],
    });
}

public abstract partial class DomCollectionBase
{
    internal Func<IEnumerable<DomObject>> Source { get; set; } = () => [];
    /// <summary>Where its elements are, when it stands for some place in the file.</summary>
    internal string? Path { get; set; }

    private List<DomObject>? _items, _seen;
    private int _version;
    private NotifyCollectionChangedEventHandler? _changed;

    internal List<DomObject> List
    {
        get
        {
            lock (Model.CollectionGate)
            {
                // What belongs to KNX itself stays as it is, but an import brings products.
                if (_items == null || _version != Model.Version && (Model.IsLive(Xml) || Owner is Knx.Ets.Sdk.Root or Product.Manufacturer)) (_version, _items) = (Model.Version, Source().ToList());
                return _items;
            }
        }
    }

    public int Count => List.Count;
    public IEnumerator<DomObject> GetEnumerator() => List.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => List.GetEnumerator();
    public override string ToString() => $"{GetType().Name} ({Count})";

    internal IEnumerator<T> Each<T>() => List.Cast<T>().GetEnumerator();
    internal T At<T>(int index) => List is var list && index >= 0 && index < list.Count ? (T)(object)list[index]
        : throw new ArgumentOutOfRangeException(nameof(index), index, $"Index out of range. Number of {typeof(T).Name} objects: {list.Count}.");
    internal IEnumerable<T> Of<T>() => List.OfType<T>();

    /// <summary>What an indexer finds by a name or a number: the first that has it.</summary>
    internal T Keyed<T>(string key, object value) where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = XmlValue.Format(value);
        return List.Find(d => d.Key(key) == text) as T
            ?? (IsLenient ? null! : throw new ArgumentOutOfRangeException(key, value, $"{typeof(T).Name} with this {key} is not in the collection."));
    }

    /// <summary>The few collections that answer with nothing instead of an error.</summary>
    private bool IsLenient => this is Project.ParameterInstanceRefCollection or Project.RefParameterInstanceRefCollection or Product.ProductAttributeCollection
        or Usage.UsageCollection or Usage.UsageChannelCollection or Usage.UsageComObjectReferenceCollection;

    /// <summary>A name that nothing in the collection has yet: the numbers follow the name.</summary>
    internal string Unique(string name, bool numbered = false)
    {
        var all = List.Select(d => d.Read("Name")).ToHashSet();
        if (!numbered && !all.Contains(name)) return name;
        for (var i = 1; ; i++) if (!all.Contains($"{name} {i}")) return $"{name} {i}";
    }

    /// <summary>The name of a copy: Kitchen - copy (2).</summary>
    internal string UniqueCopy(string name)
    {
        var all = List.Select(d => d.Read("Name")).ToHashSet();
        if (!all.Contains(name += " - copy")) return name;
        for (var i = 2; ; i++) if (!all.Contains($"{name} ({i})")) return $"{name} ({i})";
    }

    internal void Remove(DomObject? item) => Remove([item ?? throw new ArgumentNullException(nameof(item))]);
    internal void Remove(IEnumerable<DomObject> items) { Edit(GetType().Name + ".Delete", () => Model.Remove(items.Select(i => i.Xml).ToList())); Model.Renew(); }

    /// <summary>The element that holds the elements of the collection.</summary>
    internal XElement Container()
    {
        // A path may name the places of several versions; a project keeps to the one that it has.
        var paths = (Path ?? "").Split('|').Select(p => p.LastIndexOf('/') is var i and >= 0 ? p[..i] : "").ToList();
        var path = paths.Find(p => p.Length == 0 || XmlNames.Select(Xml, p).Any()) ?? paths[0];
        return Model.Container(Xml, path);
    }

    /// <summary>The name of the elements of the collection.</summary>
    internal string ElementName
    {
        get
        {
            var names = Path!.Split('|').Select(p => p[(p.LastIndexOf('/') + 1)..]).Distinct().ToList();
            return names.Find(n => Container().Elements().Any(e => e.Name.LocalName == n)) ?? names[0];
        }
    }

    internal T Append<T>(XElement e) where T : DomObject
    {
        Model.File.Place(Container(), e);
        return Model.Wrap<T>(e);
    }

    // ------------------------------------------------------------ changes

    internal event NotifyCollectionChangedEventHandler? Differs
    {
        add
        {
            if (_changed == null && value != null) { _seen = List; Model.Watch(this, true); }
            _changed += value;
        }
        remove
        {
            _changed -= value;
            if (_changed == null) Model.Watch(this, false);
        }
    }

    internal void Compare()
    {
        List<DomObject> old = _seen!, now = List;
        if (old.SequenceEqual(now)) return;
        _seen = now;
        var i = 0;
        while (i < old.Count && i < now.Count && old[i] == now[i]) i++;
        var e = new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset);
        if (now.Count == old.Count + 1 && now.Skip(i + 1).SequenceEqual(old.Skip(i))) e = new(NotifyCollectionChangedAction.Add, now[i], i);
        else if (now.Count == old.Count - 1 && old.Skip(i + 1).SequenceEqual(now.Skip(i))) e = new(NotifyCollectionChangedAction.Remove, old[i], i);
        _changed?.Invoke(this, e);
        Raise(nameof(Count));
    }
}

public abstract partial class DomCollection
{
    public event NotifyCollectionChangedEventHandler? CollectionChanged { add => Differs += value; remove => Differs -= value; }
}

public abstract partial class RefCollection
{
    public event NotifyCollectionChangedEventHandler? CollectionChanged { add => Differs += value; remove => Differs -= value; }
}

public abstract partial class ProjectRelatedObject
{
    public Project.Project ParentProject => Model.Project;
    // Rules for projects that several people work on at once; nothing is locked here.
    public SplitAndMergeEditRuleResults? SplitAndMergeDeleteRuleResult => null;
    public SplitAndMergeEditRuleResults? SplitAndMergeEditRuleResult => null;
}

public abstract partial class ProjectRelatedObjectWithPuid
{
    public virtual int Puid => Get<int>("Puid");
}
