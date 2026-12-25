using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

/// <summary>The window that puts another product in the place of a device, and the templates in the catalog.</summary>
public sealed partial class WindowTests
{
    [Fact]
    public void A_device_is_replaced() => With(() =>
    {
        var m = Open();
        using (var db = KnxArchive.Open(DeviceReplacementTests.Database(_folder, edits: [("Text=\"Channel B\"", "Text=\"Output\""), ("Name=\"switch B\"", "Name=\"output\""), ("FunctionText=\"Switch too\"", "FunctionText=\"On and off\""), ("Number=\"2\" FunctionText", "Number=\"7\" FunctionText"),
            ("Value=\"1\"><Memory", "Value=\"2\"><Memory")]))) m.File.Import(db, new ProductDatabase(db).Entries().Single().Id);
        Select("1.1.2  ");
        var d = m.Project.DefaultInstallation.AllDevices.Of<Device>().Single(x => x.IndividualAddressString == "1.1.2");
        // First the product: one of the project, or a device with all its parameters. The present one is there too, and says so.
        Assert.Equal(["In this project:", "Switch 2-fold", "*Relay 2-fold", "Devices of this project, with their parameters:", "1.1.1  Switch 2-fold"], StepTo("Replace Device…"));
        Assert.Equal("It is this one now", QuickNow.Rows[1].Line!.Off);
        CaptureDemo(_frame, "replace-product");
        Now("relay");
        // Then its group objects. From there one can go back and take another one.
        InWindow<ReplaceWindow>(() => Press(EnterKey), w => Click(w.BackButton));
        Settle();
        Assert.True(QuickNow.IsOpen);
        Now("relay");
        InWindow<ReplaceWindow>(() => Press(EnterKey), w =>
        {
            var row = Assert.Single(w.Objects.Items.Cast<ReplaceRow>());
            Assert.Null(row.New);
            Assert.Contains("0/0/2 will be lost", w.Lost);
            Assert.Equal(2, w.Targets.Items.Count);
            CaptureDemo(w, "replace-objects");
            w.Targets.SelectedIndex = 1;
            Settle();
            Click(w.AssignButton);
            Settle();
            Assert.Equal("", w.Lost);
            Assert.Equal("7: Output – On and off", ((ReplaceRow)w.Objects.Items[0]!).NewTitle);
            CaptureDemo(w, "replace-assigned");
            Click(w.OkButton);
            Settle();
            Assert.Equal("", w.Error);
        });
        Assert.Equal("Relay 2-fold", d.Product.Text);
        Assert.Contains("1.1.2 is replaced. Download it", _window.Word.Text);
        Assert.Equal("0/0/2", Workbench.LinksOf(d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Last()));
        m.File.History.Undo();
        Assert.Equal("Switch 2-fold", d.Product.Text);
    });

    [Fact]
    public void Device_templates_are_in_the_catalog() => With(() =>
    {
        var m = Open();
        _window.ShowCatalog(_window, new RoutedEventArgs());
        Settle();
        Assert.DoesNotContain(Catalog.Parts.Items.Cast<CatalogPart>(), p => p.Name == "Device Templates");
        Select("1.1.2  ");
        InWindow<FormWindow>(() => _window.KeepAsTemplates(), w =>
        {
            CaptureDemo(w, "template-add");
            Click(Below(w).OfType<Button>().Single(b => b.IsDefault));
            Settle();
        });
        _window.ShowCatalog(_window, new RoutedEventArgs());
        Settle();
        var part = Catalog.Parts.Items.Cast<CatalogPart>().Single(p => p.Name == "Device Templates");
        part.IsSelected = true;
        Settle();
        Assert.Equal("Two channels", ((CatalogEntry)Assert.Single(Catalog.Products.Items)!).Name);
        Catalog.Products.SelectedIndex = 0;
        Settle();
        Assert.Equal("Switch 2-fold", Catalog.Found.Text);
        CaptureDemo(Window.GetWindow(_window)!, "template-catalog");
        Assert.Equal("Switch 2-fold", Catalog.Found.Text);
        Click(Catalog.AddButton);
        Settle();
        var made = m.Project.DefaultInstallation.AllDevices.Of<Device>().Single(x => x.IndividualAddressString == "1.1.3");
        Assert.Equal("Two channels", made.Name);
        Assert.Equal(2, made.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Count());
    });
}
