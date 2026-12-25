using System.Collections.Generic;
using System.ComponentModel;

namespace Toolkits
{
    public enum Kind { Area, Line, Device }

    public class Thing
    {
        [Category("Names"), Description("What it is called")] public string Name { get; set; } = "Actuator";
        [Category("Numbers")] public int Channels { get; set; } = 8;
        [Category("Numbers")] public double Current { get; set; } = 2.5;
        [Category("Names"), DisplayName("Kind of thing")] public Kind Kind { get; set; } = Kind.Device;
        [Category("Names")] public bool IsSecure { get; set; } = true;
    }

    public class Model : INotifyPropertyChanged
    {
        private int _count = 3;
        private bool _busy;
        public int Count { get => _count; set { _count = value; Tell(nameof(Count)); } }
        public bool IsBusy { get => _busy; set { _busy = value; Tell(nameof(IsBusy)); } }
        public List<string> Names { get; } = new List<string> { "Area", "Line", "Device" };
        public Thing Thing { get; } = new Thing();
        public event PropertyChangedEventHandler PropertyChanged;
        private void Tell(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
