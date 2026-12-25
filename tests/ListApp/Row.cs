using System.ComponentModel;
using Knx.Ets.Sdk.Project;

namespace ListApp;

/// <summary>A group address of the project, and what was heard from the bus for it.</summary>
public sealed class Row(GroupAddress group) : INotifyPropertyChanged
{
    private string _value = "";

    internal GroupAddress Group => group;
    public string Address => group.AddressString;
    public string Name { get => group.Name; set { group.Name = value; Changed(nameof(Name)); } }
    public string Value { get => _value; internal set { _value = value; Changed(nameof(Value)); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string property) => PropertyChanged?.Invoke(this, new(property));
}
