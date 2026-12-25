using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using SixSeven.Host;

namespace SixSeven.TryApps;

internal sealed partial class OneApp
{
    private string? ReadValue(FrameworkElement ui, string key)
    {
        if (key == Gateway) return CardName(ui);
        if (key == Modbus) return Configuration(ui)?["general_settings"]?["heartbeat"]?.ToString();
        if (IsCsvPanel) return Cell(ui, "Number");
        if (key == Screen) return ImageValue(ui);
        if (key == "New communication object / Name")
            return PanelControls.Tree(ui).OfType<TextBlock>().FirstOrDefault(b => b.Name == "t9")?.Text;
        if (key == "Configured DALI group / Name")
            return DaliNode(ui) is { } node ? PanelControls.Tree(node).OfType<TextBlock>().FirstOrDefault(b => b.Name == "NodeText")?.Text : null;
        return GridValue(ui, key) ?? PanelControls.Fields(ui).FirstOrDefault(f => f.Key == key)?.Value;
    }

    // Always finish the independent reading before allowing another edit.
    private void ReadPanel(ReadRequest request, bool restoring = false)
    {
        var check = restoring ? _result.Check!.Backup! : _result.Check!;
        string suffix = restoring ? " restored" : " read";
        var ui = _page?.UI;
        check.Open = _page is { HasFailed: false, App: not null, UI: not null } && _page.IsShown && _window.IsAncestorOf(ui!);
        if (!check.Open || ui == null || !_result.IsOpen) { End(); return; }
        check.Field = request.Field;
        check.Page = request.Page;
        bool selected = request.Field == null;
        if (request.Field != null)
        {
            _steps.Enqueue(() =>
            {
                if (IsCsvPanel) Preview(ui, "Project to Preview");
                if (request.Page == Modbus) ExportSettings(ui);
                else if (request.Page != null && PanelControls.SelectPage(ui, request.Page) == null)
                    throw new InvalidOperationException("The selected page was not found.");
                selected = true;
            });
        }
        var timer = Stopwatch.StartNew();
        void Verify()
        {
            try
            {
                if (selected && request.Field != null)
                {
                    check.ReadBack = ReadValue(ui, request.Field);
                    // Some panels show the comparison table before the editable motor list.
                    int seconds = request.Field.Contains("MotorEts.Aliasname", StringComparison.Ordinal) ? 25 : 4;
                    if (check.ReadBack == null && timer.Elapsed.TotalSeconds < seconds)
                    {
                        _steps.Enqueue(Verify);
                        return;
                    }
                    Picture(suffix);
                }
                string picture = _name + (selected && request.Field != null ? suffix : "") + ".png";
                check.Render = _result.Pictures.Contains(picture) && ui.IsVisible && _page!.IsShown &&
                    (Count(ui) > 0 || PanelControls.Browser(ui)) && Eyes.HasContent(_window, ui, Path.Combine(_folder, picture));
            }
            catch { End(); throw; }
            if (check.Render && check.ReadBack != null && !restoring)
            {
                if (request.Step == ReaderStep.EditAgain)
                {
                    check.Revision = new PanelCheck { ProcessId = Environment.ProcessId };
                    Benchmark(check.Revision, repeat: true);
                    return;
                }
                if (request.Step == ReaderStep.VerifyAndRestore)
                {
                    Restore(request);
                    return;
                }
            }
            End();
        }
        _steps.Enqueue(Verify);
    }

    private void Restore(ReadRequest request)
    {
        // Replace the working copy only after closing the second revision. Reopen
        // through the normal host so the restored model and UI have to be new.
        var old = _page?.UI;
        var model = _window.Model;
        var backup = _result.Check!.Backup = new PanelCheck { ProcessId = Environment.ProcessId };
        // Give the host time to process the close and selection notifications.
        // Some panels bind to an empty device list if the tree is still updating.
        void Step(Action action) => _steps.Enqueue(() =>
        {
            try { action(); }
            catch
            {
                _steps.Clear();
                End();
                throw;
            }
        });

        Step(() => _window.Close(_package!));
        Step(() =>
        {
            if (!_window.CloseProject()) throw new IOException("Could not close the second revision.");
            var path = Path.Combine(_folder, "device.knxproj");
            File.Copy(Path.Combine(_folder, "backup.knxproj"), path, overwrite: true);
            if (!_window.Open(path) || _window.Model is not { } current || ReferenceEquals(current, model))
                throw new InvalidDataException("Cannot restore the backup.");
            backup.Fingerprint = ProjectSnapshot.Take(current).Fingerprint();
        });
        Step(() =>
        {
            var device = Find(_window.Tree.Items.Cast<ProjectNode>()) ?? throw new InvalidDataException("Missing device after restore.");
            device.IsSelected = true;
        });
        Step(() =>
        {
            _page = _window.Start(_package!);
            var timer = Stopwatch.StartNew();
            void Wait()
            {
                if (_page is not { HasFailed: false, UI: { } panel } || ReferenceEquals(old, panel)) { End(); return; }
                if (timer.Elapsed.TotalSeconds < CatalogTimeout && (WaitingForControls(panel) || Count(panel) == 0))
                {
                    Step(Wait);
                    return;
                }
                ReadPanel(request, restoring: true);
            }
            Step(Wait);
        });
    }
}
