using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Threading;

namespace Gallery;

public abstract class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Tell([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new(name));
    protected void Set<T>(ref T field, T value, [CallerMemberName] string name = "") { field = value; Tell(name); }
}

public record Area(string Address, string Name, params Area[] Lines);
public record Telegram(string Time, string Source, string Destination, string Service, string Data);

public class Device(string address, string name, string room) : Notifier
{
    private string _name = name;
    private bool _done;
    public string Address { get; } = address;
    public string Room { get; } = room;
    public string Name { get => _name; set => Set(ref _name, value); }
    public bool IsDone { get => _done; set => Set(ref _done, value); }
}

public class Command(Action run) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run();
}

public class Model : Notifier
{
    private static readonly string[] Rooms = ["Kitchen", "Hall", "Office", "Bath", "Cellar"], Kinds = ["Push button", "Switch actuator", "Dimmer", "Blind actuator", "Presence detector", "Thermostat"];
    private Device? _selected;
    private double _progress;
    private bool _busy;
    private string _state = "Not connected";
    private readonly Random _random = new(7);

    public Model()
    {
        for (var i = 1; i <= 40; i++) Devices.Add(new Device($"1.1.{i}", $"{Kinds[i % Kinds.Length]} {i}", Rooms[i % Rooms.Length]));
        _selected = Devices[0];
        Program = new Command(Download);
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) => { if (!IsPaused) Add(); };
        for (var i = 0; i < 5; i++) Add();
        t.Start();
    }

    public ObservableCollection<Device> Devices { get; } = [];
    public ObservableCollection<Telegram> Telegrams { get; } = [];
    public Area[] Areas { get; } = [new("1", "House", new Area("1.1", "Ground floor"), new Area("1.2", "First floor")), new("2", "Garden", new Area("2.1", "Garage"))];
    public ICommand Program { get; }
    public bool IsPaused { get; set; }
    public Device? Selected { get => _selected; set { Set(ref _selected, value); Tell(nameof(CanProgram)); } }
    public double Progress { get => _progress; set => Set(ref _progress, value); }
    public bool IsBusy { get => _busy; set { Set(ref _busy, value); Tell(nameof(CanProgram)); } }
    public bool CanProgram => Selected != null && !IsBusy;
    public string State { get => _state; set => Set(ref _state, value); }

    private void Add()
    {
        Telegrams.Add(new Telegram(DateTime.Now.ToString("HH:mm:ss"), $"1.1.{_random.Next(1, 41)}", $"1/{_random.Next(8)}/{_random.Next(255)}", "GroupValueWrite", $"${_random.Next(2):X2}"));
        if (Telegrams.Count > 200) Telegrams.RemoveAt(0);
    }

    private async void Download()
    {
        if (Selected is not { } d) return;
        IsBusy = true;
        for (Progress = 0; Progress < 100; Progress += 4)
        {
            State = $"Downloading {d.Address}: {Progress:0} %";
            await Task.Delay(60);
        }
        (d.IsDone, IsBusy, State) = (true, false, d.Address + " is programmed");
    }
}
