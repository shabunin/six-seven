using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using SixSeven.Core;

namespace SixSeven.Host;

// Work that is not saved: a copy of it is kept every few minutes, and offered when the program has ended without saving it.
// The file of the project is left alone. A session has a log of its own and needs no copy.
public sealed partial class ProjectView
{
    private DispatcherTimer? _keeper;

    internal RecoveryStore Recovery => new(Path.Combine(_settings.Folder, "recovery"));

    private void BeginKeeping()
    {
        if (_keeper == null)
        {
            _keeper = new(DispatcherPriority.Background, Dispatcher);
            _keeper.Tick += (_, _) => { _ = KeepUnsaved(); SetKeeper(); };
        }
        if (IsFirst) _keptChanges = 0;
        SetKeeper();
        _keeper.Start();
    }

    /// <summary>In the middle of a step the project is not whole, so it is looked at again soon.</summary>
    private void SetKeeper()
    {
        var next = _model?.File.History.Current != null ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(Preferences.Current.KeepEvery);
        if (_keeper != null && _keeper.Interval != next) _keeper.Interval = next;
    }

    /// <summary>Keeps a copy when there is something new that is not saved. Only taking it down is done here; it is written elsewhere, for that takes a while.</summary>
    internal Task KeepUnsaved()
    {
        // Who does not want copies is not offered an old one either.
        if (!Preferences.Current.KeepUnsaved && _slot is { HasCopy: true }) DropKept();
        if (_model?.File is not { IsChanged: true } file || _session != null || !Preferences.Current.KeepUnsaved
            || file.Changes == _keptChanges || file.History.Current != null || !_keeping.IsCompleted) return _keeping;
        try
        {
            var slot = _slot ??= Recovery.New();
            var note = new RecoveryNote(file.Name, DateTime.Now, file.Path, _copySource, _openedFile?.Size, _openedFile?.Written);
            var (turn, snapshot) = (slot.Turn, file.Archive.Snapshot());
            _keptChanges = file.Changes;
            _keeping = Task.Run(() =>
            {
                try { slot.Write(snapshot, note, turn); }
                // Whatever goes wrong with a copy, the work goes on.
                catch (Exception e) { NotKept(e); }
            });
        }
        catch (Exception e) { NotKept(e); }
        return _keeping;

        void NotKept(Exception e)
        {
            // It is tried again the next time.
            _keptChanges = 0;
            Log.Write("Recovery", "WARN", $"There is no copy of the changes that are not saved: {e.Message}");
        }
    }

    /// <summary>All is saved, or somebody else takes care of it.</summary>
    private void DropKept()
    {
        _slot?.Drop();
        _keptChanges = _model?.File.Changes ?? 0;
    }

    /// <summary>The project is closed, with its changes saved or given up.</summary>
    internal void EndKeeping()
    {
        _keeper?.Stop();
        _slot?.Drop();
        // What is just being written sees that it is not wanted any more. The place is given back after that.
        if (_slot is { } slot) _keeping.ContinueWith(_ => slot.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _slot = null;
    }

    /// <summary>Opens a copy of work that was not saved, in the place of its project. Its changes are still to be saved.</summary>
    /// <returns>False when it cannot be opened, or the user does not give its password. The copy stays then.</returns>
    internal bool Recover(RecoverySlot slot)
    {
        var note = slot.Note;
        KnxProject? file;
        try
        {
            var known = note.Path ?? note.CopyOf;
            file = Unlock(note.Name, password => KnxProject.Recover(slot.Copy, note.Path, password), File.Exists(known) ? known : null);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Log.Write("Recovery", "ERROR", $"{slot.Copy}: {e.Message}");
            MessageBox.Show(Frame, $"{e.Message}\n\nThe copy stays at {slot.Copy}", "The changes cannot be opened", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        if (file == null) return false;
        // The project as it was saved last may have been opened at the start.
        if (note.Path != null && Frame.OpenAt(Path.GetFullPath(note.Path)) is { } saved && !saved.CloseEverywhere()) { file.Dispose(); return false; }
        var tab = Frame.Destination();
        tab._copySource = note.CopyOf;
        tab._openedFile = note is { Path: { } path, Size: { } size, Written: { } written } ? new(Path.GetFullPath(path), size, written) : null;
        tab.Show(new ProjectWorkspace(file));
        // The copy is needed until the changes are saved.
        tab._slot = slot;
        tab._keptChanges = file.Changes;
        if (note.Path != null) tab.RememberProject(note.Path);
        tab.Word.Text = "The changes are here again, and are still to be saved.";
        return true;
    }

    // ------------------------------------------------------------ the signature of ETS

    /// <summary>ETS signs its files, and we do not: that would need a part of ETS. The user has to know before a signature goes.</summary>
    /// <param name="isKept">It goes into another file, so nothing happens to the one that is signed.</param>
    /// <returns>False when the user does not want to save it then.</returns>
    private bool MayLoseSignature(KnxProject file, bool isKept) => !Preferences.Current.WarnOnSignature || !file.LosesSignature || MessageBox.Show(Frame,
        "ETS has signed this project. The signature is not true any more when your changes are saved, so the saved file will have none. " +
        "This program cannot sign projects, and ETS may refuse to import the file.\n\n" +
        "Save it all the same? " + (isKept ? "The signed file stays as it is." : "To keep the signed file as it is, choose Cancel and then Save As."),
        "The signature of ETS", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;
}

public sealed partial class MainWindow
{
    /// <summary>Asks about work that was not saved when the program ended the last time.</summary>
    internal void OfferUnsaved()
    {
        foreach (var slot in Current.Recovery.Left())
        {
            var n = slot.Note;
            var text = string.Create(CultureInfo.CurrentCulture, $"The program ended before the changes of {n.Name} were saved. There is a copy of them from {n.Time:g}.\n\n") +
                (n.Path != null ? $"File: {n.Path}" : n.CopyOf != null ? $"It is a working copy of {n.CopyOf}" : "The project was never saved to a file.") +
                "\n\nOpen the changes? No deletes them. Cancel keeps them, and asks again at the next start.";
            var answer = MessageBox.Show(this, text, "Changes that are not saved", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes && Current.Recover(slot)) continue;
            if (answer == MessageBoxResult.No) slot.Drop();
            slot.Dispose();
        }
    }
}
