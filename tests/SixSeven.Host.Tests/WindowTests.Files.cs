using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

// Protected projects, and other files beside the project.
public sealed partial class WindowTests
{
    private string Save(string name, string? password = null)
    {
        var path = Path.Combine(_folder, name);
        using var file = KnxProject.Open(Sample.Zip());
        file.Password = password;
        file.Save(path);
        return path;
    }

    /// <summary>Into the first field of a form, as it has the focus.</summary>
    private static void Answer(FormWindow w, params string[] answers)
    {
        foreach (var (line, text) in w.Lines.Items.OfType<SecretLine>().Zip(answers)) line.Value = text;
        Press(Enter);
    }

    [Fact]
    public void A_protected_project_asks_for_its_password() => With(() =>
    {
        var path = Save("a.knxproj", "secret");
        InWindow<FormWindow>(() => Assert.False(_window.Open(path)), w =>
        {
            Assert.Contains("a.knxproj is protected by a password.", Text);
            Type("wrong");
            Press(Enter);
            Assert.Contains("password is wrong", Text);
        });
        Assert.Null(_window.Model);
        InWindow<FormWindow>(() => Assert.True(_window.Open(path)), w => { Type("secret"); Press(Enter); });
        Assert.True(_window.Model!.Project.IsPasswordProtected);
        Assert.Contains("2 devices, 3 group addresses", Text);

        InWindow<FormWindow>(() => Menu("File", "_Password…"), w =>
        {
            Answer(w, "secret", "another", "other");
            Assert.Contains("do not match", Text);
            Answer(w, "other", "another", "another");
            Assert.Contains("password is wrong", Text);
            Answer(w, "secret", "another", "another");
        });
        Assert.Equal("another", _window.Model.File.Password);
        Assert.Contains("Sample *", _window.Title);
        _window.Model.File.Save(path);
        using var again = KnxProject.Open(path, "another");
        Assert.Equal("Sample", again.Name);
    });

    [Fact]
    public void A_password_is_remembered_when_the_user_wants_it() => With(() =>
    {
        var path = Save("a.knxproj", "secret");
        InWindow<FormWindow>(() => Assert.True(_window.Open(path)), w =>
        {
            var remember = Assert.Single(w.Lines.Items.OfType<CheckLine>());
            Assert.False(remember.IsChecked);
            remember.IsChecked = true;
            Settle();
            CaptureDemo(w, "password-remember");
            Type("secret");
            Press(Enter);
        });
        Assert.Equal("secret", Assert.Single(_vault.Kept).Value);
        // Nobody asks the next time.
        Assert.True(_window.CloseProject());
        Assert.True(_window.Open(path));
        // Another password is remembered when the project has it.
        InWindow<FormWindow>(() => Menu("File", "_Password…"), w =>
        {
            Assert.True(Assert.Single(w.Lines.Items.OfType<CheckLine>()).IsChecked);
            Answer(w, "secret", "another", "another");
        });
        Assert.Equal("secret", Assert.Single(_vault.Kept).Value);
        Menu("File", "_Save");
        Settle();
        Assert.Equal("another", Assert.Single(_vault.Kept).Value);
        Assert.True(_window.CloseProject());
        Assert.True(_window.Open(path));

        InWindow<SettingsWindow>(() => _window.ShowSettings("Passwords"), w =>
        {
            Assert.Equal("a", Assert.Single(Below(w.Page!).OfType<ListView>().Single().Items.Cast<RememberedPassword>()).Name);
            CaptureDemo(w, "password-settings");
            Click(Below(w.Page!).OfType<Button>().Single(b => b.Content is "Forget All"));
            Settle();
            Assert.Empty(Below(w.Page!).OfType<ListView>().Single().Items);
        });
        Assert.Empty(_vault.Kept);
        Assert.True(_window.CloseProject());
        InWindow<FormWindow>(() => Assert.False(_window.Open(path)), _ => { });
    });

    [Fact]
    public void Another_project_is_open_beside_this_one() => With(() =>
    {
        var path = Save("other.knxproj", "secret");
        var root = Open().Project.Root;
        Assert.Empty(root.OtherOpenedProjects);
        InWindow<FormWindow>(() => _window.OpenBeside(path), w => { Type("secret"); Press(Enter); });
        // Twice is the same.
        _window.OpenBeside(path);
        Assert.Equal("Sample", Assert.Single(root.OtherOpenedProjects).Name);
        Menu("File", "O_ther projects");
        Click("Close Sample");
        Settle();
        Assert.Empty(root.OtherOpenedProjects);
    });

    /// <summary>The app may delete the file then.</summary>
    [Fact]
    public void An_app_brings_a_product_database() => With(() =>
    {
        var root = Open().Project.Root;
        var path = Path.Combine(_folder, "some.knxprod");
        // The manufacturer is the same, the program another.
        File.WriteAllBytes(path, Sample.Zip("0002-11-1234").ToArray().ToArray());
        Assert.True(root.ImportProductData(path));
        File.Delete(path);
        File.WriteAllText(path, "nothing");
        Assert.False(root.ImportProductData(path));
        var hardware = Assert.Single(Assert.Single(root.GlobalProductStoreManufacturers).HardwareCollection);
        Assert.Equal((ushort)2, Assert.Single(hardware.Hardware2Programs).ApplicationProgramNumber);
    });
}
