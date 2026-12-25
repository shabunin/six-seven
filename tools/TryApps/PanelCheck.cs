using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using SixSeven.Host;

namespace SixSeven.TryApps;

internal enum ReaderStep { Read, EditAgain, VerifyAndRestore }
internal sealed record ReadRequest(string? Field, string? Page, ReaderStep Step = ReaderStep.Read);
internal sealed record CycleProof(int ProcessId, bool SecondSaved, string? NextValue, FreshCheck? Next,
    FreshCheck? Restored, string? Failure);
internal sealed record FreshCheck(int ProcessId, bool Integrity, bool Render, string? Value, string? Failure);

internal sealed class PanelCheck
{
    // Only the nested reports use Revision and Backup. The parent compares them independently.
    public PanelCheck? Revision { get; set; }
    public PanelCheck? Backup { get; set; }
    public CycleProof? Cycle { get; set; }
    public bool CycleComplete => Complete && Cycle is { SecondSaved: true, Failure: null,
        Next: { Integrity: true, Render: true, Failure: null } next,
        Restored: { Integrity: true, Render: true, Failure: null } restored } proof &&
        proof.NextValue != null && proof.NextValue != After && next.Value == proof.NextValue && restored.Value == After &&
        ProcessId > 0 && Fresh!.ProcessId > 0 && proof.ProcessId > 0 && proof.ProcessId == next.ProcessId &&
        proof.ProcessId == restored.ProcessId && ProcessId != Fresh.ProcessId &&
        proof.ProcessId != ProcessId && proof.ProcessId != Fresh.ProcessId;
    public int ProcessId { get; set; }
    public string? Fingerprint { get; set; }
    public FreshCheck? Fresh { get; set; }
    public bool Open { get; set; }
    public bool Render { get; set; }
    public bool Input { get; set; }
    public bool Save { get; set; }
    public bool Integrity { get; set; }
    public bool Reopened { get; set; }
    public bool Restored { get; set; }
    public string? Field { get; set; }
    public string? Page { get; set; }
    public string? Applied { get; set; }
    public string? Before { get; set; }
    public string? After { get; set; }
    public string? ReadBack { get; set; }
    public string[] Controls { get; set; } = [];
    public string[] Buttons { get; set; } = [];
    public string[] Changed { get; set; } = [];
    public string[] LiveChanges { get; set; } = [];
    public string[] Differences { get; set; } = [];
    public int Files { get; set; }
    public List<string> Notes { get; set; } = [];
    public bool Edit => Render && Input && Changed.Any(name => name != "device CompletionStatus" ||
        Field?.StartsWith("CheckBox Device.OverwriteCustomerAdjustableParameters ", StringComparison.Ordinal) == true);
    public bool SameProcess => Open && Edit && Save && Integrity && Reopened && Restored && Before != null && After != null && Before != After && After == ReadBack;
    public bool Complete => SameProcess && Fresh is { Failure: null, Integrity: true, Render: true } && Fresh.Value == After;
    public string Status => Complete ? "verified" : !Open ? "no panel" : !Render ? "no render" : !Save ? "no save" : !Integrity ? "mismatch"
        : !Reopened ? "no reopen" : !Edit ? Input ? "UI only" : Field != null ? "rejected" : "no edit" : SameProcess ? "fresh check failed" : "not restored";

    internal static string Summary(IReadOnlyList<Result> results)
    {
        var all = results.Where(r => r.End == null).Select(r => r.Check).OfType<PanelCheck>().ToArray();
        return $"Of {results.Count} cases, {all.Count(t => t.Open)} opened, {all.Count(t => t.Render)} rendered, {all.Count(t => t.Edit)} changed device data, " +
            $"{all.Count(t => t.Edit && t.Save)} saved edits, {all.Count(t => t.SameProcess)} restored edits in the panel and {all.Count(t => t.Complete)} also verified them in a fresh process. " +
            $"Independent project checks passed in {all.Count(t => t.Integrity)} cases in the writer and {all.Count(t => t.Fresh?.Integrity == true)} in the reader." +
            (all.Any(t => t.Cycle != null) ? $" {all.Count(t => t.CycleComplete)} verified a second edit and restored the first archive across three processes." : "");
    }
}

internal sealed partial class OneApp
{
    private ProjectSnapshot? _initial;
    private ReadRequest? _read;

    private const int CatalogTimeout = 60;

    // The DALI welcome page is visible while the app is still reading the catalog.
    private bool WaitingForControls(FrameworkElement ui) => _result.Check != null &&
        _result.File.Contains("DaliGwDca", StringComparison.OrdinalIgnoreCase) &&
        !PanelControls.Actions(ui).Contains("To DALI device commissioning");

