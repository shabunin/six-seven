using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using Knx.Ets.Sdk;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

// Work that is not saved, the signature of ETS, and what the program tells of itself.
public sealed partial class WindowTests
{
    private const int Yes = 6, No = 7, Cancel = 2;

    private static string Say(int answer, Action what)
    {
        // The buttons see a change only after that.
        Settle();
        var asked = "";
        Portable.Windows.HiddenHost.Answer = text => { asked += text; return answer; };
        try { what(); Settle(); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        return asked;
    }

    private string Copies(string settings = "settings") => Path.Combine(_folder, settings, "recovery");
    private int CopyCount(string settings = "settings") => Directory.Exists(Copies(settings)) ? Directory.GetFiles(Copies(settings), "*.knxproj").Length : 0;
    private void Keep() => Assert.True(_window.KeepUnsaved().Wait(TimeSpan.FromSeconds(20)));

    /// <summary>The next start after the program has ended in the middle of the work: all that is left is what is on the disk.</summary>
    private void Crash(string settings)
    {
        Directory.CreateDirectory(Copies(settings));
        foreach (var f in Directory.GetFiles(Copies()).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal))) File.Copy(f, Path.Combine(Copies(settings), Path.GetFileName(f)));
        _frame.Hide();
        _window.Model?.File.Dispose();
        _frame = new MainWindow(new Settings(Path.Combine(_folder, settings)), Path.Combine(_folder, "cache"));
        _frame.Show();
        Settle();
    }

    [Fact]
    public void Changes_that_were_not_saved_are_there_after_a_crash() => With(() =>
    {
        var path = Save("House.knxproj");
        var first = File.ReadAllBytes(path);
        Assert.True(_window.Open(path));
        Keep();
        Assert.Equal(0, CopyCount());
        Second.Name = "Hall lights";
        Keep();
        Assert.Equal(1, CopyCount());
        // The file is as it was, and another program does not get what this one still holds.
        Assert.Equal(first, File.ReadAllBytes(path));
        Assert.Empty(_window.Recovery.Left());
        Second.Name = "Hall and stairs";
        Keep();

        Crash("later");
        Assert.Contains("House.knxproj", Say(Cancel, _frame.OfferUnsaved));
        Assert.Null(_window.Model);
        Assert.Equal(1, CopyCount("later"));

        // The session before may have opened the file already.
        Assert.True(_window.Open(path));
        Assert.Contains("Sample", Say(Yes, _frame.OfferUnsaved));
        Assert.Single(_frame.Tabs, t => t.Model != null);
        Assert.Equal("Hall and stairs", Second.Name);
        Assert.Equal((path, true), (_window.Model!.File.Path, _window.Model.File.IsChanged));
        Assert.Null(_window.SaveConflict(path));
        Assert.Equal(1, CopyCount("later"));

        Assert.NotEmpty(Say(1, () => Click(_window.SaveQuick)));
        Assert.Equal(0, CopyCount("later"));
        using var saved = KnxProject.Open(path);
        Assert.Equal("Hall and stairs", new Model(saved).Project.DefaultInstallation.AllDevices.Of<Device>().ElementAt(1).Name);
        Assert.Empty(Say(Yes, _frame.OfferUnsaved));
    });

    [Fact]
    public void A_copy_does_not_go_over_what_somebody_else_has_saved() => With(() =>
    {
        var path = Save("House.knxproj");
        Assert.True(_window.Open(path));
        Second.Name = "Mine";
        Keep();
        File.WriteAllBytes(path, Sample.Zip("0002-10-ABCD").ToArray());
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        Crash("later");
        Say(Yes, _frame.OfferUnsaved);
        Assert.Equal("Mine", Second.Name);
        Assert.NotNull(_window.SaveConflict(path));
    });

    [Fact]
    public void A_copy_goes_when_the_work_is_saved_or_given_up() => With(() =>
    {
        Preferences.Current.WarnOnSignature = false;
        Assert.True(_window.Open(Save("House.knxproj")));
        Second.Name = "One";
        Keep();
        Assert.Equal(1, CopyCount());
        Settle();
        Click(_window.SaveQuick);
        Settle();
        Assert.False(_window.Model!.File.IsChanged);
        Assert.Equal(0, CopyCount());
        Second.Name = "Two";
        Keep();
        Assert.Equal(1, CopyCount());
        Assert.NotEmpty(Say(No, () => Assert.True(_window.CloseProject())));
        Until(() => Directory.GetFiles(Copies()).Length == 0);

        Assert.True(_window.Open(Path.Combine(_folder, "House.knxproj")));
        Preferences.Current.KeepUnsaved = false;
        Second.Name = "Three";
        Keep();
        Assert.Equal(0, CopyCount());

        // One that is not wanted at the next start goes as well.
        Preferences.Current.KeepUnsaved = true;
        Keep();
        Crash("later");
        Say(No, _frame.OfferUnsaved);
        Assert.Null(_window.Model);
        Assert.Empty(Directory.GetFiles(Copies("later")));
    });

    [Fact]
    public void The_copy_of_a_protected_project_needs_its_password() => With(() =>
    {
        var path = Save("Secret.knxproj", "secret");
        InWindow<FormWindow>(() => Assert.True(_window.Open(path)), w => Answer(w, "secret"));
        Second.Name = "Hidden";
        Keep();
        var copy = Assert.Single(Directory.GetFiles(Copies(), "*.knxproj"));
        Assert.Throws<PasswordException>(() => KnxProject.Open(copy));
        Crash("later");
        // Whoever does not know it now is asked again the next time.
        InWindow<FormWindow>(() => Say(Yes, _frame.OfferUnsaved), w => w.Close());
        Assert.Null(_window.Model);
        Assert.Equal(1, CopyCount("later"));
        InWindow<FormWindow>(() => Say(Yes, _frame.OfferUnsaved), w => Answer(w, "secret"));
        Assert.Equal("Hidden", Second.Name);
    });

    [Fact]
    public void The_user_is_asked_before_the_signature_of_ETS_goes() => With(() =>
    {
        var path = Save("Signed.knxproj");
        var first = File.ReadAllBytes(path);
        Assert.True(_window.Open(path));
        Second.Name = "One";
        var asked = Say(Cancel, () => Click(_window.SaveQuick));
        Assert.Contains("The project is signed by ETS", asked);
        Assert.Contains("select Cancel and use Save As", asked);
        Assert.Equal(first, File.ReadAllBytes(path));
        Assert.True(_window.Model!.File.IsChanged);
        // Another file takes nothing away from the signed one.
        Portable.Windows.HiddenHost.Picker = _ => [Path.Combine(_folder, "Other.knxproj")];
        try { Assert.Contains("The signed file is not changed.", Say(Cancel, () => Menu("File", "Save _as…"))); }
        finally { Portable.Windows.HiddenHost.Picker = null; }
        Assert.Contains("The project is signed by ETS", Say(1, () => Click(_window.SaveQuick)));
        Assert.False(_window.Model.File.IsChanged);
        // There is none any more.
        Second.Name = "Two";
        Assert.Empty(Say(Cancel, () => Click(_window.SaveQuick)));
        Assert.False(_window.Model.File.IsChanged);
    });

    [Fact]
    public void Help_tells_what_the_program_is() => With(() =>
    {
        InWindow<AboutWindow>(() => Menu("Help", "About…"), w =>
        {
            CaptureDemo(w, "about");
            var text = string.Join('\n', Below(w).OfType<TextBlock>().Select(t => t.Text));
            Assert.Contains("WorkBench " + AboutWindow.Version, text);
            Assert.StartsWith("0.", AboutWindow.Version, StringComparison.Ordinal);
            Assert.Contains("Prototype", text);
            Assert.Contains("cannot be opened in ETS again", text);
            Assert.Contains(".NET", text);
            Assert.Contains("Not a product of KNX Association", text);
        });
        Open();
        CaptureDemo(_frame, "help-menu");
    });
}
