using System.IO;
using System.Windows;
using Knx.Ets.Sdk;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

// Splitting a project for somebody who works on a part of it, and bringing the work back.
public sealed partial class ProjectView
{
    private void SplitProject(Chosen c)
    {
        if (_model is not { } m) return;
        var parts = c.Things;
        var (name, open) = (Form.Text("Name", ProjectSplit.NameFor(m.File)), Form.Check("Open in a new tab", false));
        var form = new Form("Split Project", "Next…",
        [
            Form.Note($"Creates a second project to work on: {ProjectSplit.NamesOf(parts)}. It includes all other parts, which should not be changed there."),
            Form.Note("This project is not changed. Do not edit the selected parts here until the split project is merged (File › Merge split project…)."),
            name, open,
        ], () => string.IsNullOrWhiteSpace(name.Value) ? throw new ValueException("A name is required.") : []);
        if (new FormWindow(Frame, form).ShowDialog() != true) return;
        var ask = new SaveFileDialog { Filter = "KNX project (*.knxproj)|*.knxproj", FileName = $"{name.Value.Trim()}.knxproj", InitialDirectory = Path.GetDirectoryName(m.File.Path) ?? "", Title = "Split project" };
        if (ask.ShowDialog(Frame) == true) Try(() => Split(parts, name.Value, ask.FileName, open.IsChecked == true));
    }

    internal void Split(IReadOnlyList<DomObject> parts, string name, string path, bool open)
    {
        path = Path.GetFullPath(path);
        if (Frame.OpenAt(path) != null) throw new ValueException("This file is open in a project tab. Select another file.");
        ProjectSplit.Make(_model!, parts, name, path);
        Word.Text = $"{ProjectSplit.NamesOf(parts)}: split into {Path.GetFileName(path)}";
        Log.Write("Project", "INFO", $"Split project written to {path}");
        if (open) Frame.Open(path);
    }

    private void MergeProject(object sender, RoutedEventArgs e)
    {
        if (_model == null) return;
        var ask = new OpenFileDialog { Filter = "KNX project (*.knxproj)|*.knxproj", Title = "Merge split project", InitialDirectory = Path.GetDirectoryName(_model.File.Path) ?? "" };
        if (ask.ShowDialog(Frame) == true) Merge(ask.FileName);
    }

    /// <summary>Shows what a split project has otherwise, and takes over what the user wants.</summary>
    internal void Merge(string path) => Try(() =>
    {
        if (_model is not { } m) return;
        path = Path.GetFullPath(path);
        if (Frame.OpenAt(path)?.Model?.File.IsChanged == true) throw new ValueException("This project is open in another tab and has unsaved changes. Save it first.");
        if (Unlock(Path.GetFileName(path), password => KnxProject.Open(path, password), path) is not { } file) return;
        using (file)
        {
            file.Language = m.Language;
            var merge = new ProjectMerge(m, file);
            var window = new MergeWindow(Frame, merge);
            Dress(window);
            if (window.ShowDialog() != true) return;
            var words = merge.Do();
            var n = merge.Items.Count(i => i.Take != MergeTake.Nothing);
            foreach (var w in words) Log.Write("Merge", "INFO", w);
            Word.Text = $"{n} {(n == 1 ? "change" : "changes")} merged from {merge.Name}";
            if (words.Count > 0) MessageBox.Show(Frame, string.Join("\n", words.Take(20)) + (words.Count > 20 ? $"\nand {words.Count - 20} more, see Messages" : ""), "Merge Split Project", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    });
}
