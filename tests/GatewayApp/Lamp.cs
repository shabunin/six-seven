using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GatewayApp;

/// <summary>A lamp that the gateway has found on its line.</summary>
public sealed class Lamp : INotifyPropertyChanged
{
    private string _name = "";
    private int _group;

    /// <summary>0 to 63.</summary>
    public required int Number { get; init; }
    public required string Kind { get; init; }
    public string Name { get => _name; set { _name = value; Changed(); } }
    /// <summary>1 to 4, or 0 for none.</summary>
    public int Group { get => _group; set { _group = value; Changed(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string property = "") => PropertyChanged?.Invoke(this, new(property));
    public override string ToString() => $"{Number}  {Name}";
}
