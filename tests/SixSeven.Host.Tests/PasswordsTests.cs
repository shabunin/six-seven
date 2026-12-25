using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>A place for passwords that is gone with the test.</summary>
internal sealed class MemoryVault : IPasswordVault
{
    public Dictionary<string, string> Kept { get; } = [];
    public string Name => "the memory of the test";
    public bool IsAvailable { get; set; } = true;
    public bool IsLocked { get; set; }
    private Dictionary<string, string> Open => IsLocked ? throw new IOException("It is locked.") : Kept;
    public string? Read(string key) => Open.GetValueOrDefault(key);
    public void Write(string key, string label, string password) => Open[key] = password;
    public void Delete(string key) => Open.Remove(key);
}

/// <summary>Passwords of projects are remembered where the system keeps such things.</summary>
public sealed class PasswordsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("six-passwords-").FullName;
    private readonly MemoryVault _vault = new();
    public void Dispose() => Directory.Delete(_folder, true);

    private string Save(string name, string? password)
    {
        var path = Path.Combine(_folder, name);
        var m = Sample.Open();
        m.File.Password = password;
        m.File.Save(path);
        m.File.Dispose();
        return path;
    }

    [Fact]
    public void A_password_is_found_for_the_file_and_its_copies()
    {
        var (first, copy, open) = (Save("House.knxproj", "one"), Save("House copy.knxproj", "one"), Save("Open.knxproj", null));
        Assert.Equal("P-0001", KnxArchive.ProtectedProject(first));
        Assert.Null(KnxArchive.ProtectedProject(open));
        var list = Path.Combine(_folder, "settings", "passwords.json");
        var all = new Passwords(list, _vault);
        Assert.Empty(all.For(first));
        all.Remember(first, "one");
        Assert.Equal(["one"], all.For(first));
        Assert.Equal(["one"], all.For(copy));
        Assert.Empty(all.For(open));
        Assert.Equal((true, false), (all.Has(first), all.Has(copy)));
        // The list has no secret in it.
        Assert.DoesNotContain("one", File.ReadAllText(list).Replace("Key", ""));

        // Another tab has the same list. The password of the file itself comes first.
        var other = new Passwords(list, _vault);
        other.Remember(copy, "two");
        Assert.Equal(["one", "two"], all.For(first));
        Assert.Equal(["two", "one"], all.For(copy));
        other.Remember(copy, "three");
        Assert.Equal(2, all.All.Count);
        Assert.Equal(2, _vault.Kept.Count);

        // The user has deleted it with the means of the system.
        _vault.Kept.Remove(all.All[0].Key);
        Assert.Equal(["three"], all.For(first));
        all.Forget(Assert.Single(all.All));
        Assert.Empty(_vault.Kept);
    }

    [Fact]
    public void Saving_keeps_the_remembered_one_up_to_date()
    {
        var path = Save("House.knxproj", "one");
        var all = new Passwords(Path.Combine(_folder, "passwords.json"), _vault);
        all.Saved(path, "one", false);
        Assert.Empty(all.All);
        all.Saved(path, "one", true);
        Assert.Equal(["one"], all.For(path));
        all.Saved(path, "two", false);
        Assert.Equal(["two"], all.For(path));
        all.Saved(path, null, false);
        Assert.Empty(all.All);
        Assert.Empty(_vault.Kept);
    }

    /// <summary>A place that is locked, or that does not answer, is not one without passwords.</summary>
    [Fact]
    public void What_cannot_be_read_now_is_not_forgotten()
    {
        var (path, copy) = (Save("House.knxproj", "one"), Save("House copy.knxproj", "two"));
        var all = new Passwords(Path.Combine(_folder, "passwords.json"), _vault);
        all.Remember(path, "one");
        all.Remember(copy, "two");
        _vault.IsLocked = true;
        Assert.Empty(all.For(path));
        Assert.Equal("It is locked.", all.Refusal);
        Assert.Throws<IOException>(() => all.Forget(all.All[0]));
        Assert.Throws<IOException>(() => all.Saved(path, null, false));
        Assert.Throws<IOException>(() => all.Saved(path, "three", false));
        Assert.Equal(2, all.All.Count);
        _vault.IsLocked = false;
        Assert.Equal(["one", "two"], all.For(path));
        Assert.Null(all.Refusal);
    }

    /// <summary>The real place of this system, with a password that means nothing and is taken away again.</summary>
    [Fact]
    public void The_system_keeps_a_password()
    {
        var vault = PasswordVault.System;
        // On the servers of a build nobody has opened a keychain or a keyring.
        Assert.SkipUnless(vault.IsAvailable && (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("SIXSEVEN_VAULT") == "1"), "Only where somebody is logged in.");
        var key = $"test-{Guid.NewGuid():N}";
        Assert.Null(vault.Read(key));
        try
        {
            vault.Write(key, "A test of the engineering tool", "pässwörd 🔑");
            Assert.Equal("pässwörd 🔑", vault.Read(key));
            vault.Write(key, "A test of the engineering tool", "other");
            Assert.Equal("other", vault.Read(key));
        }
        finally { vault.Delete(key); }
        Assert.Null(vault.Read(key));
    }
}
