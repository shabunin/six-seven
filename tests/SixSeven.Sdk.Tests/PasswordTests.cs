using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Knx.Ets.Sdk;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>Projects that are protected by a password.</summary>
public sealed class PasswordTests : IDisposable
{
    private const string Password = "Pässword 1";
    private readonly string _folder = Directory.CreateTempSubdirectory("six-password-").FullName;
    public void Dispose() => Directory.Delete(_folder, true);
    private string At(string name) => Path.Combine(_folder, name);

    /// <summary>The sample as a version of ETS would have it.</summary>
    private static KnxProject Project(int schema)
    {
        if (schema == 23) return KnxProject.Open(Sample.Zip());
        var to = new MemoryStream();
        using (var from = new ZipArchive(Sample.Zip()))
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            foreach (var e in from.Entries)
            {
                using var r = new StreamReader(e.Open());
                using var w = new StreamWriter(zip.CreateEntry(e.FullName).Open());
                w.Write(r.ReadToEnd().Replace("/project/23", $"/project/{schema}", StringComparison.Ordinal));
            }
        to.Position = 0;
        return KnxProject.Open(to);
    }

    /// <summary>What ETS 6 makes of a password, from the notes of others who have looked at its files.</summary>
    [Theory]
    [InlineData("a", "+FAwP4iI7/Pu4WB3HdIHbbFmteLahPAVkjJShKeozAA=")]
    [InlineData("test", "2+IIP7ErCPPKxFjJXc59GFx2+w/1VTLHjJ2duc04CYQ=")]
    public void Password_is_derived(string password, string expected) => Assert.Equal(expected, ProtectedZip.Derive(password));

    [Theory]
    [InlineData(23)]
    [InlineData(14)]
    public void Project_is_saved_with_a_password(int schema)
    {
        var path = At("a.knxproj");
        string before;
        using (var file = Project(schema))
        {
            Assert.Null(file.Password);
            file.Password = Password;
            Assert.True(file.IsChanged);
            Assert.Null(file.SavedPassword);
            file.Save(path);
            Assert.Equal(Password, file.SavedPassword);
            // The signature is gone then, and the time is another.
            before = Whims.Contents(file);
            Assert.False(file.IsChanged);
        }
        using (var zip = ZipFile.OpenRead(path))
        {
            Assert.Contains(zip.Entries, e => e.FullName == "P-0001.zip");
            Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("P-0001/", StringComparison.Ordinal));
        }
        Assert.False(Assert.Throws<PasswordException>(() => KnxProject.Open(path)).IsWrong);
        Assert.True(Assert.Throws<PasswordException>(() => KnxProject.Open(path, "another")).IsWrong);
        // The products are no secret.
        using (var products = ProductDatabase.Open(path)) Assert.NotEmpty(products.Entries());

        using (var again = KnxProject.Open(path, Password))
        {
            Assert.Equal(before, Whims.Contents(again));
            Assert.Equal(Password, again.SavedPassword);
            var project = new Model(again).Project;
            Assert.True(project.IsPasswordProtected);
            Assert.Equal(Password, project.ProjectPassword);
            again.Password = "";
            again.Save();
            before = Whims.Contents(again);
        }
        using var open = KnxProject.Open(path);
        Assert.False(new Model(open).Project.IsPasswordProtected);
        Assert.Equal(before, Whims.Contents(open));
    }

    [Fact]
    public void Damaged_project_is_not_taken()
    {
        var zip = ProtectedZip.Write([("0.xml", Encoding.UTF8.GetBytes(new string('x', 400)))], Password, true);
        Assert.Equal(400, ProtectedZip.Read(zip, Password)["0.xml"].Length);
        zip[30 + 5 + 11 + 20]++;
        Assert.Throws<InvalidDataException>(() => ProtectedZip.Read(zip, Password));
        Assert.Throws<InvalidDataException>(() => ProtectedZip.Read([1, 2, 3], Password));
    }

    /// <summary>The same archives, written and read by libarchive: tar of Windows has it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Another_program_agrees(bool isNew)
    {
        var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        Assert.SkipUnless(File.Exists(tar), "There is no tar with libarchive.");
        const string Plain = "plain";
        var secret = isNew ? ProtectedZip.Derive(Plain) : Plain;
        void Run(params string[] arguments)
        {
            string[] all = ["--passphrase", secret, .. arguments];
            using var p = Process.Start(new ProcessStartInfo(tar, all) { WorkingDirectory = _folder, RedirectStandardError = true })!;
            var error = p.StandardError.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0, error);
        }
        var text = string.Concat(Enumerable.Range(0, 5000).Select(i => $"line {i}\n"));

        File.WriteAllBytes(At("ours.zip"), ProtectedZip.Write([("0.xml", Encoding.UTF8.GetBytes(text)), ("project.xml", "small"u8.ToArray())], Plain, isNew));
        Run("-xf", "ours.zip");
        Assert.Equal(text, File.ReadAllText(At("0.xml")));
        Assert.Equal("small", File.ReadAllText(At("project.xml")));

        Run("--format", "zip", "--options", $"zip:encryption={(isNew ? "aes256" : "zipcrypt")}", "-cf", "theirs.zip", "0.xml", "project.xml");
        var files = ProtectedZip.Read(File.ReadAllBytes(At("theirs.zip")), Plain);
        Assert.Equal(text, Encoding.UTF8.GetString(files["0.xml"]));
        Assert.Equal("small", Encoding.UTF8.GetString(files["project.xml"]));
    }

    [Fact]
    public void Session_asks_those_who_come()
    {
        var store = new SessionStore(At("sessions"));
        using var server = new SessionServer(store, "house");
        var file = Project(23);
        file.Password = Password;
        using var first = SessionClient.Begin(store, "house", file, "Ann", "window", _ => { });
        Assert.False(Assert.Throws<PasswordException>(() => SessionClient.Attach(store, "house", "Ben", "window", _ => { })).IsWrong);
        Assert.True(Assert.Throws<PasswordException>(() => SessionClient.Attach(store, "house", "Ben", "window", _ => { }, "another")).IsWrong);
        using var second = SessionClient.Attach(store, "house", "Ben", "window", _ => { }, Password);
        Assert.Equal(Whims.Contents(file), Whims.Contents(second.File));
        Assert.Equal(Password, second.File.Password);
    }
}
