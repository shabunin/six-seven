using System.ComponentModel;
using System.Linq;

namespace System.Windows.Forms;

public interface IWin32Window { IntPtr Handle { get; } }

public enum DialogResult { None = 0, OK = 1, Cancel = 2, Abort = 3, Retry = 4, Ignore = 5, Yes = 6, No = 7 }

public delegate void MethodInvoker();

/// <summary>A dialog of the system. It is the one that the dialogs of WPF are here.</summary>
public abstract class CommonDialog : Component
{
    public object? Tag { get; set; }
#pragma warning disable CS0067 // our dialogs have no help
    public event EventHandler? HelpRequest;
#pragma warning restore CS0067

    public abstract void Reset();
    public DialogResult ShowDialog() => ShowDialog(null);
    public DialogResult ShowDialog(IWin32Window? owner) => RunDialog(owner?.Handle ?? IntPtr.Zero) ? DialogResult.OK : DialogResult.Cancel;
    protected abstract bool RunDialog(IntPtr hwndOwner);

    /// <summary>The window in front: handles of windows say nothing here.</summary>
    internal static Window? Front => System.Windows.Application.Current is { } a ? a.Dispatcher.Invoke(() => a.Windows.Cast<Window>().LastOrDefault(w => w.IsActive) ?? a.MainWindow) : null;
    internal static T OnUi<T>(Func<T> work) => System.Windows.Application.Current is { } a && !a.Dispatcher.CheckAccess() ? a.Dispatcher.Invoke(work) : work();
}

public abstract class FileDialog : CommonDialog
{
    private protected FileDialog() { }
    private protected abstract Microsoft.Win32.FileDialog Own { get; }

    public bool AddExtension { get => Own.AddExtension; set => Own.AddExtension = value; }
    public virtual bool CheckFileExists { get => Own.CheckFileExists; set => Own.CheckFileExists = value; }
    public bool CheckPathExists { get => Own.CheckPathExists; set => Own.CheckPathExists = value; }
    public string DefaultExt { get => Own.DefaultExt; set => Own.DefaultExt = value?.TrimStart('.') ?? ""; }
    public bool DereferenceLinks { get => Own.DereferenceLinks; set => Own.DereferenceLinks = value; }
    public string FileName { get => Own.FileName; set => Own.FileName = value ?? ""; }
    public string[] FileNames => Own.FileNames;
    public string Filter
    {
        get => Own.Filter;
        set
        {
            if (!string.IsNullOrEmpty(value) && value.Split('|').Length % 2 != 0) throw new ArgumentException("A filter is made of pairs of a description and its patterns.", nameof(value));
            Own.Filter = value ?? "";
        }
    }
    public int FilterIndex { get => Own.FilterIndex; set => Own.FilterIndex = value; }
    public string InitialDirectory { get => Own.InitialDirectory; set => Own.InitialDirectory = value ?? ""; }
    public bool RestoreDirectory { get => Own.RestoreDirectory; set => Own.RestoreDirectory = value; }
    public bool ShowHelp { get; set; }
    public bool SupportMultiDottedExtensions { get; set; }
    public string Title { get => Own.Title; set => Own.Title = value ?? ""; }
    public bool ValidateNames { get => Own.ValidateNames; set => Own.ValidateNames = value; }
    public bool AutoUpgradeEnabled { get; set; } = true;

    public event CancelEventHandler? FileOk { add => Own.FileOk += value; remove => Own.FileOk -= value; }

    public override void Reset() => Own.Reset();
    protected override bool RunDialog(IntPtr hwndOwner) => OnUi(() => Own.ShowDialog(Front) == true);
    public override string ToString() => $"{GetType()}: Title: {Title}, FileName: {FileName}";
}

public sealed class OpenFileDialog : FileDialog
{
    private readonly Microsoft.Win32.OpenFileDialog _own = new();
    private protected override Microsoft.Win32.FileDialog Own => _own;
    public bool Multiselect { get => _own.Multiselect; set => _own.Multiselect = value; }
    public bool ReadOnlyChecked { get => _own.ReadOnlyChecked; set => _own.ReadOnlyChecked = value; }
    public bool ShowReadOnly { get => _own.ShowReadOnly; set => _own.ShowReadOnly = value; }
    public string SafeFileName => _own.SafeFileName;
    public string[] SafeFileNames => _own.SafeFileNames;
    public IO.Stream OpenFile() => _own.OpenFile();
}

public sealed class SaveFileDialog : FileDialog
{
    private readonly Microsoft.Win32.SaveFileDialog _own = new();
    private protected override Microsoft.Win32.FileDialog Own => _own;
    public bool CreatePrompt { get => _own.CreatePrompt; set => _own.CreatePrompt = value; }
    public bool OverwritePrompt { get => _own.OverwritePrompt; set => _own.OverwritePrompt = value; }
    public IO.Stream OpenFile() => _own.OpenFile();
}

public sealed class FolderBrowserDialog : CommonDialog
{
    public string Description { get; set; } = "";
    public bool UseDescriptionForTitle { get; set; }
    /// <summary>Where to begin when no folder is selected. Unlike there, one may leave it.</summary>
    public Environment.SpecialFolder RootFolder { get; set; } = Environment.SpecialFolder.Desktop;
    public string SelectedPath { get => _path; set => _path = value ?? ""; }
    private string _path = "";
    public string InitialDirectory { get; set; } = "";
    public bool ShowNewFolderButton { get; set; } = true;
    public bool AutoUpgradeEnabled { get; set; } = true;

    public override void Reset() => (Description, RootFolder, SelectedPath, InitialDirectory, ShowNewFolderButton) = ("", Environment.SpecialFolder.Desktop, "", "", true);

    protected override bool RunDialog(IntPtr hwndOwner) => OnUi(() =>
    {
        var start = new[] { SelectedPath, InitialDirectory, Environment.GetFolderPath(RootFolder) }.FirstOrDefault(IO.Directory.Exists) ?? "";
        var ask = new Microsoft.Win32.OpenFolderDialog { Title = Description, InitialDirectory = start };
        if (ask.ShowDialog(Front) != true) return false;
        SelectedPath = ask.FolderName;
        return true;
    });
}