    private void Benchmark(PanelCheck check, bool repeat = false)
    {
        var path = Path.Combine(_folder, repeat ? "revision.knxproj" : "device.knxproj");
        string nextName = repeat ? "Room" : "Test";
        var model = _window.Model;
        var ui = _page?.UI;
        check.Open = _page is { HasFailed: false, App: not null, UI: not null } && _page.IsShown && _window.IsAncestorOf(ui!);
        if (model == null || _initial == null || _package == null) { check.Notes.Add("No product model."); End(); return; }
        Dictionary<string, string>? previous = null;
        PanelControls.Field? field = null;
        bool allowed = false;
        bool waitingForImport = false;
        void ObserveImport(string message)
        {
            if (message.EndsWith("Import finished successfully", StringComparison.Ordinal))
                waitingForImport = false;
        }
        ContextMenu? menu = null;
        void Step(string name, Action run) => _steps.Enqueue(() =>
        {
            _result.Now = name;
            try { run(); }
            catch (Exception e) { check.Notes.Add($"{name}: {FirstLine(e.Message)}"); Note("error", e, WhereOf(new StackTrace(e))); }
            finally { _result.Now = null; }
        });

        bool Visible(FrameworkElement panel, string suffix)
        {
            var name = _result.Pictures.LastOrDefault(x => x == _name + suffix + ".png");
            return name != null && panel.IsVisible && panel.ActualWidth > 0 && panel.ActualHeight > 0 &&
                Eyes.HasContent(_window, panel, Path.Combine(_folder, name));
        }

        Step("Render", () =>
        {
            if (!check.Open || !_result.IsOpen || ui == null || !Visible(ui, ""))
            {
                check.Notes.Add("No visible vendor content.");
                return;
            }
            check.Render = true;
            check.Buttons = PanelControls.Actions(ui);
            var fields = PanelControls.Fields(ui).ToList();
            check.Controls = fields.Select(f => f.Key).Distinct().Take(50).ToArray();
            if (_result.File.StartsWith("ABB_ACS_Configuration", StringComparison.OrdinalIgnoreCase) ||
                Texts(ui).Any(t => t.Contains("licence agreement", StringComparison.OrdinalIgnoreCase) ||
                    t.Contains("license agreement", StringComparison.OrdinalIgnoreCase)))
            {
                check.Notes.Add("Licence screen. No interaction.");
                return;
            }
            allowed = true;
            if (repeat)
            {
                check.Page = _read!.Page;
                if (_read.Field == Gateway)
                {
                    check.Field = Gateway;
                    ExportCards(PanelControls.Tree(ui).OfType<Button>().Single(b => b.Name == "DeviceInfoExport"));
                }
                if (_read.Field == "New communication object / Name")
                {
                    previous = ProjectSnapshot.DeviceSettings(model);
                    check.Field = _read.Field;
                    var name = PanelControls.Tree(ui).OfType<TextBlock>().First(b => b.Name == "t9");
                    name.BringIntoView();
                    ui.UpdateLayout();
                    if (!name.IsVisible || name.ActualWidth <= 0 || name.ActualHeight <= 0)
                        throw new InvalidOperationException("The object name is not visible.");
                    Tour.Click(name.PointToScreen(new Point(name.ActualWidth / 2, name.ActualHeight / 2)), 0, 2);
                }
                return;
            }
            if (PanelControls.Tree(ui).OfType<Button>().FirstOrDefault(b => b.Name == "DeviceInfoExport") is { } export &&
                PanelControls.Tree(ui).OfType<MenuItem>().Any(m => m.Name == "DeviceInfoImport") && CardName(ui) != null)
            {
                check.Field = Gateway;
                ExportCards(export);
            }
            if (check.Buttons.Contains("Export data from ETS") && check.Buttons.Contains("Import data to ETS"))
            {
                check.Page = Modbus;
                ExportSettings(ui);
            }
            if (_result.File.Contains("DaliGwDca", StringComparison.OrdinalIgnoreCase) && check.Buttons.Contains("To DALI device commissioning"))
                check.Page = PanelControls.SelectPage(ui, "Configured DALI devices");
            if (_result.File == "DcaByMeKnx.etsapp" && check.Buttons.Contains("btAdd"))
            {
                previous = ProjectSnapshot.DeviceSettings(model);
                check.Field = "New communication object / Name";
                var add = PanelControls.Tree(ui).OfType<Button>().Single(b => b.Name == "btAdd" && b.IsEnabled);
                ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(add)).Invoke();
            }
            if (_result.File.Contains("KnxSaSmiDcaApp", StringComparison.OrdinalIgnoreCase) && check.Buttons.Contains("Add motor"))
                check.Page = PanelControls.SelectPage(ui, "tabItemMotorListEts");
            if (_result.File.StartsWith("JAX-DCA-", StringComparison.Ordinal)) check.Page = PanelControls.SelectPage(ui, "Motor settings");
            if (IsCsvPanel)
            {
                check.Field = "ParameterBytes / Number";
                Preview(ui, "Project to Preview");
            }
            if (check.Page == null && !fields.Any(f => PanelControls.Safe(f, _result.File))) check.Page = PanelControls.SelectPage(ui);
        });
        Step("Input", () =>
        {
            if (!allowed || ui == null) return;
            if (check.Page == "Configured DALI devices")
            {
                var node = DaliNode(ui) ?? throw new InvalidOperationException("No configured DALI group.");
                node.IsSelected = true;
                node.Focus();
                menu = node.ContextMenu;
                Tour.Click(Tour.Reach(node) ?? throw new InvalidOperationException("No visible device."), 1, 1);
            }
            if (!repeat && check.Page == "tabItemMotorListEts")
            {
                var button = PanelControls.Tree(ui).OfType<Button>().First(b => b.Name == "btnAddMotor" && b.IsEnabled);
                ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(button)).Invoke();
            }
        });
        Step("Change control", () =>
        {
            if (!allowed || ui == null) return;
            if (check.Field == Gateway)
            {
                previous = ProjectSnapshot.DeviceSettings(model);
                check.Before = CardName(ui);
                ImportCards(ui, nextName);
                return;
            }
            if (check.Field != null && !IsCsvPanel) return;
            if (check.Page == Modbus)
            {
                previous = ProjectSnapshot.DeviceSettings(model);
                EditSettings(ui, check);
                return;
            }
            if (_result.File == "Zxx_Image_Downloader.etsapp")
            {
                previous = ProjectSnapshot.DeviceSettings(model);
                PickTestImage(ui, check);
                return;
            }
            if (check.Page == "Configured DALI devices")
            {
                var edit = menu?.Items.OfType<MenuItem>().FirstOrDefault(i => i.Name == "cmiItemEdit");
                if (edit is { IsEnabled: true, IsVisible: true } && Texts(edit).Contains("Rename") && Tour.Reach(edit) is { } at)
                    Tour.Click(at, 0, 1);
                else check.Notes.Add("The Rename command is unavailable.");
                return;
            }
            if (PanelControls.Tree(ui).OfType<DataGrid>().FirstOrDefault(HasDescription) is { } grid)
            {
                previous = ProjectSnapshot.DeviceSettings(model);
                var header = GridHeader(grid)!;
                check.Field = grid.Name + "/" + header;
                check.Before = GridValue(ui, check.Field);
                if (check.Before == null) throw new InvalidOperationException("Cannot read the original grid cell.");
                Put(grid, header, nextName);
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                if (grid.Items.Count > 1) grid.CurrentCell = new DataGridCellInfo(grid.Items[1], grid.Columns.First(c => c.Header?.ToString() == header));
                grid.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
                return;
            }
            var fields = PanelControls.Fields(ui).ToList();
            if (IsCsvPanel)
            {
                Picture(" preview");
                previous = ProjectSnapshot.DeviceSettings(model);
                EditBytes(ui, check);
                return;
            }
            check.Controls = fields.Select(f => f.Key).Distinct().Take(50).ToArray();
            field = fields.FirstOrDefault(f => (!repeat || f.Key == _read?.Field) && PanelControls.Safe(f, _result.File));
            if (field == null) { check.Notes.Add("No supported offline field on this page."); return; }
            previous = ProjectSnapshot.DeviceSettings(model);
            check.Field = field.Key;
            check.Before = field.Value;
            PanelControls.Change(field);
        });
        Step("Confirm vendor edit", () =>
        {
            if (check.Field == Gateway && ui != null)
            {
                Picture(" import");
                var sync = PanelControls.Tree(ui).OfType<MenuItem>().First(m => m.Name == "SynchronismEtsData");
                if (sync.IsEnabled)
                    ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.MenuItemAutomationPeer(sync)).Invoke();
                return;
            }
            if (check.Page == "Motor settings" && ui != null && field?.Key == "TextBox FormattedValue #1" &&
                Texts(ui).Contains("Instance management") && PanelControls.Actions(ui).Contains("Apply changes"))
            {
                Picture(" confirm");
                InvokeButton(ui, "Apply changes");
                check.Applied = "Apply changes";
                return;
            }
            if (check.Page != "Configured DALI devices" || ui == null) return;
            if (PanelControls.Fields(ui).FirstOrDefault(f => f.Key == "TextBox EditableNodeText NodeText #1") is not { Control: TextBox box } editor) return;
            previous = ProjectSnapshot.DeviceSettings(model);
            check.Field = "Configured DALI group / Name";
            check.Before = editor.Value;
            box.Focus();
            box.SelectAll();
            box.SelectedText = nextName;
            Portable.Windows.Window.Key(13, true);
            Portable.Windows.Window.Key(13, false);
        });
        Step("Edit", () =>
        {
            if (check.Field == Modbus && ui != null && previous != null)
            {
                check.After = ReadValue(ui, Modbus);
                check.Input = check.Before != null && check.After != null && check.Before != check.After;
                Picture(" edited");
                if (check.Input)
                {
                    // In this version the export button stays enabled during the import.
                    // Closing early can dispose the parameter manager while it is still writing.
                    if (_result.File == "ModbusConfigTool_v1.2.1.etsapp")
                    {
                        waitingForImport = true;
                        _page!.App!.StatusChanged += ObserveImport;
                    }
                    InvokeButton(ui, "Import data to ETS");
                    check.Applied = "Import data to ETS";
                    _readyAt = Environment.TickCount64 + 30000;
                    _ready = () => !waitingForImport && PanelControls.Actions(ui).Contains("Export data from ETS");
                }
                return;
            }
            if (IsCsvPanel && ui != null && previous != null)
            {
                check.After = Cell(ui, "Number");
                Picture(" edited");
                check.Input = check.Before != check.After && check.After == (check.Before == "2" ? "3" : "2");
                if (!check.Input) check.Notes.Add("The edited number was not visible in the preview grid.");
                if (check.Input)
                {
                    Preview(ui, "Preview to Project");
                    check.Applied = "Preview to Project";
                }
                return;
            }
            if (ui != null && previous != null && field == null && check.Field != null)
            {
                check.After = ReadValue(ui, check.Field);
                check.Input = check.Before != null && check.After == (check.Field == Screen ? ImagePattern : nextName) && check.Before != check.After;
                Picture(" edited");
                return;
            }
            if (field == null || ui == null || previous == null) return;
            var current = PanelControls.Fields(ui).FirstOrDefault(f => f.Key == field.Key);
            check.After = current?.Value;
            check.Input = current != null && current.Value != field.Value && !Validation.GetHasError(current.Control);
            if (!check.Input) check.Notes.Add("The change was rejected or the field disappeared.");
            Picture(" edited");
            if (check.Input)
            {
                check.Buttons = PanelControls.Actions(ui);
                check.LiveChanges = ProjectSnapshot.Changes(previous, ProjectSnapshot.DeviceSettings(model));
                if (_result.File.StartsWith("WAGO-KNX-DCA-", StringComparison.OrdinalIgnoreCase) &&
                    field.Key is "TextBox ModuleIndex #1" or "ComboBox SelectedTelegramDelay #1")
                {
                    ExportWagoSettings(ui);
                    check.Applied = "Export";
                }
                check.Applied ??= PanelControls.Apply(ui, _result.File);
            }
        });
        Step("Close panel", () =>
        {
            if (check.Field == Modbus && _page?.App is { } app) app.StatusChanged -= ObserveImport;
            if (waitingForImport)
            {
                check.Input = false;
                check.Notes.Add("The panel did not confirm the end of the Modbus import.");
            }
            _window.Close(_package);
        });
        Step("Save", () =>
        {
            if (_page is { IsOpen: true }) throw new InvalidOperationException("The panel refused to close.");
            if (previous != null) check.Changed = ProjectSnapshot.Changes(previous, ProjectSnapshot.DeviceSettings(model));
            if (check.Input && !check.Edit) check.Notes.Add("No matching change to the tracked device data.");
            var expected = ProjectSnapshot.Take(model);
            check.Files = expected.Entries.Count;
            check.Fingerprint = expected.Fingerprint();
            model.File.Save(path);
            check.Save = File.Exists(path) && new FileInfo(path).Length > 0;
            if (!_window.CloseProject()) throw new InvalidOperationException("Could not close the first project.");
            _page = null;
            if (!_window.Open(path) || _window.Model is not { } reopened || ReferenceEquals(reopened, model))
                throw new InvalidDataException("A fresh project could not be opened.");
            var actual = ProjectSnapshot.Take(reopened);
            check.Differences = [.. _initial.CatalogChanges(expected).Select(s => "Catalog changed " + s), .. expected.Differences(actual)];
            check.Integrity = check.Differences.Length == 0;
            if (!check.Integrity) check.Notes.Add("Project integrity check failed.");
        });
        Step("Reselect device", () =>
        {
            // The third process will check the second edit from disk.
            if (repeat || !check.Open || !check.Save || ReferenceEquals(model, _window.Model) || _window.Model == null) return;
            if (Find(_window.Tree.Items.Cast<ProjectNode>()) is not { } device) throw new InvalidOperationException("The device is missing.");
            device.IsSelected = true;
            _steps.Enqueue(() => { _page = _window.Start(_package); });
            if (IsCsvPanel) Step("Project to Preview", () => { if (_page?.UI is { } view) Preview(view, "Project to Preview"); });
            if (check.Page == "Configured DALI devices") Step("Wait for the catalog", () =>
            {
                _readyAt = Environment.TickCount64 + CatalogTimeout * 1000;
                _ready = () => _page?.UI is not { } p || !WaitingForControls(p);
            });
            if (check.Page == Modbus) Step("Export", () => ExportSettings(_page!.UI!));
            else if (check.Page != null) Step("Reselect page", () =>
            {
                if (_page?.UI is { } view && PanelControls.SelectPage(view, check.Page) == null)
                    throw new InvalidOperationException("The selected page was not found.");
            });
            var wait = Stopwatch.StartNew();
            void Verify()
            {
                if (_page is { HasFailed: false, UI: { } again } && _page.IsShown && again.IsVisible && _window.IsAncestorOf(again))
                {
                    if ((Count(again) == 0 && !PanelControls.Browser(again) || check.Page == null && WaitingForControls(again)) && wait.Elapsed.TotalSeconds < 15)
                    {
                        Step("Wait for panel", Verify);
                        return;
                    }
                    if (check.Field != null)
                    {
                        check.ReadBack = ReadValue(again, check.Field);
                        if (check.ReadBack == null && wait.Elapsed.TotalSeconds < 4) { Step("Wait for field", Verify); return; }
                    }
                    Picture(" reopened");
                    check.Reopened = !ReferenceEquals(ui, again) && Visible(again, " reopened") && (Count(again) > 0 || PanelControls.Browser(again));
                    check.Restored = check.Input && check.ReadBack == check.After;
                }
                if (!check.Reopened) check.Notes.Add("Could not verify a fresh rendering of the panel.");
                if (check.Edit && !check.Restored) check.Notes.Add("The edited value was not shown on reopening.");
            }
            Step("Reopen", Verify);
        });
        // Reselect can append asynchronous steps. Finish only after the queue is empty.
        void Finish()
        {
            if (_steps.Count > 0) { _steps.Enqueue(Finish); return; }
            End();
        }
        _steps.Enqueue(Finish);
    }

    private static TreeViewItem? DaliNode(FrameworkElement ui) => PanelControls.Tree(ui).OfType<TreeViewItem>()
        .LastOrDefault(t => t.ContextMenu?.Items.OfType<MenuItem>().Any(item => item.Name == "cmiItemEdit") == true);

    // A leave-cell handler can commit before CommitEdit returns. Verify the displayed cell on the next step.
    private static string? GridHeader(DataGrid grid) => grid.Name switch
    {
        "dataGrid1" => "Description",
        "DataGridLeftList" or "commissioningECGData" => "Name",
        "mdg_CurrentGC" => "Group Desc.",
        "INS_ecgDataGrid" => "ECG Name",
        _ => null
    };

    private static bool HasDescription(DataGrid grid) =>
        grid.IsEnabled && !grid.IsReadOnly && grid.Items.Count > 0 && GridHeader(grid) is { } header &&
        grid.Columns.Any(c => c is DataGridTextColumn && !c.IsReadOnly && c.Header?.ToString() == header);

    private static string? GridValue(FrameworkElement ui, string key)
    {
        if (!key.Contains('/')) return null;
        var grid = PanelControls.Tree(ui).OfType<DataGrid>().FirstOrDefault(d => HasDescription(d) && key.StartsWith(d.Name + "/", StringComparison.Ordinal));
        if (grid == null) return null;
        var col = grid.Columns.First(c => key == grid.Name + "/" + c.Header);
        grid.ScrollIntoView(grid.Items[0], col);
        grid.UpdateLayout();
        return (col.GetCellContent(grid.Items[0]) as TextBlock)?.Text;
    }
}
